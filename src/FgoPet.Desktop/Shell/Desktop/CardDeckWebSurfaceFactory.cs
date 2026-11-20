using System.IO;
using FgoPet.App.Theming;
using FgoPet.UiSdk;

namespace FgoPet.App.CardDeck;

/// <summary>Creates the isolated transparent WebView2 surface hosting the Card Shuffle deck.</summary>
public sealed class CardDeckWebSurfaceFactory
{
    public const string DocumentUrl = "https://deck.fgopet.invalid/index.html";

    private readonly ICardDeckSession _session;
    private readonly string _storageRoot;
    private readonly ThemeService? _theme;
    private readonly Action<string>? _diagnostics;
    private readonly Func<string, CancellationToken, Task<string?>>? _loadLocalImage;

    public CardDeckWebSurfaceFactory(
        ICardDeckSession session,
        string storageRoot,
        ThemeService? theme = null,
        Action<string>? diagnostics = null,
        Func<string, CancellationToken, Task<string?>>? loadLocalImage = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _storageRoot = Path.GetFullPath(storageRoot ?? throw new ArgumentNullException(nameof(storageRoot)));
        _theme = theme;
        _diagnostics = diagnostics;
        _loadLocalImage = loadLocalImage;
    }

    public WebView2SurfaceHost CreateView()
    {
        var policy = new WebSurfacePolicy(DocumentUrl, CardDeckCommands.All);
        var assetsDir = Path.Combine(AppContext.BaseDirectory, "Desktop", "ui", "card-deck");
        var profileDir = Path.Combine(_storageRoot, "WebView2", "card-deck");

        var host = new WebView2SurfaceHost(
            policy,
            assetsDir,
            profileDir,
            async (message, cancellationToken) =>
            {
                var result = await _session.HandleCommandAsync(
                    new CardDeckCommand(message.Type, message.RequestId, message.Payload),
                    cancellationToken).ConfigureAwait(false);
                return new WebSurfaceCommandResult(result.Success, result.Payload, result.ErrorCode);
            },
            diagnostics: _diagnostics,
            loadLocalImage: _loadLocalImage,
            useTransparentComposition: true);

        void Publish(CardDeckSnapshot snapshot) =>
            host.PostEvent(new { type = "deck.snapshot", payload = snapshot });

        void OnReady(object? sender, EventArgs args) =>
            Publish(_session.ReadSnapshot());

        _session.Changed += Publish;
        host.Ready += OnReady;

        var version = 1L;
        host.SetThemeVersion(version, MarginVisualResources.CaptureWebPalette(_theme));
        EventHandler? onThemeChanged = null;
        if (_theme is not null)
        {
            onThemeChanged = (_, _) =>
                host.SetThemeVersion(Interlocked.Increment(ref version), MarginVisualResources.CaptureWebPalette(_theme));
            _theme.ThemeChanged += onThemeChanged;
        }

        host.Disposed += (_, _) =>
        {
            _session.Changed -= Publish;
            host.Ready -= OnReady;
            if (_theme is not null && onThemeChanged is not null)
                _theme.ThemeChanged -= onThemeChanged;
        };

        return host;
    }
}
