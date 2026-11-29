using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FgoPet.App.Bootstrap;
using FgoPet.App.CardDeck;
using FgoPet.App.Main;
using FgoPet.App.Panels;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Core.Portraits;
using FgoPet.Core.Windowing;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Shell;

[Trait("Category", "WindowsIntegration")]
public sealed class CardDeckWindowTests
{
    [Fact]
    public async Task Focus_v_draws_and_moves_its_packaged_art_in_the_transparent_webview()
    {
        await StaRunner.RunAsync(async () =>
        {
            using var session = new CardDeckSession();
            session.SetMode(CardDeckMode.Stack, "focus");
            var factory = new CardDeckWebSurfaceFactory(session,
                Path.Combine(Path.GetTempPath(), "focus-v-webview-" + Guid.NewGuid().ToString("N")));
            using var surface = factory.CreateView();
            var window = new CardDeckWindow
            {
                Left = -10000, Top = -10000, ShowInTaskbar = false,
                Height = CardDeckWindow.ExpandedPropHeightDip,
            };
            window.AttachSurface(surface);
            IReadOnlyList<CardDeckHitRect> hitRegions = [];
            session.HitRegionsChanged += regions => Volatile.Write(ref hitRegions, regions);
            try
            {
                window.Show();
                var web = Assert.Single(surface.Children.OfType<WebView2CompositionControl>());

                async Task WaitFor(string condition, Func<bool>? hostCondition = null)
                {
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (DateTime.UtcNow < deadline)
                    {
                        if ((hostCondition?.Invoke() ?? true) && surface.State == WebSurfaceState.Ready &&
                            await web.CoreWebView2.ExecuteScriptAsync(condition) == "true") return;
                        await Task.Delay(30);
                    }
                    var geometry = await web.CoreWebView2.ExecuteScriptAsync("""
                        JSON.stringify({
                            viewport: [innerWidth, innerHeight],
                            frame: document.querySelector('.focus-iv-frame')?.getBoundingClientRect(),
                            shutterY: document.querySelector('[data-focus-v-part=shutter]')?.getBoundingClientRect().top,
                            rubyY: document.querySelector('.focus-iv-ruby')?.getBoundingClientRect().top,
                            closedShutterY: window.closedFocusY,
                            closedRubyY: window.rubyY
                        })
                        """);
                    Assert.Fail($"Focus-V WebView condition timed out ({surface.State}, {geometry}): {condition}");
                }

                const string renderCheck = """
                    (() => {
                        const images = [...document.querySelectorAll('[data-focus-v-part]')];
                        return images.length === 30 && images.every(image =>
                            image.complete && image.naturalWidth > 0 && image.src.includes('/focus-v/') &&
                            !/(guide.pin|follower|drive|clevis)/.test(image.dataset.focusVPart)) &&
                            !!document.querySelector('canvas.focus-v-drums');
                    })()
                    """;
                await WaitFor(renderCheck);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('25:00')");
                await WaitFor("Math.abs(document.querySelector('.focus-iv-frame').getBoundingClientRect().top - 30) < 0.1");
                await WaitFor("""
                    (() => {
                        const stack = document.querySelector('.deck-stack-base').getBoundingClientRect();
                        return Math.abs(stack.width / stack.height - 1.47) < .02;
                    })()
                    """);
                var latchCenter = await Center(".focus-iv-latch");
                await Pointer("mousePressed", latchCenter.X, latchCenter.Y, 1);
                await Pointer("mouseMoved", latchCenter.X, latchCenter.Y + 7, 1);
                await WaitFor("""
                    (() => {
                        const frame = document.querySelector('.focus-iv-frame').getBoundingClientRect();
                        const shutter = document.querySelector('[data-focus-v-part=shutter]').getBoundingClientRect();
                        return Math.abs(frame.width - 218) < 1
                            && Math.abs(shutter.top - frame.top - frame.width * 233.5 / 825 - 42) < 1;
                    })()
                    """);
                Assert.Equal(CardDeckMode.Stack, session.ReadSnapshot().Mode);
                await Pointer("mouseReleased", latchCenter.X, latchCenter.Y + 7, 0);
                const string fullyOpen = """
                    (() => {
                        const frame = document.querySelector('.deck-expanded-prop .focus-iv-frame')?.getBoundingClientRect();
                        if (!frame) return false;
                        const shutter = document.querySelector('[data-focus-v-part=shutter]').getBoundingClientRect();
                        const ruby = document.querySelector('.focus-iv-ruby').getBoundingClientRect();
                        return Math.abs(frame.width - 288) < 1
                            && Math.abs((shutter.top - frame.top) * 825 / frame.width - 473.5) < 1
                            && Math.abs((ruby.top - frame.top) * 825 / frame.width - 98) < 1
                            && frame.bottom <= innerHeight;
                    })()
                    """;
                await WaitFor(fullyOpen, () => Volatile.Read(ref hitRegions).Any(rect => rect.Height >= 270));
                await WaitFor(renderCheck);
                Assert.Equal(CardDeckMode.Expanded, session.ReadSnapshot().Mode);
                var expandedRegions = Volatile.Read(ref hitRegions);
                Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(10, 10), expandedRegions,
                    CardDeckMode.Expanded, "center", window.Width, window.Height));
                Assert.Equal("true", await web.CoreWebView2.ExecuteScriptAsync(
                    "document.querySelectorAll('.focus-iv button').length === 7 && !document.querySelector('.focus-iv-controls')"));
                foreach (var (key, minutes) in new[] { ("Home", 10), ("End", 50), ("ArrowLeft", 25) })
                {
                    await web.CoreWebView2.ExecuteScriptAsync(
                        $$"""
                        document.querySelector('[role=slider]').dispatchEvent(
                            new KeyboardEvent('keydown', { key: '{{key}}', bubbles: true, cancelable: true }));
                        """);
                    await WaitFor($"document.querySelector('[role=slider]').getAttribute('aria-valuetext') === '{minutes} 分钟'",
                        () => Remaining() == minutes * 60);
                }
                await web.CoreWebView2.ExecuteScriptAsync("""
                    document.querySelector('.focus-iv-set-wheel').dispatchEvent(
                        new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
                    """);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('15:00')");
                async Task<(double X, double Y, double Height)> Center(string selector)
                {
                    using var bounds = JsonDocument.Parse(await web.CoreWebView2.ExecuteScriptAsync(
                        $$"""
                        (() => {
                            const rect = document.querySelector({{JsonSerializer.Serialize(selector)}}).getBoundingClientRect();
                            return [rect.x + rect.width / 2, rect.y + rect.height / 2, rect.height];
                        })()
                        """));
                    return (bounds.RootElement[0].GetDouble(), bounds.RootElement[1].GetDouble(),
                        bounds.RootElement[2].GetDouble());
                }

                async Task Pointer(string type, double x, double y, int buttons)
                {
                    await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        JsonSerializer.Serialize(new { type, x, y, button = "left", buttons, clickCount = 1 }));
                }

                int Remaining() => session.ReadSnapshot().Cards.Single(card => card.Kind == CardKind.Focus).FocusDetail!.RemainingSeconds;

                var wheel = await Center(".focus-iv-set-wheel:last-child");
                var movedY = wheel.Y - wheel.Height * 0.95;
                await Pointer("mousePressed", wheel.X, wheel.Y, 1);
                await Pointer("mouseMoved", wheel.X, movedY, 1);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('17:00')");
                Assert.Equal(900, Remaining());
                await Pointer("mouseReleased", wheel.X, movedY, 0);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('17:00')",
                    () => Remaining() == 1_020);

                await web.CoreWebView2.ExecuteScriptAsync("""
                    const wheel = document.querySelector('.focus-iv-set-wheel:last-child');
                    for (let notch = 0; notch < 4; notch++) {
                        wheel.dispatchEvent(new WheelEvent('wheel', { deltaY: -120, bubbles: true }));
                    }
                    """);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('21:00')");
                Assert.Equal(1_020, Remaining());
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('21:00')",
                    () => Remaining() == 1_260);

                var lowerHalf = wheel.Y + wheel.Height / 4;
                await Pointer("mousePressed", wheel.X, lowerHalf, 1);
                await Pointer("mouseReleased", wheel.X, lowerHalf, 0);
                await WaitFor("document.querySelector('[role=timer]')?.getAttribute('aria-label').endsWith('20:00')",
                    () => Remaining() == 1_200);

                var ready = session.ReadSnapshot();
                var focusCard = ready.Cards.Single(card => card.Kind == CardKind.Focus);
                var running = focusCard.FocusDetail! with { Status = "专注中", IsRunning = true, CanStop = true };
                void PaintFocus(CardFocusDetail detail) => surface.PostEvent(new
                {
                    type = "deck.snapshot",
                    payload = ready with { Cards = [focusCard with { FocusDetail = detail }] },
                });
                PaintFocus(running);
                await WaitFor("document.querySelector('[role=slider]').getAttribute('aria-disabled') === 'true'");
                await web.CoreWebView2.ExecuteScriptAsync("""
                    window.focusDrumFrames = new Set();
                    let n = 0;
                    function sampleFocusDrum() {
                        focusDrumFrames.add(document.querySelector('.focus-v-drums').toDataURL());
                        if (++n < 31) requestAnimationFrame(sampleFocusDrum);
                    }
                    requestAnimationFrame(sampleFocusDrum);
                    """);
                PaintFocus(running with { RemainingSeconds = 1_199 });
                await WaitFor("document.querySelector('[role=timer]').ariaLabel.endsWith('19:59') && focusDrumFrames.size > 6");
                PaintFocus(running with { Status = "刚完成", RemainingSeconds = 0, IsRunning = false, CanStop = false });
                await WaitFor("""
                    document.querySelector('.focus-iv-cue')?.textContent === '刚完成' &&
                        document.querySelector('[role=timer]').ariaLabel.endsWith('00:00') &&
                        document.querySelector('button[aria-label="结束并复位"]').disabled === false
                    """);
                await WaitFor("""
                    !document.querySelector('.focus-iv-cue') &&
                        document.querySelector('button[aria-label="结束并复位"]').disabled === false
                    """);
                PaintFocus(focusCard.FocusDetail!);
                await WaitFor("document.querySelector('[role=timer]').ariaLabel.endsWith('20:00')");

                Assert.True(window.TryRequestCollapse());
                await WaitFor("""
                    (() => {
                        const frame = document.querySelector('.deck-expanded-prop .focus-iv-frame')?.getBoundingClientRect();
                        return frame && frame.height > 160 && frame.height < 260;
                    })()
                    """, () => session.ReadSnapshot().Mode == CardDeckMode.Expanded);
                await WaitFor("document.querySelector('.deck-expanded-prop') === null && document.querySelector('.focus-iv-frame') !== null");
                Assert.Equal(CardDeckMode.Stack, session.ReadSnapshot().Mode);
                Assert.Equal(1_200, Remaining());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void WebView2SurfaceHost_uses_transparent_composition_only_when_requested()
    {
        StaRunner.Run(() =>
        {
            var policy = new WebSurfacePolicy("https://fixture.fgopet.invalid/index.html", ["ping"]);
            var assets = Path.Combine(Path.GetTempPath(), "fgopet-deck-assets-" + Guid.NewGuid().ToString("N"));
            var profile = Path.Combine(Path.GetTempPath(), "fgopet-deck-profile-" + Guid.NewGuid().ToString("N"));

            using var standardHost = new WebView2SurfaceHost(
                policy,
                assets,
                profile,
                (_, _) => ValueTask.FromResult(new WebSurfaceCommandResult(true)));
            Assert.False(standardHost.UsesTransparentComposition);
            Assert.IsType<WebView2>(standardHost.Children[0]);
            standardHost.Dispose();
            Assert.Equal(WebSurfaceState.Closed, standardHost.State);

            using var transparentHost = new WebView2SurfaceHost(
                policy,
                assets,
                profile,
                (_, _) => ValueTask.FromResult(new WebSurfaceCommandResult(true)),
                useTransparentComposition: true);
            Assert.True(transparentHost.UsesTransparentComposition);
            var composition = Assert.IsType<WebView2CompositionControl>(transparentHost.Children[0]);
            Assert.Equal(System.Drawing.Color.Transparent, composition.DefaultBackgroundColor);
            transparentHost.Dispose();
            Assert.Equal(WebSurfaceState.Closed, transparentHost.State);
        });
    }

    [Fact]
    public void CardDeckWindow_hit_region_honors_reported_rects_and_cold_start_fallbacks()
    {
        var regions = new[] { new CardDeckHitRect(20, 40, 100, 60) };
        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(70, 70), regions, CardDeckMode.Stack, "center", 540, 300));
        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(16, 40), regions, CardDeckMode.Stack, "center", 540, 300));
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(10, 40), regions, CardDeckMode.Stack, "center", 540, 300));

        // Active pointer drag unlocks the entire 540x300 transparent stage so cards never freeze at borders
        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(10, 40), regions, CardDeckMode.Stack, "center", 540, 300, pointerDragActive: true));
        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(535, 295), regions, CardDeckMode.Stack, "center", 540, 300, pointerDragActive: true));
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(-5, 40), regions, CardDeckMode.Stack, "center", 540, 300, pointerDragActive: true));
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(545, 40), regions, CardDeckMode.Stack, "center", 540, 300, pointerDragActive: true));

        IReadOnlyList<CardDeckHitRect> empty = Array.Empty<CardDeckHitRect>();

        // Pure Live2D idle leaves no peeking corner hit region
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(270, 150), empty, CardDeckMode.IdlePeek, "center", 540, 300));

        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(270, 150), empty, CardDeckMode.Stack, "center", 540, 300));
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(20, 20), empty, CardDeckMode.Stack, "center", 540, 300));

        Assert.True(CardDeckWindow.IsPointInHitRegion(new Point(270, 150), empty, CardDeckMode.Expanded, "center", 540, 300));
        Assert.False(CardDeckWindow.IsPointInHitRegion(new Point(2, 2), empty, CardDeckMode.Expanded, "center", 540, 300));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void CardDeckCoordinator_compute_placement_centers_over_portrait_and_clamps_across_dpis(double scale)
    {
        var dpi = new Dpi2(scale, scale);
        var workArea = new DeviceRect(0, 0, (int)(1920 * scale), (int)(1080 * scale));

        var midPortrait = new DeviceRect((int)(900 * scale), (int)(320 * scale), (int)(266 * scale), (int)(338 * scale));
        var (centerBounds, centerSide, centerOffsetX) = CardDeckCoordinator.ComputePlacement(midPortrait, workArea, dpi);
        Assert.Equal("center", centerSide);
        Assert.True(Math.Abs(centerOffsetX) <= 1.0);
        var portraitCenterX = midPortrait.Left + midPortrait.Width / 2.0;
        var cardCenterX = centerBounds.Left + centerBounds.Width / 2.0;
        Assert.True(Math.Abs(cardCenterX - portraitCenterX) <= 2.0);
        // Anchors at collarbone (~54%) so head/glasses/chin stay completely uncovered
        Assert.True(centerBounds.Top >= midPortrait.Top + (int)Math.Round(midPortrait.Height * 0.50));
        AssertFullyInside(centerBounds, workArea);

        var leftEdgePortrait = new DeviceRect(0, (int)(320 * scale), (int)(266 * scale), (int)(338 * scale));
        var (clampedBounds, clampedSide, clampedOffsetX) = CardDeckCoordinator.ComputePlacement(leftEdgePortrait, workArea, dpi);
        Assert.Equal("center", clampedSide);
        Assert.True(clampedOffsetX < -50.0);
        AssertFullyInside(clampedBounds, workArea);

        var nearBottom = new DeviceRect(leftEdgePortrait.Left, workArea.Bottom - leftEdgePortrait.Height,
            leftEdgePortrait.Width, leftEdgePortrait.Height);
        var expandedHeight = CardDeckWindow.ExpandedPropHeightDip;
        var closed = CardDeckCoordinator.ComputePlacement(nearBottom, workArea, dpi, anchorHeightDip: expandedHeight);
        var opened = CardDeckCoordinator.ComputePlacement(nearBottom, workArea, dpi,
            heightDip: expandedHeight, anchorHeightDip: expandedHeight);
        Assert.Equal(closed.WindowBounds.Top, opened.WindowBounds.Top);
        Assert.True(opened.WindowBounds.Height > closed.WindowBounds.Height);
        AssertFullyInside(opened.WindowBounds, workArea);
    }

    [Fact]
    public void PortraitWindowCoordinator_pure_portrait_tap_decouples_left_click_from_chat()
    {
        StaRunner.Run(() =>
        {
            var window = new PortraitWindow(new AttachedPanelViewModel(TimeProvider.System));
            var surface = new SampleTapPortraitSurface();
            using var coordinator = new PortraitWindowCoordinator(
                window,
                surface,
                new MemoryPlacementStore(),
                new FixedScreenService())
            {
                UsePurePortraitTap = true,
            };

            var chatRequests = 0;
            window.ChatRequested += () => chatRequests++;

            try
            {
                Assert.True(coordinator.OnPointerDown(new Point(40, 40)));
                Assert.True(coordinator.OnPointerUp(new Point(40, 40)));
                Assert.Equal(1, surface.TapCount);
                Assert.Equal(0, chatRequests);

                coordinator.UsePurePortraitTap = false;
                Assert.True(coordinator.OnPointerDown(new Point(40, 40)));
                Assert.True(coordinator.OnPointerUp(new Point(40, 40)));
                Assert.Equal(2, surface.TapCount);
                Assert.Equal(1, chatRequests);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task CardDeckIconStore_validates_bounds_and_evicts_oldest()
    {
        const string TinyPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        var store = new CardDeckIconStore();

        Assert.Null(store.RegisterPngDataUrl(null));
        Assert.Null(store.RegisterPngDataUrl("https://evil.invalid/icon.png"));
        Assert.Null(store.RegisterPngDataUrl("data:image/jpeg;base64,/9j/4AAQ"));

        var ids = new List<string>();
        for (var i = 0; i < 34; i++)
        {
            var id = store.RegisterPngDataUrl(TinyPng)!;
            Assert.Matches("^[a-zA-Z0-9.-]{1,64}$", id);
            ids.Add(id);
        }

        Assert.Equal(32, store.Count);
        Assert.Null(await store.LoadAsync(ids[0], CancellationToken.None));
        Assert.Null(await store.LoadAsync(ids[1], CancellationToken.None));
        Assert.Equal(TinyPng, await store.LoadAsync(ids[^1], CancellationToken.None));

        store.Remove(ids[^1]);
        Assert.Null(await store.LoadAsync(ids[^1], CancellationToken.None));
    }

    [Fact]
    public void WindowsShellIconExtractor_extracts_icons_thumbnails_snippets_and_rejects_unc()
    {
        Assert.False(WindowsShellIconExtractor.IsSafeLocalPath(@"\\server\share\secret.txt"));
        Assert.False(WindowsShellIconExtractor.IsSafeLocalPath("relative.txt"));
        Assert.Null(WindowsShellIconExtractor.TryInspectDroppedPath(@"\\server\share\secret.txt"));

        var root = Path.Combine(Path.GetTempPath(), "fgopet-drop-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var txtPath = Path.Combine(root, "notes.txt");
            File.WriteAllText(txtPath, "   第一行摘要内容\n第二行正文");

            var rsPath = Path.Combine(root, "main.rs");
            File.WriteAllText(rsPath, "fn main() {}\n");

            var ps1Path = Path.Combine(root, "deploy.ps1");
            File.WriteAllText(ps1Path, "Write-Host 'ok'\n");

            var tsvPath = Path.Combine(root, "data.tsv");
            File.WriteAllText(tsvPath, "col1\tcol2\n");

            var pngPath = Path.Combine(root, "preview.png");
            StaRunner.Run(() =>
            {
                var wb = new WriteableBitmap(16, 16, 96, 96, PixelFormats.Bgra32, null);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(wb));
                using (var fs = File.Create(pngPath))
                {
                    encoder.Save(fs);
                }

                var store = new CardDeckIconStore();

                var txtReq = WindowsShellIconExtractor.TryInspectDroppedPath(txtPath, store);
                Assert.NotNull(txtReq);
                Assert.False(txtReq!.IsDirectory);
                Assert.False(txtReq.IsImage);
                Assert.Equal("TXT", txtReq.ExtensionBadge);
                Assert.Equal("cobalt", txtReq.AccentToken);
                Assert.Equal("第一行摘要内容", txtReq.PreviewNote);
                Assert.NotNull(txtReq.IconAssetId);

                var rsReq = WindowsShellIconExtractor.TryInspectDroppedPath(rsPath, store);
                Assert.NotNull(rsReq);
                Assert.Equal("RS", rsReq!.ExtensionBadge);
                Assert.Equal("cobalt", rsReq.AccentToken);
                Assert.Equal("fn main() {}", rsReq.PreviewNote);

                var ps1Req = WindowsShellIconExtractor.TryInspectDroppedPath(ps1Path, store);
                Assert.NotNull(ps1Req);
                Assert.Equal("PS1", ps1Req!.ExtensionBadge);
                Assert.Equal("cobalt", ps1Req.AccentToken);
                Assert.Equal("Write-Host 'ok'", ps1Req.PreviewNote);

                var tsvReq = WindowsShellIconExtractor.TryInspectDroppedPath(tsvPath, store);
                Assert.NotNull(tsvReq);
                Assert.Equal("TSV", tsvReq!.ExtensionBadge);
                Assert.Equal("emerald", tsvReq.AccentToken);
                Assert.Equal("col1 col2", tsvReq.PreviewNote);

                var imgReq = WindowsShellIconExtractor.TryInspectDroppedPath(pngPath, store);
                Assert.NotNull(imgReq);
                Assert.True(imgReq!.IsImage);
                Assert.Equal("PNG", imgReq.ExtensionBadge);
                Assert.NotNull(imgReq.IconAssetId);

                var dirReq = WindowsShellIconExtractor.TryInspectDroppedPath(root, store);
                Assert.NotNull(dirReq);
                Assert.True(dirReq!.IsDirectory);
                Assert.Equal("DIR", dirReq.ExtensionBadge);
                Assert.Equal("amber", dirReq.AccentToken);
                Assert.NotNull(dirReq.IconAssetId);
            });
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void WindowCatchStateMachine_locks_only_after_continuous_half_second_hover()
    {
        var sm = new WindowCatchStateMachine();
        var t0 = DateTimeOffset.Parse("2026-11-20T05:00:00Z");

        sm.OnMoveStart();

        var first = sm.OnTick(true, t0);
        Assert.True(first.Progress > 0 && first.Progress < 0.1);
        Assert.False(first.JustLocked);

        var mid = sm.OnTick(true, t0 + TimeSpan.FromMilliseconds(250));
        Assert.InRange(mid.Progress, 0.49, 0.51);
        Assert.False(mid.JustLocked);

        // Brief pass-through resets timer cleanly
        var left = sm.OnTick(false, t0 + TimeSpan.FromMilliseconds(300));
        Assert.Equal(0.0, left.Progress);
        Assert.False(left.JustLocked);

        // Continuous >= 500ms hover locks exactly once per drag
        sm.OnTick(true, t0 + TimeSpan.FromMilliseconds(350));
        var almost = sm.OnTick(true, t0 + TimeSpan.FromMilliseconds(600));
        Assert.InRange(almost.Progress, 0.49, 0.51);
        Assert.False(almost.JustLocked);

        var locked = sm.OnTick(true, t0 + TimeSpan.FromMilliseconds(860));
        Assert.Equal(1.0, locked.Progress);
        Assert.True(locked.JustLocked);

        var subsequent = sm.OnTick(true, t0 + TimeSpan.FromMilliseconds(1000));
        Assert.Equal(1.0, subsequent.Progress);
        Assert.False(subsequent.JustLocked);

        sm.OnMoveEnd();
        Assert.False(sm.IsLockedForCurrentDrag);
    }

    [Fact]
    public void WindowFeedWatcher_title_bar_band_and_text_drop_extractor_enforce_boundaries()
    {
        Assert.True(WindowFeedWatcher.IsCursorInTitleBar(200, 120, left: 100, top: 100, right: 600, bottom: 500));
        Assert.False(WindowFeedWatcher.IsCursorInTitleBar(200, 220, left: 100, top: 100, right: 600, bottom: 500));
        Assert.False(WindowFeedWatcher.IsCursorInTitleBar(90, 120, left: 100, top: 100, right: 600, bottom: 500));

        StaRunner.Run(() =>
        {
            var textObj = new DataObject(DataFormats.UnicodeText, "  https://example.com/guide  ");
            Assert.True(WindowsShellIconExtractor.HasDroppablePayload(textObj));
            Assert.Equal("https://example.com/guide", WindowsShellIconExtractor.TryExtractDroppedText(textObj));
            Assert.Empty(WindowsShellIconExtractor.TryExtractDroppedLocalPaths(textObj));

            var longText = new DataObject(DataFormats.UnicodeText, new string('x', 4200));
            Assert.Equal(4000, WindowsShellIconExtractor.TryExtractDroppedText(longText)!.Length);
        });
    }

    [Fact]
    public void ScreenCaptureOverlayStateMachine_and_fullscreen_and_png_helpers_enforce_contracts()
    {
        Assert.True(WindowFeedWatcher.IsFullScreenRect(0, 0, 1920, 1080, 0, 0, 1920, 1080));
        Assert.False(WindowFeedWatcher.IsFullScreenRect(100, 100, 1600, 900, 0, 0, 1920, 1080));

        var sm = new ScreenCaptureOverlayStateMachine(1920, 1080);
        Assert.Equal(ScreenCapturePhase.Idle, sm.Phase);
        Assert.True(sm.IsMaskVisible);

        // 1. Rubber-band selection -> releases into AdjustableBox (does not immediately send)
        sm.OnPointerDown(new Point(100, 100));
        sm.OnPointerMove(new Point(300, 250));
        sm.OnPointerUp(new Point(300, 250));
        Assert.Equal(ScreenCapturePhase.AdjustableBox, sm.Phase);
        Assert.Equal(new Rect(100, 100, 200, 150), sm.SelectionRect);
        Assert.True(sm.IsMaskVisible);

        // 2. Resize East edge handle -> adjusts width while staying in AdjustableBox
        Assert.Equal(ScreenCaptureHandle.East, sm.HitTestHandle(new Point(300, 175)));
        sm.OnPointerDown(new Point(300, 175));
        Assert.Equal(ScreenCapturePhase.Resizing, sm.Phase);
        sm.OnPointerMove(new Point(360, 175));
        sm.OnPointerUp(new Point(360, 175));
        Assert.Equal(ScreenCapturePhase.AdjustableBox, sm.Phase);
        Assert.Equal(new Rect(100, 100, 260, 150), sm.SelectionRect);

        // 3. Drag center -> hides full-screen mask and morphs into DraggingPhotoCard;
        //    releasing outside portrait reverts to AdjustableBox to prevent accidental send
        Assert.Equal(ScreenCaptureHandle.Interior, sm.HitTestHandle(new Point(200, 175)));
        sm.OnPointerDown(new Point(200, 175));
        sm.OnPointerMove(new Point(240, 200), isOverPortrait: false);
        Assert.Equal(ScreenCapturePhase.DraggingPhotoCard, sm.Phase);
        Assert.False(sm.IsMaskVisible);
        sm.OnPointerUp(new Point(240, 200), isOverPortrait: false);
        Assert.Equal(ScreenCapturePhase.AdjustableBox, sm.Phase);
        Assert.True(sm.IsMaskVisible);
        Assert.Equal(new Rect(100, 100, 260, 150), sm.SelectionRect);

        // 4. Drag center onto portrait -> completes immediately on release without 0.5s wait
        sm.OnPointerDown(new Point(200, 175));
        sm.OnPointerMove(new Point(500, 500), isOverPortrait: true);
        Assert.Equal(ScreenCapturePhase.DraggingPhotoCard, sm.Phase);
        Assert.True(sm.IsOverPortraitTarget);
        sm.OnPointerUp(new Point(500, 500), isOverPortrait: true);
        Assert.Equal(ScreenCapturePhase.Completed, sm.Phase);

        StaRunner.Run(() =>
        {
            var wb = new WriteableBitmap(64, 48, 96, 96, PixelFormats.Bgra32, null);
            var ok = WindowsShellIconExtractor.TryEncodeBitmapSourcePngAndThumbnail(
                wb,
                out var fullPng,
                out var thumbDataUrl,
                out var w,
                out var h);
            Assert.True(ok);
            Assert.Equal(64, w);
            Assert.Equal(48, h);
            Assert.NotEmpty(fullPng);
            Assert.StartsWith("data:image/png;base64,", thumbDataUrl);
        });
    }

    private static void AssertFullyInside(DeviceRect bounds, DeviceRect workArea)
    {
        Assert.True(bounds.Left >= workArea.Left);
        Assert.True(bounds.Top >= workArea.Top);
        Assert.True(bounds.Right <= workArea.Right);
        Assert.True(bounds.Bottom <= workArea.Bottom);
    }

    private sealed class SampleTapPortraitSurface : IPortraitSurface, IPortraitTapSurface, IPortraitFrame
    {
        private readonly TextBlock _content = new() { Text = "tap fixture" };

        public int TapCount { get; private set; }
        public PortraitGeometry Geometry { get; } = PortraitLayout.Calculate(
            new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 50, 300), 0.5, new Dpi2(1, 1));
        public IPortraitFrame CurrentFrame => this;
        public event EventHandler? StateChanged { add { } remove { } }

        public Task ActivateAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
        public void SetExpression(ExpressionSemantic semantic) { }
        public void SetScale(double scale) { }
        public void ApplyDpi(Dpi2 dpi) { }
        public FrameworkElement CreateView() => _content;
        public void Present(FrameworkElement view) { }
        public bool IsHit(Point portraitLocalPoint) => true;
        public void OnPortraitTap() => TapCount++;
    }

    private sealed class MemoryPlacementStore : IWindowPlacementStore
    {
        public string Location => "memory";
        public WindowPlacement? Value { get; set; }
        public WindowPlacement? Load() => Value;
        public void Save(WindowPlacement placement) => Value = placement;
        public WindowPlacement? Load(string slot) => slot == WindowPlacementSlots.Portrait ? Value : null;
        public void Save(string slot, WindowPlacement placement) { if (slot == WindowPlacementSlots.Portrait) Value = placement; }
    }

    private sealed class FixedScreenService : IScreenLayoutService
    {
        public IReadOnlyList<MonitorInfo> GetMonitors() =>
            [new MonitorInfo("display", new DeviceRect(0, 0, 2000, 1200), true)];
        public Dpi2 GetDpi(string monitorId) => new(1, 1);
    }
}
