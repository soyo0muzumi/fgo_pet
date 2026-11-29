using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using FgoPet.App.Main;
using FgoPet.App.Panels;
using FgoPet.App.Portraits;
using FgoPet.App.Tray;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Core.Packs;
using FgoPet.Core.Panels;
using FgoPet.Core.Portraits;
using FgoPet.Core.Windowing;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Windowing;
using Xunit;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.UiSdk;
using FgoPet.App.Bootstrap;
using Microsoft.Extensions.DependencyInjection;

namespace FgoPet.Windows.Tests.Windowing;

[Trait("Category", "WindowsIntegration")]
public sealed class PortraitWindowIntegrationTests
{
    [Fact]
    public void Closing_never_shown_portrait_preserves_its_saved_placement() => StaRun(() =>
    {
        var window = new PortraitWindow(new AttachedPanelViewModel(TimeProvider.System));
        var controller = new PortraitController(new EmptyRepository(), new ExpressionResolver(),
            new PortraitSnapshotCache(), new Dpi2(1, 1));
        var saved = new WindowPlacement("screen", 55, 65, 1, 1, 200, 240);
        var storage = new MemoryPlacementStore { Value = saved };
        using var coordinator = new PortraitWindowCoordinator(window, controller, storage, new FixedScreenService());
        window.Close();
        Assert.Equal(saved, storage.Value);
    });

    [Fact]
    public void Released_pointer_cancels_stale_press_before_window_drag()
    {
        StaRun(() =>
        {
            var window = new PortraitWindow(new AttachedPanelViewModel(TimeProvider.System));
            var controller = new PortraitController(new EmptyRepository(), new ExpressionResolver(),
                new PortraitSnapshotCache(), new Dpi2(1, 1));
            using var coordinator = new PortraitWindowCoordinator(window, controller,
                new MemoryPlacementStore(), new FixedScreenService());
            try
            {
                var field = typeof(PortraitWindowCoordinator).GetField("_gesture",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var gesture = Assert.IsType<PointerGestureRecognizer>(field.GetValue(coordinator));
                gesture.Press(new Point(0, 0), isSecondary: false);
                Assert.False(coordinator.OnPointerMove(new Point(50, 50), primaryButtonPressed: false));
                Assert.Equal(GestureEvent.None, gesture.Release(new Point(50, 50)));
                Assert.False(coordinator.OnPointerMove(new Point(100, 100), primaryButtonPressed: true));
            }
            finally { window.Close(); }
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);

    [Theory]
    [InlineData(1.0, false)]
    [InlineData(1.5, false)]
    [InlineData(2.0, false)]
    [InlineData(1.0, true)]
    [InlineData(1.5, true)]
    [InlineData(2.0, true)]
    public void Today_placement_avoids_visible_focus_controls(double scale, bool running)
    {
        StaRun(() =>
        {
            var focus = new FakeFocusService();
            var panel = new AttachedPanelViewModel(TimeProvider.System,
                new FocusCompactViewModel(focus));
            var window = new PortraitWindow(panel) { Left = 1200, Top = 100 };
            try
            {
                panel.PortraitClick();
                panel.FocusClick();
                if (running)
                {
                    focus.Start(FocusPresetCatalog.Short, "fixture-character");
                    focus.RaiseChanged();
                }
                var dpi = new Dpi2(scale, scale);
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360), 0.5, dpi);
                var area = new DeviceRect(0, 0, (int)(1600 * scale), (int)(1000 * scale));
                var controls = window.ArrangeOverlayPanel(geometry, area, dpi);
                var portrait = window.PortraitScreenBounds;
                var bounds = new DeviceRect((int)Math.Round(portrait.X * scale),
                    (int)Math.Round(portrait.Y * scale), (int)Math.Round(portrait.Width * scale),
                    (int)Math.Round(portrait.Height * scale));
                var today = TransientSurfacePlacement.Place(window.GetTransientAnchor(bounds), area, dpi, 320, 400);
                Assert.True(today.Right <= controls.Left || today.Left >= controls.Right
                    || today.Bottom <= controls.Top || today.Top >= controls.Bottom);
                if (running) { focus.Stop(); focus.RaiseChanged(); }
                panel.Escape();
                panel.Escape();
                Assert.False(window.IsAttachedPanelVisible);
                Assert.Equal(bounds, window.GetTransientAnchor(bounds));
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(800, 1.0)]
    [InlineData(100, 1.5)]
    [InlineData(800, 1.5)]
    [InlineData(100, 2.0)]
    [InlineData(800, 2.0)]
    public void Actual_icon_rail_stays_adjacent_to_portrait_on_either_side(double left, double scale)
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System, new FocusCompactViewModel(new FakeFocusService()));
            var window = new PortraitWindow(panel) { Left = left, Top = 100 };
            try
            {
                panel.PortraitClick();
                var dpi = new Dpi2(scale, scale);
                var geometry = PortraitLayout.Calculate(new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360), 0.5, dpi);
                var area = new DeviceRect(0, 0, (int)(1000 * scale), (int)(800 * scale));
                var host = Assert.IsType<ContentControl>(window.FindName("PanelHost"));
                var view = Assert.IsType<AttachedPanelView>(host.Content);
                var chat = Assert.IsType<Button>(view.FindName("ChatEntryButton"));
                var more = Assert.IsType<Button>(view.FindName("MoreEntryButton"));
                foreach (var state in new[] { 0, 1, 2 })
                {
                    if (state == 1) more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (state == 2) panel.FocusClick();
                    var bounds = window.ArrangeOverlayPanel(geometry, area, dpi);
                    var size = new Size(bounds.Width / scale, bounds.Height / scale);
                    host.Measure(size);
                    host.Arrange(new Rect(size));
                    if (state == 2)
                    {
                        Assert.False(chat.IsVisible);
                        var card = Assert.IsType<Border>(view.FindName("CardSurface"));
                        var cardLeft = bounds.Left / scale + card.TranslatePoint(new Point(), host).X;
                        var portraitBounds = window.PortraitScreenBounds;
                        Assert.True(cardLeft >= portraitBounds.Right || cardLeft + card.ActualWidth <= portraitBounds.X);
                        continue;
                    }
                    var iconLeft = bounds.Left / scale + chat.TranslatePoint(new Point(), host).X;
                    var portrait = window.PortraitScreenBounds;
                    var gap = left > 500 ? portrait.X - iconLeft - chat.ActualWidth : iconLeft - portrait.Right;
                    Assert.Equal(12, gap, 3);
                    if (state == 2)
                    {
                        var card = Assert.IsType<Border>(view.FindName("CardSurface"));
                        Assert.Equal(Visibility.Visible, card.Visibility);
                        var cardLeft = bounds.Left / scale + card.TranslatePoint(new Point(), host).X;
                        var cardGap = left > 500 ? iconLeft - cardLeft - card.ActualWidth : cardLeft - iconLeft - chat.ActualWidth;
                        Assert.Equal(8, cardGap, 3);
                    }
                }
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(100)]
    [InlineData(600)]
    public void Expanding_quick_actions_keeps_the_icon_rail_top_fixed_near_the_right_edge(double top)
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 800, Top = top };
            try
            {
                panel.PortraitClick();
                var geometry = PortraitLayout.Calculate(new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360), 0.5, new Dpi2(1, 1));
                var area = new DeviceRect(0, 0, 1000, 800);
                var compact = window.ArrangeOverlayPanel(geometry, area, new Dpi2(1, 1));
                var host = Assert.IsType<ContentControl>(window.FindName("PanelHost"));
                var view = Assert.IsType<AttachedPanelView>(host.Content);
                var more = Assert.IsType<Button>(view.FindName("MoreEntryButton"));
                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var expanded = window.ArrangeOverlayPanel(geometry, area, new Dpi2(1, 1));
                Assert.True(expanded.Height > compact.Height);
                Assert.Equal(compact.Top, expanded.Top);
                Assert.Equal(compact.Left, expanded.Left);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Panel_side_does_not_oscillate_when_dragging_around_the_right_edge_threshold(double scale)
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 519, Top = 100 };
            try
            {
                panel.PortraitClick();
                var dpi = new Dpi2(scale, scale);
                var geometry = PortraitLayout.Calculate(new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360), 0.5, dpi);
                var area = new DeviceRect(0, 0, (int)(1000 * scale), (int)(800 * scale));
                var first = window.ArrangeOverlayPanel(geometry, area, dpi);
                Assert.True(first.Right <= window.PortraitScreenBounds.X * scale);
                foreach (var left in new[] { 517, 519, 516, 519 })
                {
                    window.MovePortraitToDevice(new DevicePoint((int)(left * scale), (int)(100 * scale)), dpi);
                    var bounds = window.ArrangeOverlayPanel(geometry, area, dpi);
                    Assert.True(bounds.Right <= window.PortraitScreenBounds.X * scale);
                }
                window.MovePortraitToDevice(new DevicePoint((int)(450 * scale), (int)(100 * scale)), dpi);
                var returned = window.ArrangeOverlayPanel(geometry, area, dpi);
                Assert.True(returned.Left >= window.PortraitScreenBounds.Right * scale);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Portrait_host_consumes_registered_renderer_content_and_disposal_discards_queued_updates()
    {
        StaRun(() =>
        {
            var surface = new SamplePortraitSurface();
            var services = new ServiceCollection().AddFgoPet([], includeFocus: false);
            services.AddSingleton<IPortraitSurface>(surface);
            using var provider = services.BuildServiceProvider();
            var coordinator = provider.GetRequiredService<PortraitWindowCoordinator>();
            var window = provider.GetRequiredService<PortraitWindow>();
            try
            {
                surface.RaiseChanged();
                StaRunner.Pump();
                Assert.Equal(1, surface.ViewsCreated);
                Assert.Same(surface.Content, Assert.IsType<ContentControl>(window.FindName("Portrait")).Content);
                Assert.Equal(surface.Geometry.LogicalSize.Width, window.PortraitScreenBounds.Width);
                var presents = surface.Presents;
                surface.RaiseChanged();
                coordinator.Dispose();
                Assert.Equal(0, surface.Subscribers);
                StaRunner.Pump();
                Assert.Equal(presents, surface.Presents);
            }
            finally { window.Close(); }
        });
    }

    private sealed class SamplePortraitSurface : IPortraitSurface, IPortraitFrame
    {
        public TextBlock Content { get; } = new() { Text = "sample renderer" };
        public PortraitGeometry Geometry { get; } = PortraitLayout.Calculate(
            new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 50, 300), 0.5, new Dpi2(1, 1));
        public IPortraitFrame CurrentFrame => this;
        public Task ActivateAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
        public void SetExpression(ExpressionSemantic semantic) { }
        public void SetScale(double scale) { }
        public int ViewsCreated { get; private set; }
        public int Presents { get; private set; }
        public event EventHandler? StateChanged;
        public int Subscribers => StateChanged?.GetInvocationList().Length ?? 0;
        public void RaiseChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
        public FrameworkElement CreateView() { ViewsCreated++; return Content; }
        public void Present(FrameworkElement view) { Assert.Same(Content, view); Presents++; }
        public bool IsHit(Point portraitLocalPoint) => true;
        public void ApplyDpi(Dpi2 dpi) { }
    }

    [Fact]
    public void User_hidden_character_stays_hidden_on_renderer_updates_and_tray_restores_same_window()
    {
        StaRun(() =>
        {
            var surface = new SamplePortraitSurface();
            var portrait = new PortraitWindow();
            using var coordinator = new PortraitWindowCoordinator(portrait,surface,new MemoryPlacementStore(),new FixedScreenService());
            using var tray = new TrayService();
            using var ui = new DesktopAppUi(tray,null!,new FgoPet.App.Settings.SettingsViewModel(),portrait,coordinator,
                new WindowLifetime(),null!,surface);
            ui.InitializeTray();
            surface.RaiseChanged(); StaRunner.Pump();
            Assert.True(portrait.IsVisible);
            var view = portrait.PortraitContent;
            ui.PortraitMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == MarginStrings.Get("entry.hide"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            surface.RaiseChanged(); StaRunner.Pump();
            Assert.False(portrait.IsVisible);
            tray.HandleDoubleClick();
            Assert.True(portrait.IsVisible);
            Assert.Same(view,portrait.PortraitContent);
            Assert.Equal(1,surface.ViewsCreated);
            portrait.Close();
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chat_entry_retains_native_position_and_draft_after_portrait_move_hide_and_minimize(bool constrainedWorkArea)
    {
        StaRun(() =>
        {
            var vm = FgoPet.Windows.Tests.Dialogue.DialogueWindowIntegrationTests.CreateViewModel();
            using var chat = new FgoPet.App.Dialogue.DialogueWindow(vm);
            var surface = new SamplePortraitSurface();
            var portrait = new PortraitWindow();
            IScreenLayoutService screen = constrainedWorkArea
                ? new ConstrainedNativeScreenService()
                : new WindowsScreenLayoutService();
            var store = new MemoryPlacementStore();
            using var coordinator = new PortraitWindowCoordinator(portrait, surface, store, screen);
            using var tray = new TrayService();
            using var ui = new DesktopAppUi(tray, null!, new FgoPet.App.Settings.SettingsViewModel(), portrait,
                coordinator, new WindowLifetime(), null!, surface, dialogueWindow: chat, dialogue: vm,
                dialoguePlacement: new DialogueWindowPlacementCoordinator(store, screen));
            var capture = Environment.GetEnvironmentVariable("FGO_PET_ACCEPTANCE_ARTIFACTS");
            var correlation = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()))[..12];
            void Log(string stage, string result)
            {
                if (string.IsNullOrWhiteSpace(capture)) return;
                Directory.CreateDirectory(capture);
                TransientSurfacePlacement.TryReadNativeBounds(chat, out var bounds);
                File.AppendAllText(Path.Combine(capture, "placement-native.jsonl"), JsonSerializer.Serialize(new
                { timestamp = DateTimeOffset.UtcNow, correlation, stage, result, constrainedWorkArea, bounds,
                    workAreas = screen.GetMonitors().Select(item => item.WorkArea),
                    state = chat.WindowState.ToString(), width = chat.Width, height = chat.Height }) + Environment.NewLine);
            }
            void AssertConstrainedBounds(DeviceRect before, DeviceRect after, double widthDip, double heightDip)
            {
                var monitor = TransientSurfacePlacement.SelectMonitor(before, screen.GetMonitors())!;
                var dpi = screen.GetDpi(monitor.Id);
                var area = monitor.WorkArea;
                var marginX = (int)Math.Round(16 * dpi.X);
                var marginY = (int)Math.Round(16 * dpi.Y);
                var width = Math.Min((int)Math.Ceiling(widthDip * dpi.X), area.Width - 2 * marginX);
                var height = Math.Min((int)Math.Ceiling(heightDip * dpi.Y), area.Height - 2 * marginY);
                // Retain each coordinate when the requested size fits; otherwise move only enough
                // to fit inside the work area with the existing 16 DIP margin. Check size as well.
                var expected = new DeviceRect(
                    Math.Clamp(before.X, area.Left + marginX, area.Right - marginX - width),
                    Math.Clamp(before.Y, area.Top + marginY, area.Bottom - marginY - height), width, height);
                Assert.Equal(expected, after);
            }
            ui.InitializeTray(); ui.ShowPortrait(); Log("entry.dispatch", "requested");
            portrait.HandlePortraitClick(); StaRunner.Pump();
            Log("chat.open", "success");
            vm.Conversation.InputText = "retained positioned draft";
            var content = ((ContentControl)chat.FindName("ChatSurface")).Content;
            chat.Left = 80; chat.Top = 80; StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var selected));
            portrait.Left += 300; coordinator.ClampPortraitToWorkArea(); StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var afterMove));
            Assert.Equal(selected, afterMove); Log("portrait.move", "chat-retained");
            chat.Close(); portrait.HandlePortraitClick(); StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var reopened));
            Assert.Equal(selected, reopened); Log("chat.reopen", "retained");
            chat.WindowState = WindowState.Minimized; StaRunner.Pump();
            Log("chat.minimized", "ready");
            ui.ShowDialogueWindow(); StaRunner.Pump(); Log("chat.restore", "returned");
            Assert.Equal(WindowState.Normal, chat.WindowState);
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var restored));
            Assert.Equal(selected, restored);
            chat.SetExpanded(true); StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var expanded));
            AssertConstrainedBounds(selected, expanded, 824, 740);
            Log("chat.expand", "constrained");
            chat.SetExpanded(false); StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var compact));
            AssertConstrainedBounds(expanded, compact, 376, 500);
            Log("chat.collapse", "constrained");
            Assert.Same(content, ((ContentControl)chat.FindName("ChatSurface")).Content);
            Assert.Equal("retained positioned draft", vm.Conversation.InputText);
            Assert.False(portrait.IsAttachedPanelVisible);
            // Deliver the OS notification only to this isolated fixture; do not change display settings.
            chat.Left = -10000; chat.Top = -10000; StaRunner.Pump();
            SendMessage(new System.Windows.Interop.WindowInteropHelper(chat).Handle, 0x007E, 0, 0);
            StaRunner.Pump();
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(chat, out var recovered));
            var monitor = TransientSurfacePlacement.SelectMonitor(recovered, screen.GetMonitors())!;
            Assert.True(recovered.Left >= monitor.WorkArea.Left && recovered.Top >= monitor.WorkArea.Top);
            Assert.True(recovered.Right <= monitor.WorkArea.Right && recovered.Bottom <= monitor.WorkArea.Bottom);
            Log("display.notification", "recovered"); Log("flow.completed", "success");
            portrait.Close(); vm.Conversation.Dispose();
        });
    }

    // Keep real monitor identities and DPI for HWND placement; only the reported work area is smaller.
    // This reproduces a constrained runner without changing the user's display settings.
    private sealed class ConstrainedNativeScreenService : IScreenLayoutService
    {
        private readonly WindowsScreenLayoutService _native = new();

        public IReadOnlyList<MonitorInfo> GetMonitors() => _native.GetMonitors().Select(monitor =>
        {
            var dpi = GetDpi(monitor.Id);
            return monitor with { WorkArea = new DeviceRect(monitor.WorkArea.X, monitor.WorkArea.Y,
                Math.Min(monitor.WorkArea.Width, (int)Math.Floor(800 * dpi.X)),
                Math.Min(monitor.WorkArea.Height, (int)Math.Floor(600 * dpi.Y))) };
        }).ToArray();

        public Dpi2 GetDpi(string monitorId) => _native.GetDpi(monitorId);
    }

    private sealed class WindowLifetime : FgoPet.App.Lifetime.IAppLifetime
    {
        private Window? _window;
        public bool IsPetVisible => _window?.IsVisible == true;
        public void AttachPetWindow(Window window) => _window=window;
        public void ShowOrHidePet() { if (_window?.IsVisible == true) _window.Hide(); else _window?.Show(); }
        public void RequestNormalExit() { }
        public void Shutdown(int exitCode) { }
    }
    [Fact]
    public void PortraitWindow_mounts_panel_and_removes_it_from_layout_when_collapsed()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel);
            try
            {
                Assert.False(window.IsAttachedPanelVisible);

                panel.PortraitClick();
                Assert.True(window.IsAttachedPanelVisible);

                panel.PortraitClick();
                Assert.False(window.IsAttachedPanelVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Attached_panel_is_rendered_above_the_portrait_like_phase_0()
    {
        StaRun(() =>
        {
            var window = new PortraitWindow();
            try
            {
                var canvas = Assert.IsType<Canvas>(window.FindName("HostCanvas"));
                var portrait = Assert.IsAssignableFrom<UIElement>(window.FindName("Portrait"));
                var panel = Assert.IsAssignableFrom<UIElement>(window.FindName("PanelHost"));

                Assert.True(canvas.Children.IndexOf(panel) > canvas.Children.IndexOf(portrait));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Opening_and_closing_the_panel_keeps_portrait_and_host_geometry_stable()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 300.25, Top = 100.25 };
            try
            {
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(303, 603, 13, 0, 256, 240, 151, 360),
                    0.5,
                    new Dpi2(2, 2));
                window.PrepareStablePanelLayout(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(2, 2));
                var portraitBefore = window.PortraitScreenBounds;
                var hostBefore = new LogicalRect(window.Left, window.Top, window.Width, window.Height);

                panel.PortraitClick();
                window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(2, 2));
                panel.PortraitClick();

                Assert.Equal(portraitBefore, window.PortraitScreenBounds);
                Assert.Equal(hostBefore, new LogicalRect(window.Left, window.Top, window.Width, window.Height));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Stable_panel_layout_handles_an_unshown_window_with_nan_position()
    {
        StaRun(() =>
        {
            var window = new PortraitWindow();
            try
            {
                Assert.True(double.IsNaN(window.Left));
                Assert.True(double.IsNaN(window.Top));
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(303, 603, 13, 0, 256, 240, 151, 360),
                    0.5,
                    new Dpi2(2, 2));

                window.PrepareStablePanelLayout(geometry, new DeviceRect(0, 0, 1920, 1040), new Dpi2(2, 2));

                Assert.True(double.IsFinite(window.Left));
                Assert.True(double.IsFinite(window.Top));
                Assert.InRange(window.Width, 1, 1920);
                Assert.InRange(window.Height, 1, 1040);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Portrait_click_and_escape_drive_the_attached_panel_state_machine()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel);
            try
            {
                window.HandlePortraitClick();
                Assert.Equal(Core.Panels.AttachedPanelState.Compact, panel.State);

                panel.TodoClick();
                window.HandleEscape();
                Assert.Equal(Core.Panels.AttachedPanelState.Compact, panel.State);

                window.HandleEscape();
                Assert.Equal(Core.Panels.AttachedPanelState.Collapsed, panel.State);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Desktop_pet_entry_prefers_the_outer_side_of_the_portrait_and_stays_compact()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 0, Top = 0 };
            try
            {
                panel.PortraitClick();
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 50, 300),
                    0.5,
                    new Dpi2(1, 1));

                var bounds = window.ArrangeOverlayPanel(
                    geometry,
                    new DeviceRect(0, 0, 1000, 800),
                    new Dpi2(1, 1));

                var portrait = window.PortraitScreenBounds;
                Assert.True(bounds.Right <= portrait.X || bounds.Left >= portrait.Right);
                Assert.Equal(230, bounds.Width);
                // The compact entry shell is three 36 DIP entries plus 8 DIP gaps.
                Assert.Equal(132, bounds.Height);
                var host = Assert.IsType<ContentControl>(window.FindName("PanelHost"));
                Assert.Equal(132, host.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void The_running_timer_compact_body_gets_a_taller_budget_than_the_message_body()
    {
        StaRun(() =>
        {
            var focus = new FakeFocusService();
            var panel = new AttachedPanelViewModel(TimeProvider.System, new FocusCompactViewModel(focus));
            var window = new PortraitWindow(panel) { Left = 0, Top = 0 };
            try
            {
                panel.PortraitClick();
                panel.SetActiveServant("servant-mash");
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 50, 300),
                    0.5,
                    new Dpi2(1, 1));

                var messageBounds = window.ArrangeOverlayPanel(
                    geometry, new DeviceRect(0, 0, 1000, 800), new Dpi2(1, 1));
                Assert.Equal(132, messageBounds.Height);

                // Starting the session swaps the compact body to the timer; the host
                // must grow so the countdown and buttons are not clipped.
                focus.Start(FocusPresetCatalog.Short, "servant-mash");
                focus.RaiseChanged();
                var timerBounds = window.ArrangeOverlayPanel(
                    geometry, new DeviceRect(0, 0, 1000, 800), new Dpi2(1, 1));

                Assert.Equal(AttachedPanelState.Compact, panel.State);
                Assert.True(panel.IsCompactSurfaceActive);
                Assert.True(timerBounds.Height > messageBounds.Height,
                    $"timer body height {timerBounds.Height} must exceed message body height {messageBounds.Height}");
                // A 142 DIP transparent host reserves room for ribbon hover controls.
                Assert.True(timerBounds.Height <= 220,
                    $"timer body height {timerBounds.Height} must stay within the focus surface budget");

                // Stopping restores the message budget exactly.
                focus.Stop();
                focus.RaiseChanged();
                var restored = window.ArrangeOverlayPanel(
                    geometry, new DeviceRect(0, 0, 1000, 800), new Dpi2(1, 1));
                Assert.Equal(messageBounds.Height, restored.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void Entry_shell_stays_outside_the_portrait_and_inside_screen_bounds_across_dpi(double scale)
    {
        StaRun(() =>
        {
            var model = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(model) { Left=800, Top=100 };
            try
            {
                model.PortraitClick();
                var dpi = new Dpi2(scale,scale);
                var geometry = PortraitLayout.Calculate(new PortraitSourceGeometry(300,600,0,0,100,100,50,300),0.5,dpi);
                var bounds = window.ArrangeOverlayPanel(geometry,new DeviceRect(0,0,(int)(1000*scale),(int)(800*scale)),dpi);
                var portrait = window.PortraitScreenBounds;
                Assert.True(bounds.Right <= portrait.X * scale || bounds.Left >= portrait.Right * scale);
                Assert.True(bounds.Left >= 16*scale);
                Assert.True(bounds.Bottom <= 800*scale-16*scale);
            }
            finally { window.Close(); }
        });
    }

    private sealed class FakeFocusService : FgoPet.App.Focus.IFocusSessionService
    {
        public Core.Focus.FocusSession Current { get; private set; } = Core.Focus.FocusSession.Idle;

        public event EventHandler? SnapshotChanged;

#pragma warning disable CS0067
        public event EventHandler? PersistenceFailed;
#pragma warning restore CS0067

        public void Start(Core.Focus.FocusPreset preset, string servantId)
        {
            Current = Core.Focus.FocusSession.Start(
                "fake-session", servantId, preset, DateTimeOffset.UtcNow);
        }

        public void Pause() { }
        public void Resume() { }
        public void Stop() => Current = Core.Focus.FocusSession.Idle;
        public void Tick() { }
        public void Restore() { }

        public void RaiseChanged() => SnapshotChanged?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void Attached_panel_is_interactive_only_while_it_is_visible()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 0, Top = 0 };
            try
            {
                panel.PortraitClick();
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 50, 300),
                    0.5,
                    new Dpi2(1, 1));
                var bounds = window.ArrangeOverlayPanel(
                    geometry,
                    new DeviceRect(0, 0, 1000, 800),
                    new Dpi2(1, 1));
                var localPoint = new Point(
                    bounds.X - window.Left + 1,
                    bounds.Y - window.Top + 1);

                Assert.True(window.IsAttachedPanelHit(localPoint));

                panel.PortraitClick();
                Assert.False(window.IsAttachedPanelHit(localPoint));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Window_idle_tick_collapses_expanded_content_to_compact()
    {
        StaRun(() =>
        {
            var time = new MutableTimeProvider();
            var panel = new AttachedPanelViewModel(time);
            var window = new PortraitWindow(panel);
            try
            {
                panel.PortraitClick();
                panel.TodoClick();
                panel.PointerLeft();
                time.Now = time.Now.AddSeconds(31);

                window.HandlePanelIdleTick();

                Assert.Equal(Core.Panels.AttachedPanelState.Compact, panel.State);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Saving_with_an_open_panel_persists_the_portrait_bounds_not_the_host_bounds()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 300, Top = 100 };
            var placement = new MemoryPlacementStore();
            var controller = new PortraitController(
                new EmptyRepository(),
                new ExpressionResolver(),
                new PortraitSnapshotCache(),
                new Dpi2(1, 1));
            using var coordinator = new PortraitWindowCoordinator(
                window,
                controller,
                placement,
                new FixedScreenService());
            window.Show();
            panel.PortraitClick();
            var geometry = PortraitLayout.Calculate(
                new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 250, 300),
                0.5,
                new Dpi2(1, 1));
            window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(1, 1));

            window.Close();

            Assert.NotNull(placement.Value);
            Assert.Equal(300, placement.Value.OffsetX);
            Assert.Equal(100, placement.Value.OffsetY);
            Assert.Equal(150, placement.Value.WindowWidthDip);
            Assert.Equal(300, placement.Value.WindowHeightDip);
        });
    }

    [Fact]
    public void Portrait_local_coordinates_subtract_canvas_offset_without_dividing_wpf_dips_again()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 100, Top = 80 };
            try
            {
                panel.PortraitClick();
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360),
                    0.5,
                    new Dpi2(2, 2));
                window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(2, 2));
                var portrait = window.PortraitScreenBounds;
                var pointInWindow = new Point(
                    portrait.X - window.Left + 10,
                    portrait.Y - window.Top + 20);

                var local = window.ToPortraitLocal(pointInWindow);

                Assert.Equal(new Point(10, 20), local);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Coordinator_returns_the_portrait_fully_inside_the_work_area_after_drag()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 1900, Top = 1100 };
            var controller = new PortraitController(
                new EmptyRepository(),
                new ExpressionResolver(),
                new PortraitSnapshotCache(),
                new Dpi2(1, 1));
            using var coordinator = new PortraitWindowCoordinator(
                window,
                controller,
                new MemoryPlacementStore(),
                new FixedScreenService());
            var geometry = PortraitLayout.Calculate(
                new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360),
                0.5,
                new Dpi2(1, 1));
            window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(1, 1));
            window.MovePortraitToDevice(new DevicePoint(1900, 1100), new Dpi2(1, 1));

            coordinator.ClampPortraitToWorkArea();

            Assert.Equal(new LogicalRect(1850, 900, 150, 300), window.PortraitScreenBounds);
            window.Close();
        });
    }

    [Fact]
    public void Coordinator_uses_initial_monitor_dpi_when_clamping_left_and_right_edges()
    {
        StaRun(() =>
        {
            var window = new PortraitWindow { Left = 950, Top = 100 };
            var controller = new PortraitController(
                new EmptyRepository(),
                new ExpressionResolver(),
                new PortraitSnapshotCache(),
                new Dpi2(2, 2));
            using var coordinator = new PortraitWindowCoordinator(
                window,
                controller,
                new MemoryPlacementStore(),
                new FixedScreenService());
            var geometry = PortraitLayout.Calculate(
                new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 151, 360),
                0.5,
                new Dpi2(2, 2));
            window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(2, 2));
            coordinator.ApplyWindowDpi(new Dpi2(2, 2));

            coordinator.ClampPortraitToWorkArea();

            Assert.Equal(850, window.PortraitScreenBounds.X);
            Assert.Equal(100, window.PortraitScreenBounds.Y);

            window.MovePortraitToDevice(new DevicePoint(-200, 200), new Dpi2(2, 2));
            coordinator.ClampPortraitToWorkArea();

            Assert.Equal(0, window.PortraitScreenBounds.X);
            window.Close();
        });
    }

    [Fact]
    public void PortraitWindow_presents_a_validated_snapshot_on_the_STA_thread()
    {
        StaRun(() =>
        {
            var temp = Path.Combine(Path.GetTempPath(), "fgo-pet-win-" + Guid.NewGuid().ToString("N"));
            try
            {
                var body = CreatePng(303, 603, 255);
                var expression = CreatePng(256, 240, 200);
                var bundle = WriteBundle(temp, body, expression);
                var manifest = AppearanceManifestReader.Read(bundle.ManifestPath);
                var validated = AppearanceValidator.Validate(manifest, bundle.Root).Value!;
                var snapshot = BitmapAssetLoader.LoadValidated(validated);
                var geometry = PortraitLayout.Calculate(snapshot.SourceGeometry, 0.50, new Dpi2(2.0, 2.0));

                var window = new PortraitWindow();
                try
                {
                    var content = new PortraitView();
                    content.Load(snapshot, geometry);
                    window.Present(content, geometry);
                    Assert.Same(snapshot.Body, Assert.IsType<PortraitView>(window.PortraitContent).BodySourceForTest);
                    Assert.Equal(geometry.LogicalSize.Width, window.Width, precision: 4);
                    Assert.Equal(geometry.LogicalSize.Height, window.Height, precision: 4);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        });
    }

    [Fact]
    public void TrayService_creates_and_disposes_without_events()
    {
        StaRun(() =>
        {
            var tray = new TrayService();
            tray.Dispose();
        });
    }

    [Fact]
    public void Tray_double_click_requests_restore_without_reusing_the_show_hide_action()
    {
        StaRun(() =>
        {
            using var tray = new TrayService();
            var restores = 0;
            var toggles = 0;
            tray.RestoreRequested += (_, _) => restores++;
            tray.ShowHideRequested += (_, _) => toggles++;

            tray.HandleDoubleClick();

            Assert.Equal(1, restores);
            Assert.Equal(0, toggles);
        });
    }

    [Fact]
    public void WindowsScreenLayoutService_enumerates_a_primary_monitor_with_positive_dpi()
    {
        var service = new WindowsScreenLayoutService();

        var monitors = service.GetMonitors();

        var primary = Assert.Single(monitors.Where(monitor => monitor.IsPrimary));
        Assert.True(primary.WorkArea.Width > 0);
        Assert.True(primary.WorkArea.Height > 0);
        var dpi = service.GetDpi(primary.Id);
        Assert.True(dpi.X > 0);
        Assert.True(dpi.Y > 0);
    }

    [Fact]
    public void PortraitWindowCoordinator_centers_initial_portrait_without_loading_saved_placement()
    {
        StaRun(() =>
        {
            var panel = new AttachedPanelViewModel(TimeProvider.System);
            var window = new PortraitWindow(panel) { Left = 10, Top = 20 };
            var controller = new PortraitController(
                new EmptyRepository(),
                new ExpressionResolver(),
                new PortraitSnapshotCache(),
                new Dpi2(1, 1));
            using var coordinator = new PortraitWindowCoordinator(
                window,
                controller,
                new ThrowingLoadPlacementStore(),
                new FixedScreenService());
            try
            {
                panel.PortraitClick();
                var geometry = PortraitLayout.Calculate(
                    new PortraitSourceGeometry(300, 600, 0, 0, 100, 100, 150, 300),
                    0.5,
                    new Dpi2(1, 1));
                window.ArrangeOverlayPanel(geometry, new DeviceRect(0, 0, 2000, 1200), new Dpi2(1, 1));
                window.Show();

                coordinator.InitializePlacement();

                // FixedScreenService is in device pixels, while this STA window uses
                // the real desktop DPI. Validate placement in that same physical space.
                var portrait = coordinator.PortraitDeviceBounds;
                Assert.Equal(925, portrait.X);
                Assert.Equal(450, portrait.Y);

                window.MovePortraitToDevice(new DevicePoint(120, 180), new Dpi2(1, 1));
                coordinator.InitializePlacement();

                portrait = coordinator.PortraitDeviceBounds;
                Assert.Equal(120, portrait.X);
                Assert.Equal(180, portrait.Y);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static (string Root, string ManifestPath) WriteBundle(string root, byte[] body, byte[] expression)
    {
        Directory.CreateDirectory(Path.Combine(root, "runtime", "expressions"));
        File.WriteAllBytes(Path.Combine(root, "runtime", "full_body.png"), body);
        File.WriteAllBytes(Path.Combine(root, "runtime", "expressions", "r01c01.png"), expression);

        var semantics = new JsonObject();
        foreach (var key in Core.Portraits.ExpressionSemanticKeys.Core)
        {
            semantics[key] = "r01c01";
        }
        var manifest = new JsonObject
        {
            ["schema_version"] = 3,
            ["appearance_id"] = "casual",
            ["assets"] = new JsonArray
            {
                Asset("body", "full_body", "runtime/full_body.png", Sha256(body)),
                Asset("expression", "r01c01", "runtime/expressions/r01c01.png", Sha256(expression)),
            },
            ["composition"] = new JsonObject
            {
                ["body_id"] = "full_body",
                ["default_expression_id"] = "r01c01",
                ["overlay_offset"] = new JsonObject { ["x"] = 13, ["y"] = 0 },
                ["overlay_size"] = new JsonObject { ["width"] = 256, ["height"] = 240 },
                ["panel_anchor"] = new JsonObject { ["x"] = 151, ["y"] = 360 },
                ["default_scale"] = 0.5,
            },
            ["expression_semantics"] = semantics,
            ["fallback"] = new JsonObject(),
        };
        var manifestPath = Path.Combine(root, "manifest.json");
        File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return (root, manifestPath);
    }

    private static JsonObject Asset(string type, string id, string path, string hash) => new()
    {
        ["type"] = type,
        ["stable_id"] = id,
        ["path"] = path,
        ["sha256"] = hash,
    };

    private static string Sha256(byte[] content)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(content);
        return "sha256:" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static byte[] CreatePng(int width, int height, byte alpha)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < width * height; index++)
        {
            pixels[(index * 4) + 3] = alpha;
        }
        bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static void StaRun(Action action) => StaRunner.Run(action);

    private sealed class MemoryPlacementStore : IWindowPlacementStore
    {
        public string Location => "memory";
        public WindowPlacement? Value { get; set; }
        public WindowPlacement? Load() => Value;
        public void Save(WindowPlacement placement) => Value = placement;
        public WindowPlacement? Load(string slot) => slot == Core.Windowing.WindowPlacementSlots.Portrait ? Value : null;
        public void Save(string slot, WindowPlacement placement) { if (slot == Core.Windowing.WindowPlacementSlots.Portrait) Value = placement; }
    }

    private sealed class ThrowingLoadPlacementStore : IWindowPlacementStore
    {
        public string Location => "unused";
        public WindowPlacement? Load() => throw new InvalidOperationException("saved placement must not be read");
        public void Save(WindowPlacement placement) { }
        public WindowPlacement? Load(string slot) => throw new InvalidOperationException("saved placement must not be read");
        public void Save(string slot, WindowPlacement placement) { }
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-08-28T00:00:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FixedScreenService : IScreenLayoutService
    {
        private readonly Dpi2 _dpi;

        public FixedScreenService(Dpi2? dpi = null) => _dpi = dpi ?? new Dpi2(1, 1);

        public IReadOnlyList<MonitorInfo> GetMonitors() =>
            [new MonitorInfo("display", new DeviceRect(0, 0, 2000, 1200), true)];
        public Dpi2 GetDpi(string monitorId) => _dpi;
    }

    private sealed class EmptyRepository : IArtPackageRepository
    {
        public Task<PackCatalog> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new PackCatalog([]));
        public Task<IReadOnlyList<InstalledServant>> ListServantsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<InstalledServant>>([]);
        public Task<AppearanceLocation?> GetAppearanceAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.FromResult<AppearanceLocation?>(null);
        public Task<AppearanceLocation?> ResolveStartupSelectionAsync(PortraitSelection? requested, CancellationToken cancellationToken) => Task.FromResult<AppearanceLocation?>(null);
        public Task<bool> RemoveAsync(string packageId, string packageVersion, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task MarkLastKnownGoodAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
