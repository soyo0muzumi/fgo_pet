using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace CompositionProbe;

internal static class Program
{
    internal const string Page = "https://mash-probe.invalid/frame";
    [STAThread]
    private static int Main(string[] args)
    {
        bool openedDirectly = args.Length == 0;
        if (openedDirectly)
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Codex", "chibirig-host-stage07-spike", "data");
            args = [data, Path.Combine(Path.GetTempPath(), "mash-pointer-review-" + Guid.NewGuid().ToString("N")), "--review", "right"];
        }
        bool playback = args.Length == 4 && args[2] is "--review" or "--rehearse" && args[3] is "left" or "right";
        if (args.Length != 2 && !playback)
        {
            Console.Error.WriteLine("CompositionProbe <Stage07 data directory> <new evidence directory> [--review|--rehearse left|right]");
            return 2;
        }
        string output = Path.GetFullPath(args[1]);
        if (Directory.Exists(output) || File.Exists(output))
        {
            Console.Error.WriteLine("Supply a new evidence directory.");
            return 2;
        }
        Directory.CreateDirectory(output);
        string run = Guid.NewGuid().ToString("N");
        // WebView2 can hold its profile beyond window close. Reuse a dedicated test cache.
        string profile = Path.Combine(Path.GetTempPath(), "mash-chibi-composition", "webview2");
        void Log(string stage, object detail)
        {
            string line = JsonSerializer.Serialize(new { utc = DateTimeOffset.UtcNow, run, stage, detail });
            File.AppendAllText(Path.Combine(output, "events.jsonl"), line + Environment.NewLine);
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
        var work = SystemParameters.WorkArea;
        var backdrop = TestWindow(work.Left + 28, work.Top + 28, false);
        var actor = TestWindow(backdrop.Left, backdrop.Top, true);
        var browser = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
        actor.Content = browser;
        if (playback)
        {
            browser.IsHitTestVisible = false;
            backdrop.Width = 408;
            backdrop.ShowInTaskbar = true;
        }
        int exit = 1;
        backdrop.SourceInitialized += (_, _) => actor.Owner = backdrop;
        actor.ContentRendered += async (_, _) =>
        {
            // WPF can raise ContentRendered again after restoring a window.
            if (actor.Tag is not null) return;
            actor.Tag = run;
            try
            {
                var page = await OpenLocalPage(browser, profile, Log).WaitAsync(TimeSpan.FromSeconds(25));
                if (playback)
                    await PointerReview.Run(page.Core, actor, backdrop, args[0], args[3], args[2] == "--rehearse", Log);
                else
                {
                    var frames = StageFrame.Read(args[0]).ToArray();
                    if (frames.Length != 6) throw new InvalidDataException("FRAME_COUNT");
                    Log("assets", new { verified = frames.Length });
                    await Measure(browser, actor, backdrop, frames, output, Log).WaitAsync(TimeSpan.FromSeconds(60));
                }
                Log("network", new { blockedRequests = page.CountBlocked() });
                if (page.CountBlocked() != 0) throw new InvalidDataException("NETWORK_REQUEST");
                Log("complete", new { mode = playback ? args[2] : "measure" });
                exit = 0;
            }
            catch (Exception error)
            {
                // Only internal safe codes and HRESULTs belong in the retained record.
                string code = error is InvalidDataException && error.Message.All(c => char.IsAsciiLetterUpper(c) || char.IsDigit(c) || c == '_')
                    ? error.Message : error.GetType().Name;
                Log("failed", new { code, hresult = $"0x{error.HResult:X8}" });
                Console.Error.WriteLine(code);
                if (openedDirectly) MessageBox.Show(backdrop, $"预览未能继续。请核对本机 Stage 07 素材缓存。\n{code}", "玛修预览");
            }
            finally
            {
                browser.Dispose();
                app.Shutdown();
            }
        };
        Log("window-start", new { activated = false, canvasDips = 192 });
        backdrop.Show();
        actor.Show();
        app.Run();
        return exit;
    }

    private static Window TestWindow(double left, double top, bool actor) => new()
    {
        Title = actor ? "Mash composition probe" : "Mash probe backdrop",
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Width = 192, Height = 192, Left = left, Top = top, Topmost = true,
        ShowActivated = false, ShowInTaskbar = false, AllowsTransparency = actor,
        Background = actor ? Brushes.Transparent : Brushes.SlateGray
    };

    private static async Task<(CoreWebView2 Core, Func<int> CountBlocked)> OpenLocalPage(
        WebView2CompositionControl browser, string profile, Action<string, object> log)
    {
        var options = new CoreWebView2EnvironmentOptions("--disable-background-networking --disable-sync --no-first-run");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile, options: options);
        log("browser-environment", new { runtime = environment.BrowserVersionString });
        await browser.EnsureCoreWebView2Async(environment);
        var dpi = VisualTreeHelper.GetDpi(browser);
        log("controller-ready", new { dpi.DpiScaleX, dpi.DpiScaleY });
        var core = browser.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
        int networkRequests = 0;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Uri == Page && e.Request.Method == "GET")
            {
                var html = Assembly.GetExecutingAssembly().GetManifestResourceStream("CompositionProbe.probe.html")!;
                e.Response = environment.CreateWebResourceResponse(html, 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            }
            else if (e.Request.Uri.StartsWith("https:", StringComparison.OrdinalIgnoreCase) || e.Request.Uri.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
            {
                networkRequests++;
                e.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            }
        };
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
        core.Navigate(Page);
        if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10))) throw new InvalidDataException("NAVIGATION");
        return (core, () => networkRequests);
    }

    private static async Task Measure(WebView2CompositionControl browser, Window actor, Window backdrop,
        IReadOnlyList<StageFrame> frames, string output, Action<string, object> log)
    {
        var core = browser.CoreWebView2;
        nint actorHandle = new WindowInteropHelper(actor).Handle;
        nint backdropHandle = new WindowInteropHelper(backdrop).Handle;
        bool passed = true;
        foreach (var frame in frames)
        {
            log("frame-request", new { frame.Id });
            var response = await Draw(core, frame);
            var (alpha, color) = frame.Compare(response.Rgba);
            var samples = frame.InteriorSamples().Select(s =>
            {
                var local = new Point((s.X + 0.5) * browser.ActualWidth / StageFrame.Size,
                                      (s.Y + 0.5) * browser.ActualHeight / StageFrame.Size);
                var screen = browser.PointToScreen(local);
                return (new NativePoint((int)Math.Round(screen.X), (int)Math.Round(screen.Y)), s.Actor);
            }).ToArray();
            var watch = Stopwatch.StartNew();
            int stable = 0;
            Counts counts;
            do
            {
                // The browser readback can precede the WPF compositor by several refreshes.
                await Task.Delay(60);
                counts = Route(samples, actorHandle, backdropHandle);
                stable = counts.Matches ? stable + 1 : 0;
            } while (stable < 2 && watch.Elapsed < TimeSpan.FromSeconds(3));
            using (var png = File.Open(Path.Combine(output, frame.Id + ".png"), FileMode.CreateNew))
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
            log("frame-result", new { frame.Id, response.Renderer, alphaErrors = alpha, opaqueColorErrors = color, counts, stable });
            passed &= alpha == 0 && color == 0 && stable >= 2;
        }
        if (!passed) throw new InvalidDataException("FRAME_VERIFICATION");
    }

    private static async Task<(string Renderer, byte[] Rgba)> Draw(CoreWebView2 core, StageFrame frame)
    {
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Received(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source == Page) reply.TrySetResult(e.WebMessageAsJson);
        }
        core.WebMessageReceived += Received;
        try
        {
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new { id = frame.Id, png = Convert.ToBase64String(frame.Png) }));
            using var doc = JsonDocument.Parse(await reply.Task.WaitAsync(TimeSpan.FromSeconds(8)));
            var root = doc.RootElement;
            if (root.GetProperty("id").GetString() != frame.Id) throw new InvalidDataException("FRAME_ID");
            if (root.TryGetProperty("error", out var error)) throw new InvalidDataException(error.GetString());
            return (root.GetProperty("renderer").GetString()!, root.GetProperty("pixels").GetBytesFromBase64());
        }
        finally { core.WebMessageReceived -= Received; }
    }

    private readonly record struct Counts(int Actor, int Backdrop, int Wrong, int Other)
    {
        public bool Matches => Actor > 0 && Backdrop > 0 && Wrong == 0 && Other == 0;
    }

    private static Counts Route((NativePoint Position, bool Actor)[] samples, nint actor, nint backdrop)
    {
        int onActor = 0, onBackdrop = 0, wrong = 0, other = 0;
        foreach (var (position, expectActor) in samples)
        {
            nint root = GetAncestor(WindowFromPoint(position), 2); // GA_ROOT
            if (root != actor && root != backdrop) other++;
            else if ((root == actor) != expectActor) wrong++;
            else if (expectActor) onActor++;
            else onBackdrop++;
        }
        return new Counts(onActor, onBackdrop, wrong, other);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);
}
