using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FgoPet.UiSdk;

public enum WebSurfaceState { Initializing, Ready, Failed, Closed }
public sealed record WebSurfaceCommandResult(bool Success, object? Payload = null, string? ErrorCode = null);

/// <summary>Hosts trusted local assets behind a restricted origin and typed command handler.</summary>
public sealed class WebView2SurfaceHost : Grid, IDisposable
{
    // Temporary acceptance diagnostics; no browser content or local paths are recorded. Remove before release.
    private static readonly System.Diagnostics.ActivitySource OperationTiming = new("FgoPet.TestTiming.WebSurface");
    private static readonly JsonSerializerOptions MessageJson = CreateMessageJson();
    private readonly WebSurfacePolicy _policy;
    private readonly string _assetsDirectory;
    private readonly string _profileDirectory;
    private readonly WebView2EnvironmentPool? _environmentPool;
    private readonly Func<WebSurfaceMessage, CancellationToken, ValueTask<WebSurfaceCommandResult>> _commandHandler;
    private readonly Action<string>? _diagnostics;
    private readonly Action<Uri>? _openExternalLink;
    private readonly Func<Uri, CancellationToken, Task<string?>>? _loadImagePreview;
    private readonly Func<string, CancellationToken, Task<string?>>? _loadLocalImage;
    private readonly (string Url, Func<string, CancellationToken, Task<byte[]?>> Read)? _localJsonResource;
    private readonly Dictionary<string, (string Path, string MediaType)> _localAssets = new(StringComparer.Ordinal);
    private int _imageLoads;
    private readonly WebSurfacePolicy? _externalLinkPolicy;
    private readonly string _externalLinkToken = Guid.NewGuid().ToString("N");
    private readonly WebView2? _hwndWebView;
    private readonly WebView2CompositionControl? _compositionWebView;
    private readonly TextBlock _fallback = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _initialization;
    private bool _disposed;
    private long _themeVersion;
    private long _ackedThemeVersion;
    private long _watchedThemeVersion;
    private IReadOnlyDictionary<string, string> _themeVariables = new Dictionary<string, string>();

    public WebView2SurfaceHost(WebSurfacePolicy policy, string assetsDirectory, string profileDirectory,
        Func<WebSurfaceMessage, CancellationToken, ValueTask<WebSurfaceCommandResult>> commandHandler,
        Action<string>? diagnostics = null, Action<Uri>? openExternalLink = null,
        Func<Uri, CancellationToken, Task<string?>>? loadImagePreview = null,
        Func<string, CancellationToken, Task<string?>>? loadLocalImage = null,
        bool useTransparentComposition = false,
        WebView2EnvironmentPool? environmentPool = null,
        (string FileName, Func<string, CancellationToken, Task<byte[]?>> Read, IReadOnlyList<string> Assets)? localJsonResource = null)
        : this(policy, assetsDirectory, profileDirectory, commandHandler, diagnostics, openExternalLink,
            loadImagePreview, loadLocalImage, useTransparentComposition, environmentPool, localJsonResource, captureMouse: false)
    {
    }

    public static WebView2SurfaceHost CreateDraggableComposition(WebSurfacePolicy policy, string assetsDirectory,
        string profileDirectory, Func<WebSurfaceMessage, CancellationToken, ValueTask<WebSurfaceCommandResult>> commandHandler,
        WebView2EnvironmentPool environmentPool, Action<string>? diagnostics = null,
        (string FileName, Func<string, CancellationToken, Task<byte[]?>> Read, IReadOnlyList<string> Assets)? localJsonResource = null,
        Action<Uri>? openExternalLink = null) =>
        new(policy, assetsDirectory, profileDirectory, commandHandler, diagnostics, openExternalLink,
            loadImagePreview: null, loadLocalImage: null, useTransparentComposition: true, environmentPool,
            localJsonResource, captureMouse: true);

    private WebView2SurfaceHost(WebSurfacePolicy policy, string assetsDirectory, string profileDirectory,
        Func<WebSurfaceMessage, CancellationToken, ValueTask<WebSurfaceCommandResult>> commandHandler,
        Action<string>? diagnostics, Action<Uri>? openExternalLink,
        Func<Uri, CancellationToken, Task<string?>>? loadImagePreview,
        Func<string, CancellationToken, Task<string?>>? loadLocalImage, bool useTransparentComposition,
        WebView2EnvironmentPool? environmentPool,
        (string FileName, Func<string, CancellationToken, Task<byte[]?>> Read, IReadOnlyList<string> Assets)? localJsonResource,
        bool captureMouse)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _assetsDirectory = Path.GetFullPath(assetsDirectory ?? throw new ArgumentNullException(nameof(assetsDirectory)));
        _profileDirectory = Path.GetFullPath(profileDirectory ?? throw new ArgumentNullException(nameof(profileDirectory)));
        _environmentPool = environmentPool;
        _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));
        _diagnostics = diagnostics;
        _openExternalLink = openExternalLink;
        _loadImagePreview = loadImagePreview;
        _loadLocalImage = loadLocalImage;
        if (localJsonResource is { } resource)
        {
            if (resource.FileName.Length is < 1 or > 64 || resource.FileName is "." or ".." ||
                !resource.FileName.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
                throw new ArgumentException("WEB_INVALID_LOCAL_RESOURCE_NAME", nameof(localJsonResource));
            var document = new Uri(_policy.DocumentUrl);
            _localJsonResource = (new Uri(document, resource.FileName).AbsoluteUri, resource.Read);
            foreach (var asset in resource.Assets)
            {
                if (asset.Split('/').Any(piece => piece.Length == 0 || piece is "." or ".." ||
                    !piece.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
                    throw new ArgumentException("WEB_INVALID_LOCAL_ASSET_NAME", nameof(localJsonResource));
                var mediaType = Path.GetExtension(asset) switch
                {
                    ".html" => "text/html; charset=utf-8",
                    ".css" => "text/css; charset=utf-8",
                    ".js" => "text/javascript; charset=utf-8",
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    _ => throw new ArgumentException("WEB_INVALID_LOCAL_ASSET_TYPE", nameof(localJsonResource)),
                };
                _localAssets.Add(new Uri(document, "/" + asset).AbsoluteUri, (Path.Combine(_assetsDirectory, asset), mediaType));
            }
        }
        if (openExternalLink is not null || loadImagePreview is not null || loadLocalImage is not null)
            _externalLinkPolicy = new(policy.DocumentUrl, ["web.externalLink", "web.imagePreview", "web.localImage"]);
        if (useTransparentComposition)
        {
            _compositionWebView = captureMouse
                ? new CapturingCompositionControl { CancelPointer = () => PostEvent(new { type = "window.pointerCancel" }) }
                : new WebView2CompositionControl();
            _compositionWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            _compositionWebView.AllowExternalDrop = false;
        }
        else
            _hwndWebView = new WebView2();
        Children.Add(WebElement);
        Children.Add(_fallback);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool UsesTransparentComposition => _compositionWebView is not null;
    private UIElement WebElement => (UIElement?)_hwndWebView ?? _compositionWebView!;
    private CoreWebView2? CoreWebView => _hwndWebView?.CoreWebView2 ?? _compositionWebView?.CoreWebView2;

    private sealed class CapturingCompositionControl : WebView2CompositionControl
    {
        internal required Action CancelPointer { get; init; }
        private bool releasingCapture;

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.StylusDevice is null && e.ChangedButton == MouseButton.Left &&
                e.LeftButton == MouseButtonState.Pressed && Mouse.Captured is null)
                CaptureMouse();
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.StylusDevice is not null || e.ChangedButton != MouseButton.Left || !IsMouseCaptured) return;
            releasingCapture = true;
            try { ReleaseMouseCapture(); }
            finally { releasingCapture = false; }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (!releasingCapture && ReferenceEquals(e.OriginalSource, this)) CancelPointer();
        }

        // The SDK forwards a second mouse-down for this routed event. Chromium already counts the two down/up pairs.
        protected override void OnMouseDoubleClick(MouseButtonEventArgs e) { }
    }

    private Task EnsureCoreAsync(CoreWebView2Environment environment) => _hwndWebView is not null
        ? _hwndWebView.EnsureCoreWebView2Async(environment)
        : _compositionWebView!.EnsureCoreWebView2Async(environment);

    private void DisposeWebView()
    {
        if (_hwndWebView is not null) _hwndWebView.Dispose();
        else _compositionWebView?.Dispose();
    }

    public WebSurfaceState State { get; private set; } = WebSurfaceState.Initializing;
    public event EventHandler? Disposed;
    public event EventHandler? Ready;
    public string? ErrorCode { get; private set; }
    public long AckedThemeVersion => _ackedThemeVersion;
    public bool ThemeAckTimedOut { get; private set; }

    public Task InitializeAsync()
    {
        if (_disposed) return Task.CompletedTask;
        return _initialization ??= InitializeCoreAsync();
    }

    private async Task InitializeCoreAsync()
    {
        if (!Directory.Exists(_assetsDirectory))
        {
            Fail("WEB_ASSETS_MISSING");
            return;
        }

        try
        {
            Directory.CreateDirectory(_profileDirectory);
            var environment = _environmentPool is null
                ? await CoreWebView2Environment.CreateAsync(userDataFolder: _profileDirectory)
                : await _environmentPool.GetAsync(_profileDirectory);
            if (_disposed) return;
            await EnsureCoreAsync(environment);
            if (_disposed) return;
            if (_compositionWebView is not null)
                _compositionWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            var core = CoreWebView!;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            // Virtual-host mappings resolve inside WebView2 and bypass WebResourceRequested.
            if (_localJsonResource is null)
                core.SetVirtualHostNameToFolderMapping(_policy.DocumentHost, _assetsDirectory,
                    CoreWebView2HostResourceAccessKind.DenyCors);
            else
            {
                core.AddWebResourceRequestedFilter($"https://{_policy.DocumentHost}/*", CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.Document);
                core.WebResourceRequested += OnLocalResourceRequested;
            }
            core.NavigationStarting += OnNavigationStarting;
            core.FrameNavigationStarting += OnFrameNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.PermissionRequested += OnPermissionRequested;
            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnProcessFailed;
            if (_externalLinkPolicy is not null)
                await core.AddScriptToExecuteOnDocumentCreatedAsync("""
                    (() => {
                      const token = TOKEN;
                      document.addEventListener('click', event => {
                        if (!event.isTrusted || !navigator.userActivation.isActive) return;
                        const anchor = event.target instanceof Element ? event.target.closest('a[href]') : null;
                        if (!anchor) return;
                        let url; try { url = new URL(anchor.href); } catch { return; }
                        if (!['http:', 'https:'].includes(url.protocol) || url.host === location.host) return;
                        event.preventDefault();
                        window.chrome.webview.postMessage({type:'web.externalLink', requestId:token, payload:{url:url.href}});
                      }, true);
                    })();
                    """.Replace("TOKEN", JsonSerializer.Serialize(_externalLinkToken), StringComparison.Ordinal));
            if (!_disposed) core.Navigate(_policy.DocumentUrl);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_disposed) Fail("WEB_INIT_FAILED");
        }
    }

    public void SetThemeVersion(long version, IReadOnlyDictionary<string, string> variables)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SetThemeVersion(version, variables)));
            return;
        }
        if (_disposed || version <= _themeVersion) return;
        _themeVersion = version;
        ThemeAckTimedOut = false;
        _themeVariables = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        if (State == WebSurfaceState.Ready) SendTheme();
    }

    public void PostEvent(object message)
    {
        if (_disposed || State != WebSurfaceState.Ready) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => PostEvent(message)));
            return;
        }
        if (_disposed || State != WebSurfaceState.Ready) return;
        CoreWebView?.PostWebMessageAsJson(JsonSerializer.Serialize(message, MessageJson));
    }

    public void Dispose()
    {
        if (!Dispatcher.CheckAccess())
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.Invoke(Dispose);
            return;
        }
        if (_disposed) return;
        _disposed = true;
        using (OperationTiming.StartActivity("web_surface.cancel_lifetime"))
            _lifetime.Cancel();
        using (OperationTiming.StartActivity("web_surface.detach_handlers"))
        {
            Loaded -= OnLoaded;
            Unloaded -= OnUnloaded;
            DetachCoreHandlers();
        }
        try
        {
            using (OperationTiming.StartActivity("web_surface.dispose_webview"))
                DisposeWebView();
        }
        catch (Exception)
        {
            // A crashed or already torn-down browser process can make disposal throw; a closing
            // window must never surface that exception to the shell.
        }
        using (OperationTiming.StartActivity("web_surface.dispose_lifetime"))
            _lifetime.Dispose();
        State = WebSurfaceState.Closed;
        using (OperationTiming.StartActivity("web_surface.notify_disposed"))
            Disposed?.Invoke(this, EventArgs.Empty);
    }

    private void DetachCoreHandlers()
    {
        try
        {
            if (CoreWebView is not { } core) return;
            if (_localJsonResource is not null) core.WebResourceRequested -= OnLocalResourceRequested;
            core.NavigationStarting -= OnNavigationStarting;
            core.FrameNavigationStarting -= OnFrameNavigationStarting;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.PermissionRequested -= OnPermissionRequested;
            core.WebMessageReceived -= OnWebMessageReceived;
            core.NavigationCompleted -= OnNavigationCompleted;
            core.ProcessFailed -= OnProcessFailed;
        }
        catch (Exception)
        {
            // Reading CoreWebView2 throws once the browser process has crashed.
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _ = InitializeAsync();
    private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

    private async void OnLocalResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_disposed || _localJsonResource is not { } resource || CoreWebView is not { } core) return;
        using var deferral = e.GetDeferral();
        var token = _lifetime.Token;
        var url = e.Request.Uri;
        var mediaType = "text/plain; charset=utf-8";

        void Respond(int status, string reason, byte[]? bytes = null)
        {
            const string headers = "Cache-Control: no-store\r\nCross-Origin-Resource-Policy: same-origin\r\n" +
                "X-Content-Type-Options: nosniff\r\n";
            e.Response = core.Environment.CreateWebResourceResponse(
                bytes is null ? null : new MemoryStream(bytes, writable: false), status, reason,
                headers + $"Content-Type: {mediaType}");
        }

        try
        {
            if (e.Request.Method != "GET")
            {
                Respond(403, "Forbidden");
                return;
            }

            byte[]? bytes = null;
            if (url == resource.Url || url.StartsWith(resource.Url + "?", StringComparison.Ordinal))
            {
                if (core.Source != _policy.DocumentUrl || e.ResourceContext is not
                    (CoreWebView2WebResourceContext.Fetch or CoreWebView2WebResourceContext.XmlHttpRequest))
                {
                    Respond(403, "Forbidden");
                    return;
                }
                var query = url[resource.Url.Length..];
                mediaType = query.StartsWith("?handoff=textures.bin&key=", StringComparison.Ordinal) ||
                    query.StartsWith("?handoff=flows.gz&key=", StringComparison.Ordinal) ? "application/octet-stream" : "application/json; charset=utf-8";
                bytes = await resource.Read(query, token);
            }
            else if (_localAssets.TryGetValue(url, out var asset))
            {
                mediaType = asset.MediaType;
                bytes = await File.ReadAllBytesAsync(asset.Path, token);
            }

            if (_disposed || token.IsCancellationRequested) return;
            if (bytes is null) Respond(404, "Not Found");
            else Respond(200, "OK", bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _diagnostics?.Invoke("WEB_LOCAL_RESOURCE_CANCELLED");
        }
        catch (Exception)
        {
            if (!_disposed) _diagnostics?.Invoke("WEB_LOCAL_RESOURCE_FAILED");
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (_policy.AllowsNavigation(e.Uri)) return;
        e.Cancel = true;
    }

    private void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // The first-party surfaces do not use frames.
        e.Cancel = true;
    }

    private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e) => e.Handled = true;

    private void OpenExternalLink(string url, bool isUserInitiated)
    {
        if (_disposed || State != WebSurfaceState.Ready || _openExternalLink is null
            || CoreWebView?.Source != _policy.DocumentUrl
            || !_policy.TryGetExternalLink(url, isUserInitiated, out var external)) return;
        try { _openExternalLink(external!); }
        catch (Exception)
        {
            // No URL, provider content or OS exception text enters diagnostics.
            _diagnostics?.Invoke("WEB_EXTERNAL_LINK_FAILED");
        }
    }
    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e) =>
        e.State = CoreWebView2PermissionState.Deny;

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && !_disposed) Fail("WEB_NAVIGATION_FAILED");
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // A crashed browser process must surface as the fallback panel, not as a dead-but-Ready surface.
        if (_disposed || State is WebSurfaceState.Failed or WebSurfaceState.Closed) return;
        Fail("WEB_PROCESS_FAILED");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed || State is WebSurfaceState.Failed or WebSurfaceState.Closed) return;
        var currentSource = CoreWebView?.Source;
        var link = _externalLinkPolicy?.ValidateMessage(e.Source, currentSource, e.WebMessageAsJson);
        if (link?.Type == "web.localImage")
        {
            if (State == WebSurfaceState.Ready && _loadLocalImage is not null
                && link.Payload.EnumerateObject().Count() == 2
                && link.Payload.TryGetProperty("assetId", out var localAsset) && localAsset.ValueKind == JsonValueKind.String
                && localAsset.GetString() is { Length: > 0 and <= 64 } assetId
                && assetId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
                && link.Payload.TryGetProperty("imageId", out var localImage) && localImage.ValueKind == JsonValueKind.String
                && localImage.GetString() is { Length: > 0 and <= 64 } localId && link.RequestId == localId
                && localId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                _ = LoadLocalImageAsync(assetId, localId);
            return;
        }
        if (link?.Type == "web.imagePreview")
        {
            if (State == WebSurfaceState.Ready && _loadImagePreview is not null
                && link.Payload.EnumerateObject().Count() == 2
                && link.Payload.TryGetProperty("url", out var imageUrl) && imageUrl.ValueKind == JsonValueKind.String
                && link.Payload.TryGetProperty("imageId", out var imageId) && imageId.ValueKind == JsonValueKind.String
                && imageId.GetString() is { Length: > 0 and <= 64 } id && link.RequestId == id
                && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
                && _policy.TryGetExternalLink(imageUrl.GetString(), true, out var uri))
                _ = LoadImagePreviewAsync(uri!, id);
            return;
        }
        if (link?.Type == "web.externalLink")
        {
            if (link.RequestId == _externalLinkToken && link.Payload.EnumerateObject().Count() == 1
                && link.Payload.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String)
                OpenExternalLink(url.GetString()!, true);
            return;
        }
        var message = _policy.ValidateMessage(e.Source, currentSource, e.WebMessageAsJson);
        if (message is null)
        {
            _diagnostics?.Invoke("WEB_MESSAGE_REJECTED");
            return;
        }
        if (message.Type == "ready")
        {
            if (State != WebSurfaceState.Ready)
            {
                State = WebSurfaceState.Ready;
                if (_themeVersion > 0) SendTheme();
                Ready?.Invoke(this, EventArgs.Empty);
            }
            return;
        }
        if (message.Type == "theme.ack")
        {
            if (message.Payload.TryGetProperty("version", out var version)
                && version.TryGetInt64(out var acknowledged) && acknowledged == _themeVersion)
            {
                _ackedThemeVersion = acknowledged;
                ThemeAckTimedOut = false;
            }
            return;
        }
        if (State == WebSurfaceState.Ready) _ = HandleCommandAsync(message);
    }

    private async Task HandleCommandAsync(WebSurfaceMessage message)
    {
        try
        {
            var result = await _commandHandler(message, _lifetime.Token);
            if (_disposed || _lifetime.IsCancellationRequested) return;
            CoreWebView?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "command.result", requestId = message.RequestId, success = result.Success,
                payload = result.Payload, errorCode = result.ErrorCode,
            }, MessageJson));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_disposed) return;
            _diagnostics?.Invoke("WEB_COMMAND_FAILED");
            CoreWebView?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "command.result", requestId = message.RequestId, success = false, errorCode = "WEB_COMMAND_FAILED",
            }, MessageJson));
        }
    }

    private async Task LoadImagePreviewAsync(Uri url, string imageId)
    {
        if (_imageLoads >= 2)
        {
            PostEvent(new { type = "web.imagePreview.result", imageId, errorCode = "IMAGE_PREVIEW_BUSY" });
            return;
        }
        _imageLoads++;
        try
        {
            var dataUrl = ExternalImagePreview.IsAllowedUrl(url)
                ? await _loadImagePreview!(url, _lifetime.Token) : null;
            if (_disposed || CoreWebView?.Source != _policy.DocumentUrl) return;
            if (dataUrl is not { Length: <= 5_592_432 } || !dataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal)) dataUrl = null;
            PostEvent(new { type = "web.imagePreview.result", imageId, dataUrl,
                errorCode = dataUrl is null ? "IMAGE_PREVIEW_UNAVAILABLE" : null });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_disposed)
            {
                _diagnostics?.Invoke("WEB_IMAGE_PREVIEW_FAILED");
                PostEvent(new { type = "web.imagePreview.result", imageId, errorCode = "IMAGE_PREVIEW_UNAVAILABLE" });
            }
        }
        finally { _imageLoads--; }
    }

    private async Task LoadLocalImageAsync(string assetId, string imageId)
    {
        if (_imageLoads >= 2)
        {
            PostEvent(new { type = "web.localImage.result", imageId, errorCode = "IMAGE_PREVIEW_BUSY" });
            return;
        }
        _imageLoads++;
        var requestHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(imageId)));
        System.Diagnostics.Trace.TraceInformation("LocalImage time={0:O} request={1} phase=load result=started", DateTimeOffset.UtcNow, requestHash);
        try
        {
            var dataUrl = await _loadLocalImage!(assetId, _lifetime.Token);
            if (_disposed || CoreWebView?.Source != _policy.DocumentUrl) return;
            if (dataUrl is not { Length: <= 5_592_432 } || !dataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal)) dataUrl = null;
            PostEvent(new { type = "web.localImage.result", imageId, dataUrl,
                errorCode = dataUrl is null ? "LOCAL_IMAGE_UNAVAILABLE" : null });
            System.Diagnostics.Trace.TraceInformation("LocalImage time={0:O} request={1} phase=load result={2}",
                DateTimeOffset.UtcNow, requestHash, dataUrl is null ? "LOCAL_IMAGE_UNAVAILABLE" : "completed");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            _diagnostics?.Invoke("LOCAL_IMAGE_UNAVAILABLE");
            if (!_disposed) PostEvent(new { type = "web.localImage.result", imageId, errorCode = "LOCAL_IMAGE_UNAVAILABLE" });
        }
        finally { _imageLoads--; }
    }

    private void SendTheme()
    {
        if (_disposed || State != WebSurfaceState.Ready) return;
        CoreWebView?.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            type = "theme.changed", version = _themeVersion, variables = _themeVariables,
        }, MessageJson));
        if (_ackedThemeVersion < _themeVersion && _watchedThemeVersion != _themeVersion)
        {
            _watchedThemeVersion = _themeVersion;
            _ = WatchThemeAckAsync(_themeVersion);
        }
    }

    private async Task WatchThemeAckAsync(long version)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(2), _lifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (_disposed || State != WebSurfaceState.Ready || _themeVersion != version
            || _ackedThemeVersion >= version) return;
        ThemeAckTimedOut = true;
        _diagnostics?.Invoke("WEB_THEME_ACK_TIMEOUT");
        // One replay is bounded; a silent page never freezes the WPF shell.
        CoreWebView?.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            type = "theme.changed", version = _themeVersion, variables = _themeVariables,
        }, MessageJson));
    }

    private void Fail(string code)
    {
        State = WebSurfaceState.Failed;
        ErrorCode = code;
        WebElement.Visibility = Visibility.Collapsed;
        _fallback.Text = "页面暂时无法打开。请稍后重试。";
        _fallback.Visibility = Visibility.Visible;
        _diagnostics?.Invoke(code);
    }

    private static JsonSerializerOptions CreateMessageJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
