using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
