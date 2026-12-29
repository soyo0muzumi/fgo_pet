using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FgoPet.App.Bootstrap;
using FgoPet.App.Lifetime;
using FgoPet.App.Tray;
using FgoPet.App.Runtime;
using FgoPet.App.Servants;
using FgoPet.Core.Packs;
using FgoPet.Character.Settings;
using FgoPet.Speech.Settings;
using FgoPet.App.Settings;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Platform.WindowText;
using FgoPet.StageRpc;
using FgoPet.UiSdk;
using Microsoft.Extensions.Logging;
using Application = System.Windows.Application;
using Screen = System.Windows.Forms.Screen;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop(AppPaths paths, AppRuntime runtime, CompanionStageBridge bridge,
    StageDeskKitRoutes routes, StagePerformanceRoutes performance, StageProactiveRoutes proactive,
    StageR4PreferenceStore preferences, StageRolePackData pack, IArtPackageRepository packages, IPackInstaller installer,
    IRoleActivationService activation, ICharacterSettingsStore characterSettings, ISpeechSettingsStore speech, ILogger<StageR4Desktop> log,
    Func<TrayService> createTray, IAppLifetime lifetime, IWindowTextReader windowReader,
    BundledHermesRuntime bundledHermes, StageTodoReminders reminders, StageInteractionVoice voice,
    Random? reactionRandom = null, Func<IStageFoleyPlayer>? createFoleyPlayer = null) : IDesktopAppUi, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly StageAdapterConnection Local = new("stage", "Mash Stage", "1", "local",
        StageAdapterTier.L1, new(true, false, false, false, null, false, false, false, false, null), null, null);
    private static readonly (string Folder, int Width, int Height) Drawer = ("desk-drawer-r4", 220, 560);
    private static readonly (string Folder, int Width, int Height) PetStage = PersonalDesktop.Enabled
        ? ("pet-stage-r4", 326, 545) : ("pet-stage-r4", 260, 300);
    private static readonly string[] PetAssets =
    [
        "pet-stage-r4/index.html", "pet-stage-r4/stage.css", "pet-stage-r4/stage.js", "pet-stage-r4/chibi-runtime.js",
        "pet-stage-r4/pet-interaction.js", "pet-stage-r4/face-track.js", "shared-r4/host.js", "settings-folio-r4/art/guide-chibi-mash.webp",
        "shared-r4/art/minis/chat-preview.png", "shared-r4/art/minis/todo-preview.png",
        "shared-r4/art/minis/focus-preview.png", "shared-r4/art/minis/journal-preview.png",
        "shared-r4/art/minis/settings-preview.png",
    ];
    private static readonly Dictionary<DeskPropKind, (string Folder, int Width, int Height)> Views = new()
    {
        [DeskPropKind.Focus] = ("focus-timer-r4", 462, 436),
        [DeskPropKind.Settings] = ("settings-folio-r4", 860, 780),
        [DeskPropKind.Journal] = ("journal-diary-v5", 1340, 830),
        [DeskPropKind.JournalArchive] = ("journal-book-r4", 1060, 730),
        [DeskPropKind.Todo] = ("todo-clipboard-r4", 680, 800),
        [DeskPropKind.Letter] = ("chat-envelope-r4", 1120, 780),
    };

    private readonly Dispatcher dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    private readonly Dictionary<DeskPropKind, TransparentPropWindow> open = [];
    private readonly Dictionary<DeskPropKind, string> propStates = [];
    private readonly HashSet<DeskPropKind> closing = [];
    private DeskPropWindowManager? manager;
    private DeskDrawerWindow? drawer;
    private TransparentPropWindow? petStage;
    private Point petHome;
    private Vector? petGrab;
    private Vector? petGrabStart;
    private Vector? petGrabTarget;
    private TimeSpan petGrabStartedAt;
    private double petGrabLockMs;
    private bool petDragging;
    private bool authoredPetGrab, authoredPetLanding;
    private CancellationTokenSource? fetch;
    private DeskPropKind? fetchingProp;
    private readonly HashSet<DeskPropKind> stowQueue = [];
    private string? fetchAction;
    private string facing = "right";
    private string? shelvedReport;
    private bool reportVisible;
    private readonly StageR4TipCoordinator tips = new();
    private Rect[] drawerDropRegions = [];
    private TransparentPropWindow? dragGhost;
    private DeskPropKind? draggingProp;
    private DispatcherTimer? timer;
    private double drawerTopDip = 40;
    private (string Action, string Emotion, string Mouth, int Priority, string Facing, string? Held, bool AllowFidgets) lastFrame;
    private string? lastBubble;
    private string? lastBubbleTicket;
    private string? lastInvitationReceipt;
    private (string Role, StageAdapterConnection? Adapter)? lastContext;
    private readonly Dictionary<DeskPropKind, (string Role, string? Backend)> journalScopes = [];
    private string? topicId;
    private string? topicTitle;
    private bool showConnectionPage;
    private string? pendingJournalChapter;
    private string? pendingTodoId;
    private readonly PersonalCompanionship companionship = new();
    internal StageRestCycle Rest { get; } = new();
    private RestGoal lastRest;
    private TimeSpan nextMonitorCheck;
    private TimeSpan actionUntil;
    private string? tapSide;
    private TimeSpan AuthoredActionDuration(string clip, string segment, int fallback) =>
        TimeSpan.FromMilliseconds(pack.AuthoredActionDurationMs(runtime.ActiveRole, clip, segment) ?? fallback);
    private TimeSpan nextGate;
    private TimeSpan nextJournalFlag;
    private bool journalUnread;
    private bool rendererPaused;
    private TimeSpan nextReminder;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly CancellationTokenSource shutdown = new();
    private bool disposed;
    private readonly Dictionary<DeskPropKind, int> modalDialogDepth = [];
    private readonly Queue<(string Id, string Title)> pendingReminders = new();
    private (string Id, string Title)? activeReminder;

    private TrayService? tray;
    private string? offeredPack;
    internal DeskDrawerWindow? DrawerWindow => drawer;
    internal TransparentPropWindow? PetStageWindow => petStage;
    internal TransparentPropWindow? PropWindow(DeskPropKind kind) => open.GetValueOrDefault(kind);

    public void InitializeTray()
    {
        if (tray is not null) return;
        tray = createTray();
        tray.ChatRequested += OpenLetterFromTray;
        tray.RestoreRequested += RestoreFromTray;
        tray.ShowHideRequested += ToggleFromTray;
        tray.SettingsRequested += OpenSettingsFromTray;
        tray.OpenPackFolderRequested += OpenPackagesFromTray;
        tray.ExitRequested += ExitFromTray;
        tray.AddStagePrivacyActions(() => HideUntil(DateTimeOffset.Now.AddHours(1)), HideForToday, RegisterStageHotkey());
    }

    public void ShowLibrary(string? offeredPackPath = null)
    {
        Show();
        if (offeredPackPath is null) return;
        offeredPack = offeredPackPath;
        Open(DeskPropKind.Settings);
    }

    public void ShowPortrait() => Show();

    public void ShowFirstStartChat() { }

    private void OpenLetterFromTray(object? sender, EventArgs e) { Show(); Open(DeskPropKind.Letter); }
    private void OpenSettingsFromTray(object? sender, EventArgs e) { Show(); Open(DeskPropKind.Settings); }
    private void RestoreFromTray(object? sender, EventArgs e) => Show();
    private void ToggleFromTray(object? sender, EventArgs e)
    {
        if (drawer?.IsVisible == true)
        {
            SuspendStage();
        }
        else Show();
    }
    private void ExitFromTray(object? sender, EventArgs e) => lifetime.RequestNormalExit();
    private void OpenPackagesFromTray(object? sender, EventArgs e)
    {
        try
        {
            Directory.CreateDirectory(paths.PackagesRoot);
            Process.Start(new ProcessStartInfo(paths.PackagesRoot) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            log.LogWarning("Stage R4 package directory unavailable ({Code}).", "STAGE_PACK_FOLDER_UNAVAILABLE");
        }
    }

    private void HideStage()
    {
        Rest.Reset();
        SilenceReactions();
        ResetHandoff("hidden");
        if (PersonalDesktop.Enabled)
        {
            companionship.Reset();
            proactive.SetPrivacyHidden(true);
            performance.SetPrivacyHidden(true);
        }
        StopPropSound();
        stowQueue.Clear();
        CancelFetch();
        EndDrawerDrag();
        ReleasePet();
        foreach (var prop in open.Keys.ToArray()) CloseProp(prop, immediate: true);
        if (tips.Reset() is { } activeTip)
            TipSurfaceHost(activeTip.SurfaceKey)?.PostEvent(new { type = "tips.hide", id = activeTip.TipId });
        drawer?.Hide();
        petStage?.Hide();
    }

    private void Show()
    {
        if (drawer is not null)
        {
            if (!drawer.IsVisible) { drawer.Show(); petStage?.Show(); RevealStageProps(); Dock(); }
            return;
        }
        PreparePropSounds();
        voice.LibraryChanged += VoiceLibraryChanged;
        routes.LocalFocusStarted += BindLocalFocus;
        routes.LocalTodoCompleted += CelebrateLocalTodo;
        proactive.LocalFocusSignal += FocusTransition;
        proactive.TransferBusy = () => handoffActive || fetchAction is not null || elapsed.Elapsed < attachmentCatchUntil;
        proactive.TracePresentation = (ticket, phase) =>
            log.LogInformation("Stage invitation {TimeUtc} {Receipt} {Phase}", DateTimeOffset.UtcNow, ticket[..12], phase);
        voice.Select(runtime.ActiveRole, preferences.Current.InteractionVoiceEnabled);
        drawerTopDip = preferences.Current.DrawerTopDip;
        manager = new(dispatcher);
        drawer = (DeskDrawerWindow)Create(null, Drawer);
        drawer.Closing += (_, eventArgs) =>
        {
            if (disposed) return;
            eventArgs.Cancel = true;
            _ = dispatcher.InvokeAsync(HideStage);
        };
        drawer.DpiChanged += (_, _) => Dock();
        drawer.SourceInitialized += (_, _) => dispatcher.InvokeAsync(Dock);
        Dock();
        drawer.Show();
        petStage = Create(null, PetStage);
        petStage.ShowActivated = false;
        petStage.Closing += (_, eventArgs) =>
        {
            if (disposed) return;
            eventArgs.Cancel = true;
            _ = dispatcher.InvokeAsync(HideStage);
        };
        var home = DrawerApproach();
        System.Drawing.Rectangle? restoredArea = null;
        if (PersonalDesktop.Enabled &&
            PersonalDesktop.RestorePoint(paths.StorageRoot, Screen.AllScreens.Select(s => s.WorkingArea)) is { } saved)
        {
            home = new Point(saved.X, saved.Y);
            restoredArea = Screen.FromPoint(saved).WorkingArea;
        }
        var dpi = VisualTreeHelper.GetDpi(drawer);
        petStage.Left = home.X / dpi.DpiScaleX - PetStage.Width / 2d;
        petStage.Top = home.Y / dpi.DpiScaleY - PetStage.Height / 2d;
        petStage.Show();
        MoveCenter(petStage, home, restoredArea);
        if (PersonalDesktop.Enabled) petStage.DpiChanged += (_, _) => nextMonitorCheck = TimeSpan.Zero;
        petHome = Center(petStage);
        lifetime.AttachPetWindow(petStage);
        bridge.TurnEvent += OnTurn;
        if (PersonalDesktop.Enabled) performance.Express = ExpressAsync;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, Tick, dispatcher);
        timer.Start();
        if (runtime.ActiveRole is null) _ = RestoreStageRole(shutdown.Token);
    }

    private TransparentPropWindow Create(DeskPropKind? kind, (string Folder, int Width, int Height) view)
    {
        var isPet = view == PetStage;
        var origin = isPet ? "pet-stage-r4.fgopet.invalid" : "stage-r4.fgopet.invalid";
        var policy = new WebSurfacePolicy($"https://{origin}/{view.Folder}/index.html", Commands(kind, isPet), exactDocumentOnly: true);
        var assets = Path.Combine(AppContext.BaseDirectory, "Stage", "Web");
        var profile = Path.Combine(paths.StorageRoot, "webview2", "stage-r4");
        TransparentPropWindow window = null!;
        var journal = kind is DeskPropKind.Journal or DeskPropKind.JournalArchive;
        var scope = journal ? bridge.DiaryScope() : default;
        ValueTask<WebSurfaceCommandResult> Handler(WebSurfaceMessage message, CancellationToken token)
        {
            if (journal && (window.IsClosed || scope != bridge.DiaryScope()))
                return ValueTask.FromResult(Fail());
            if (message.Type == "journal.seen" && journal)
            {
                var chapter = kind == DeskPropKind.Journal ? "diary" : "topics";
                var ok = window.IsVisible && propStates.GetValueOrDefault(kind!.Value) == "open" &&
                    Field(message.Payload, "id") is { } id &&
                    message.Payload.TryGetProperty("version", out var stamp) && stamp.ValueKind == JsonValueKind.String &&
                    stamp.TryGetDateTimeOffset(out var version) && bridge.MarkJournalEntryRead(scope, chapter, id, version);
                return ValueTask.FromResult(ok ? Ok() : Fail());
            }
            if (kind == DeskPropKind.Journal && message.Type.StartsWith("journal.", StringComparison.Ordinal))
                return DiaryCommandAsync(window, scope, message, token);
            return ExecuteAsync(kind, window, policy, message, token);
        }
        var host = kind == DeskPropKind.Settings
            ? SettingsWebRootFactory.CreateStageFolio(policy, assets, profile, Handler, manager!.WebEnvironments)
            : WebView2SurfaceHost.CreateDraggableComposition(policy, assets, profile, Handler,
                environmentPool: manager!.WebEnvironments, diagnostics: isPet ? code => LogStage("webview", code) : null,
                localJsonResource: isPet ? ("character.bundle", ReadCharacterBundle, [..PetAssets, ..HandoffAssets]) : null,
                openExternalLink: kind == DeskPropKind.Letter ? uri => { _ = OpenExternal(policy, uri.AbsoluteUri); } : null);
        window = kind is null && !isPet ? new DeskDrawerWindow(host) : new TransparentPropWindow(host);
        if (isPet) EnablePetAttachmentDrop(window);
        window.Title = kind switch
        {
            DeskPropKind.Focus => "专注怀表",
            DeskPropKind.Settings => "活页档案夹",
            DeskPropKind.Journal => "玛修的日记",
            DeskPropKind.JournalArchive => "巡查话题与历史备忘",
            DeskPropKind.Todo => "待办夹本",
            DeskPropKind.Letter => "私人信笺",
            _ => isPet ? "玛修" : "文具匣",
        };
        window.Width = view.Width;
        window.Height = view.Height;
        window.Topmost = kind is null ? preferences.Current.PetTop : preferences.Current.PropTop;
        window.Deactivated += (_, _) =>
        {
            if (kind is not null && preferences.Current.Fold)
                dispatcher.InvokeAsync(() =>
                {
                    if (!window.IsActive && window.OwnedWindows.Count == 0 &&
                        modalDialogDepth.GetValueOrDefault(kind.Value) == 0 &&
                        (kind != DeskPropKind.Letter || !choosingLetterImage) &&
                        propStates.GetValueOrDefault(kind.Value) == "open")
                        Host(kind.Value)?.PostEvent(new { type = "prop.fold", reason = "blur" });
                });
        };
        host.Ready += (_, _) =>
        {
            log.LogInformation("Stage R4 surface ready ({View}).", view.Folder);
            if (isPet)
            {
                lastFrame = default;
                hasThinkingClip = null;
                PublishBubble();
                PublishReport();
                PublishPetPreferences();
                PublishPetPreview();
                PublishReminder();
                PetHost?.PostEvent(new { type = "character.suspend", suspended = rendererPaused });
            }
            else if (kind is null) Dock();
            else PublishOpen(kind.Value);
        };
        if (journal) journalScopes[kind!.Value] = scope;
        window.Closed += (_, _) =>
        {
            if (kind is { } prop)
            {
                if (prop == DeskPropKind.Letter) ClearLetterAttachments();
                tips.Release(PropName(prop));
                journalScopes.Remove(prop);
                open.Remove(prop);
                propStates.Remove(prop);
            }
            if (!disposed) Dock();
        };
        return window;
    }

    private void Open(DeskPropKind kind, double? dropScreenX = null, double? dropScreenY = null,
        string initialState = "open")
    {
        var report = kind == DeskPropKind.Letter && initialState == "open" && HasPendingReport &&
            pack.HasLetterMotions(runtime.ActiveRole) ? pending : null;
        stowQueue.Remove(kind);
        if (fetchingProp == kind) CancelFetch();
        if (journalScopes.TryGetValue(kind, out var scope) && scope != bridge.DiaryScope())
            open.GetValueOrDefault(kind)?.Close();
        var window = manager!.GetOrCreate(kind, () => Create(kind, Views[kind]));
        open[kind] = window;
        propStates[kind] = initialState;
        var wasOpen = window.IsVisible && !closing.Remove(kind);
        window.Opacity = 1.0;
        if (!wasOpen && Screen.PrimaryScreen is { } screen)
        {
            var drop = dropScreenX is { } sx && dropScreenY is { } sy ? new Point(sx, sy) : (Point?)null;
            if (drop is { } target)
                screen = Screen.FromPoint(new((int)target.X, (int)target.Y));
            var (dpiX, dpiY) = drop is { } targetPoint ? MonitorDpiScale(targetPoint) : DrawerDpiScale();
            var area = screen.WorkingArea;
            var areaLeft = area.Left / dpiX;
            var areaTop = area.Top / dpiY;
            var width = area.Width / dpiX;
            var height = area.Height / dpiY;
            window.Width = Math.Min(Views[kind].Width, Math.Max(260, width - Math.Min(160, width / 4)));
            window.Height = Math.Min(Views[kind].Height, Math.Max(220, height - 16));
            var maxLeft = Math.Max(areaLeft, areaLeft + width - window.Width);
            var maxTop = Math.Max(areaTop, areaTop + height - window.Height);
            if (drop is { } position)
            {
                window.Left = Math.Clamp(position.X / dpiX - window.Width / 2, areaLeft, maxLeft);
                window.Top = Math.Clamp(position.Y / dpiY - window.Height / 2, areaTop, maxTop);
            }
            else
            {
                var side = preferences.Current.DockSide;
                var reserve = Math.Min(Drawer.Width, width * 0.35);
                var usableLeft = side == "left" ? areaLeft + reserve : areaLeft;
                var usableRight = side == "right" ? areaLeft + width - reserve : areaLeft + width;
                var usableWidth = Math.Max(window.Width, usableRight - usableLeft);
                var minLeft = Math.Min(usableLeft, maxLeft);
                var cascade = (open.Count(kv => kv.Key != kind && kv.Value.IsVisible && !closing.Contains(kv.Key)) % 5) * 28;
                var idealLeft = usableLeft + (usableWidth - window.Width) / 2 + cascade;
                var idealTop = areaTop + (height - window.Height) / 2 + (cascade % 80);
                window.Left = Math.Clamp(idealLeft, minLeft, maxLeft);
                window.Top = Math.Clamp(idealTop, areaTop, maxTop);
            }
            window.Show();
            if (drop is { } center) MoveCenter(window, center, screen.WorkingArea);
        }
        window.Activate();
        if (report is not null && ReferenceEquals(report, pending) && window.IsVisible)
        {
            // Opening a question retires only its desktop signal. It does
            // not answer the request, grant an approval or clear the draft.
            letterOffer.Opened(report);
            shelvedReport = report.RequestId;
        }
        Host(kind)?.PostEvent(new { type = "prop.visibility", visible = true });
        PublishOpen(kind);
        PublishOccupancy();
        Dock();
    }

    private void CloseProp(DeskPropKind kind, bool immediate = false)
    {
        if (!open.TryGetValue(kind, out var window) || window.IsClosed) return;
        propStates.Remove(kind);
        ReleaseTipsForSurface(PropName(kind), notifyWindow: true);
        if (!window.IsVisible)
        {
            closing.Remove(kind);
            PublishOccupancy();
            Dock();
            return;
        }
        if (immediate || disposed || drawer is null)
        {
            closing.Remove(kind);
            Host(kind)?.PostEvent(new { type = "prop.visibility", visible = false });
            window.Hide();
            window.Opacity = 1.0;
            PublishOccupancy();
            Dock();
            return;
        }
        if (!closing.Add(kind)) return;
        PublishOccupancy();
        var startLeft = window.Left;
        var startTop = window.Top;
        var w = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var h = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        var stripCenterX = drawer.Left + (preferences.Current.DockSide == "right" ? drawer.Width - 54 : 54);
        var targetLeft = stripCenterX - w * 0.35;
        var targetTop = drawer.Top + drawer.Height / 2 - h * 0.35;
        var sw = Stopwatch.StartNew();
        const double durationMs = 180.0;
        DispatcherTimer? anim = null;
        anim = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) =>
        {
            if (disposed || window.IsClosed || !closing.Contains(kind))
            {
                anim?.Stop();
                closing.Remove(kind);
                return;
            }
            var raw = Math.Clamp(sw.Elapsed.TotalMilliseconds / durationMs, 0.0, 1.0);
            var t = raw * raw * (3.0 - 2.0 * raw);
            window.Left = startLeft + (targetLeft - startLeft) * t;
            window.Top = startTop + (targetTop - startTop) * t;
            window.Opacity = 1.0 - t;
            if (raw >= 1.0)
            {
                anim?.Stop();
                closing.Remove(kind);
                Host(kind)?.PostEvent(new { type = "prop.visibility", visible = false });
                window.Hide();
                window.Opacity = 1.0;
                PublishOccupancy();
                Dock();
            }
        }, dispatcher);
        anim.Start();
    }

    private void MoveDrawerVertical(double dyDip)
    {
        if (disposed || drawer is null || Screen.PrimaryScreen is not { } screen) return;
        var dpi = VisualTreeHelper.GetDpi(drawer);
        var maxTop = Math.Max(0, screen.WorkingArea.Height / dpi.DpiScaleY - drawer.Height);
        drawerTopDip = Math.Clamp(drawerTopDip + dyDip, 0, maxTop);
        Dock();
    }

    private bool MovePropWindow(DeskPropKind kind, TransparentPropWindow window, double dxDip, double dyDip)
    {
        if (disposed || !window.IsVisible || !TransientSurfacePlacement.TryReadNativeBounds(window, out var bounds)) return false;
        var dpi = VisualTreeHelper.GetDpi(window);
        var x = bounds.X + (int)Math.Round(dxDip * dpi.DpiScaleX);
        var y = bounds.Y + (int)Math.Round(dyDip * dpi.DpiScaleY);
        MoveNative(window, x, y);
        var over = IsOverDrawer();
        DrawerHost?.PostEvent(new { type = "drawer.dropTarget", active = over, kind = kind.ToString().ToLowerInvariant() });
        return over;
    }

    private void DropPropWindow(DeskPropKind kind, bool cancelled)
    {
        DrawerHost?.PostEvent(new { type = "drawer.dropTarget", active = false, kind = kind.ToString().ToLowerInvariant() });
        if (cancelled || !IsOverDrawer()) { Dock(); return; }
        stowQueue.Remove(kind);
        if (fetchingProp == kind) CancelFetch();
        else CloseProp(kind, immediate: preferences.Current.ReduceMotion);
    }

    private IDisposable EnterModalDialog(DeskPropKind kind)
    {
        modalDialogDepth[kind] = modalDialogDepth.GetValueOrDefault(kind) + 1;
        return new ModalDialogScope(this, kind);
    }

    private sealed class ModalDialogScope(StageR4Desktop owner, DeskPropKind kind) : IDisposable
    {
        private bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            var count = owner.modalDialogDepth.GetValueOrDefault(kind) - 1;
            if (count <= 0) owner.modalDialogDepth.Remove(kind);
            else owner.modalDialogDepth[kind] = count;
        }
    }

    private (double X, double Y) DrawerDpiScale()
    {
        var dpi = VisualTreeHelper.GetDpi(drawer!);
        return (dpi.DpiScaleX, dpi.DpiScaleY);
    }

    private (double X, double Y) MonitorDpiScale(Point screenPoint)
    {
        try
        {
            var monitor = MonitorFromPoint(new((int)Math.Round(screenPoint.X), (int)Math.Round(screenPoint.Y)), 2);
            if (monitor != 0 && GetDpiForMonitor(monitor, 0, out var dpiX, out var dpiY) == 0 && dpiX > 0 && dpiY > 0)
                return (dpiX / 96d, dpiY / 96d);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return DrawerDpiScale();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromPoint(System.Drawing.Point point, uint flags);

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private bool IsOverDrawer()
    {
        if (drawer is null || !drawer.IsVisible || !GetCursorPos(out var cursor)) return false;
        var point = drawer.PointFromScreen(new Point(cursor.X, cursor.Y));
        if (point.X >= 0 && point.Y >= 0 && point.X < drawer.ActualWidth && point.Y < drawer.ActualHeight &&
            drawerDropRegions.Any(region => region.Contains(point)))
            return true;
        if (Screen.PrimaryScreen is not { } screen) return false;
        var dpi = VisualTreeHelper.GetDpi(drawer);
        var area = screen.WorkingArea;
        var edgeBandPx = 110 * dpi.DpiScaleX;
        var inEdgeX = preferences.Current.DockSide == "right"
            ? cursor.X >= area.Right - edgeBandPx && cursor.X <= area.Right
            : cursor.X >= area.Left && cursor.X <= area.Left + edgeBandPx;
        if (!inEdgeX || !TransientSurfacePlacement.TryReadNativeBounds(drawer, out var bounds)) return false;
        return cursor.Y >= bounds.Top - 24 && cursor.Y <= bounds.Bottom + 24;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private static string PropName(DeskPropKind kind) => kind.ToString().ToLowerInvariant();

    private bool StartDrawerDrag(DeskPropKind kind)
    {
        if (!GetCursorPos(out var cursor)) return false;
        var name = kind == DeskPropKind.Letter ? "chat" : PropName(kind);
        var path = Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "art", "minis", $"{name}-preview.png");
        var bitmap = new System.Windows.Media.Imaging.BitmapImage(new Uri(path));
        var image = new System.Windows.Controls.Image
        {
            Source = bitmap,
            Margin = new Thickness(8),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(-4),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 9, ShadowDepth = 3, Opacity = 0.32,
            },
        };
        const double size = 124;
        var dpi = VisualTreeHelper.GetDpi(drawer!);
        dragGhost = new TransparentPropWindow(image)
        {
            ShowActivated = false,
            Focusable = false,
            Topmost = true,
            Width = size,
            Height = size,
            Left = cursor.X / dpi.DpiScaleX - size / 2,
            Top = cursor.Y / dpi.DpiScaleY - size / 2,
        };
        try { dragGhost.Show(); }
        catch (InvalidOperationException) { EndDrawerDrag(); return false; }
        draggingProp = kind;
        MoveDrawerDrag();
        PublishOccupancy();
        return true;
    }

    private void MoveDrawerDrag()
    {
        if (dragGhost is not null && GetCursorPos(out var cursor))
            MoveCenter(dragGhost, new(cursor.X, cursor.Y));
    }

    private void EndDrawerDrag()
    {
        var ghost = dragGhost;
        if (ghost is null && draggingProp is null) return;
        dragGhost = null;
        draggingProp = null;
        if (ghost is { IsClosed: false }) ghost.Close();
        PublishOccupancy();
    }

    private string[] OpenPropNames() =>
        open.Where(kv => kv.Value.IsVisible && !closing.Contains(kv.Key))
            .Select(kv => kv.Key).Concat(new[] { draggingProp, fetchingProp }.OfType<DeskPropKind>())
            .Where(k => k != DeskPropKind.JournalArchive).Distinct().Select(PropName).ToArray();

    private static Point Center(Window window) =>
        TransientSurfacePlacement.TryReadNativeBounds(window, out var bounds)
            ? new(bounds.X + bounds.Width / 2d, bounds.Y + bounds.Height / 2d)
            : new(window.Left + window.Width / 2, window.Top + window.Height / 2);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    private static void MoveNative(Window window, int x, int y) =>
        SetWindowPos(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0, x, y, 0, 0, 0x0015);

    private static void MoveCenter(Window window, Point center, System.Drawing.Rectangle? work = null)
    {
        if (!TransientSurfacePlacement.TryReadNativeBounds(window, out var bounds)) return;
        var x = (int)Math.Round(center.X - bounds.Width / 2d);
        var y = (int)Math.Round(center.Y - bounds.Height / 2d);
        if (work is { } area)
        {
            var point = PersonalCompanionship.Clamp(x, y, bounds.Width, bounds.Height, area);
            x = point.X;
            y = point.Y;
        }
        MoveNative(window, x, y);
    }

    private Point DrawerApproach()
    {
        var dock = drawer!;
        var center = Center(dock);
        var direction = preferences.Current.DockSide == "right" ? -1 : 1;
        var dpi = VisualTreeHelper.GetDpi(dock);
        if (PersonalDesktop.Enabled)
            return center + new Vector(direction * (dock.Width / 2 + 110) * dpi.DpiScaleX, 122.5 * dpi.DpiScaleY);
        return center + new Vector(direction * (dock.Width / 2 + PetStage.Width / 2 - 20) * dpi.DpiScaleX, 0);
    }

    private void StowProp(DeskPropKind kind)
    {
        if (disposed || fetchingProp == kind || !open.TryGetValue(kind, out var window) || !window.IsVisible) return;
        if (kind is DeskPropKind.Journal or DeskPropKind.JournalArchive || petStage?.IsVisible != true)
        {
            CloseProp(kind, immediate: true);
            return;
        }
        if (!CanFetch)
        {
            stowQueue.Add(kind);
            return;
        }
        if (preferences.Current.ReduceMotion || proactive.RecentlyUsedDesktop)
        {
            CloseProp(kind, immediate: preferences.Current.ReduceMotion);
            return;
        }
        _ = FetchAndStowProp(kind, Center(window));
    }

    private bool HasPendingReport => pending is { } request && request.RequestId != shelvedReport &&
        (!PersonalDesktop.Enabled || (ActivePersonalTurn && request.RunId == run && request.Expires > DateTimeOffset.UtcNow)) &&
        open.GetValueOrDefault(DeskPropKind.Letter)?.IsVisible != true;

    private bool HasReport => proactive.Bubble is not null || HasPendingReport;

    private void PublishReport()
    {
        reportVisible = HasPendingReport;
        PetHost?.PostEvent(new { type = "character.report", visible = reportVisible });
    }

    private bool CanFetch => petStage?.IsVisible == true && fetch is null && petGrab is null && !HasReport && !handoffActive;

    // Use native desktop coordinates throughout the route, including monitors with a negative origin.
    private async Task FetchAndStowProp(DeskPropKind kind, Point propCenter)
    {
        using var operation = new CancellationTokenSource();
        fetch = operation;
        fetchingProp = kind;
        SyncTimerCadence();
        var token = operation.Token;
        LogStage("stow.dispatch", "STAGE_STOW_STARTED");
        try
        {
            var stage = petStage!;
            var direction = propCenter.X >= Center(stage).X ? 1 : -1;
            var dpi = VisualTreeHelper.GetDpi(stage);
            var approach = propCenter - new Vector(direction * 68 * dpi.DpiScaleX, 24 * dpi.DpiScaleY);
            var area = Screen.FromPoint(new((int)propCenter.X, (int)propCenter.Y)).WorkingArea;
            await Travel(stage, approach, "run", token, area);
            facing = direction == 1 ? "right" : "left";
            fetchAction = "catch";
            CloseProp(kind, immediate: true);
            await Task.Delay(320, token);
            token.ThrowIfCancellationRequested();
            await Travel(stage, DrawerApproach(), "run", token);
            fetchAction = "walk-drawer";
            await Task.Delay(360, token);
            token.ThrowIfCancellationRequested();
            fetchingProp = null;
            PublishOccupancy();
            await Travel(stage, petHome, "run", token);
            LogStage("stow.result", "STAGE_STOW_COMPLETED");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            LogStage("stow.result", "STAGE_STOW_CANCELLED");
        }
        catch (InvalidOperationException)
        {
            LogStage("stow.result", "STAGE_STOW_WINDOW_UNAVAILABLE");
        }
        finally
        {
            if (ReferenceEquals(fetch, operation)) FinishFetch();
        }
    }

    private async Task Travel(Window stage, Point destination, string action, CancellationToken token,
        System.Drawing.Rectangle? area = null)
    {
        token.ThrowIfCancellationRequested();
        var start = Center(stage);
        var dx = destination.X - start.X;
        if (Math.Abs(dx) > 1) facing = dx < 0 ? "left" : "right";
        var dpi = VisualTreeHelper.GetDpi(stage);
        var speed = pack.RunSpeedDip * preferences.Current.Scale / 100d * dpi.DpiScaleX;
        fetchAction = action;
        var groundEnd = new Point(destination.X, start.Y);
        await MoveOverTime(start, groundEnd, Math.Min(6, Math.Abs(dx) / speed), lift: false);
        if (Math.Abs(destination.Y - start.Y) > 1)
        {
            fetchAction = "dragged";
            await MoveOverTime(groundEnd, destination, .36, lift: true);
        }
        token.ThrowIfCancellationRequested();
        MoveCenter(stage, destination, area);

        async Task MoveOverTime(Point from, Point to, double duration, bool lift)
        {
            if (duration <= 0 || preferences.Current.ReduceMotion) return;
            var clock = Stopwatch.StartNew();
            double progress;
            do
            {
                await Task.Delay(16, token);
                token.ThrowIfCancellationRequested();
                progress = Math.Min(1, clock.Elapsed.TotalSeconds / duration);
                var position = from + (to - from) * progress;
                if (lift) position.Y -= 64 * dpi.DpiScaleY * progress * (1 - progress);
                MoveCenter(stage, position);
            } while (progress < 1);
        }
    }

    private void CancelFetch()
    {
        if (fetch is null) return;
        fetch.Cancel();
        FinishFetch();
    }

    private void FinishFetch()
    {
        var kind = fetchingProp;
        fetch = null;
        fetchingProp = null;
        fetchAction = null;
        if (kind is { } prop) CloseProp(prop, immediate: true);
        if (petStage is { IsClosed: false } stage) MoveCenter(stage, petHome);
        PublishOccupancy();
    }

    private void GrabPet(double? targetOffsetDipX = null, double? targetOffsetDipY = null, double? anchorLockMs = null)
    {
        StopDialogue();
        authoredPetGrab = authoredPetLanding = false;
        CancelFetch();
        if (PersonalDesktop.Enabled && petStage is { } stage &&
            targetOffsetDipX is >= 0 and <= 1 && targetOffsetDipY is >= 0 and <= 1 &&
            TransientSurfacePlacement.TryReadNativeBounds(stage, out var box))
        {
            petGrab = new Vector((0.5 - targetOffsetDipX.Value) * box.Width, (0.5 - targetOffsetDipY.Value) * box.Height);
        }
        else if (petStage is not null && GetCursorPos(out var cursor))
        {
            petGrab = Center(petStage) - new Point(cursor.X, cursor.Y);
            if (targetOffsetDipX is { } ox && targetOffsetDipY is { } oy && !preferences.Current.ReduceMotion)
            {
                var dpi = VisualTreeHelper.GetDpi(petStage);
                petGrabStart = petGrab;
                petGrabTarget = new Vector(
                    Math.Clamp(ox, -140d, 140d) * dpi.DpiScaleX,
                    Math.Clamp(oy, -140d, 140d) * dpi.DpiScaleY);
                petGrabLockMs = Math.Clamp(anchorLockMs ?? 140d, 0d, 400d);
                petGrabStartedAt = TimeSpan.Zero;
            }
            else
            {
                petGrabStart = petGrabTarget = null;
            }
        }
        else
        {
            petGrabStart = petGrabTarget = null;
        }
        SyncTimerCadence();
    }

    private void GrabAuthoredPet(string? zone)
    {
        GrabPet();
        authoredPetGrab = petGrab is not null;
        grabbedZone = zone;
    }

    private void MovePet(JsonElement data = default)
    {
        if (petStage is null || petGrab is not { } offset || !GetCursorPos(out var cursor)) return;
        if (authoredPetGrab && DoubleField(data, "x") is { } ax && DoubleField(data, "y") is { } ay &&
            double.IsFinite(ax) && double.IsFinite(ay) && ax is >= 0 and <= 1 && ay is >= 0 and <= 1 &&
            TransientSurfacePlacement.TryReadNativeBounds(petStage, out var authoredBounds))
        {
            // Fractions refer to the real WebView viewport, not to a guessed DIP or DPI.
            petGrab = offset = new Vector((0.5 - ax) * authoredBounds.Width, (0.5 - ay) * authoredBounds.Height);
            petGrabStart = petGrabTarget = null;
        }
        if (petGrabStart is { } start && petGrabTarget is { } target)
        {
            if (!petDragging) petGrabStartedAt = elapsed.Elapsed;
            var t = petGrabLockMs <= 0d
                ? 1d
                : Math.Clamp((elapsed.Elapsed - petGrabStartedAt).TotalMilliseconds / petGrabLockMs, 0d, 1d);
            if (t >= 1d)
            {
                petGrab = target;
                offset = target;
                petGrabStart = petGrabTarget = null;
            }
            else
            {
                var eased = 1d - Math.Pow(1d - t, 3d);
                var next = start + (target - start) * eased;
                petGrab = next;
                offset = next;
            }
        }
        var center = new Point(cursor.X, cursor.Y) + offset;
        var dx = center.X - Center(petStage).X;
        if (Math.Abs(dx) > 1) facing = dx < 0 ? "left" : "right";
        if (!petDragging)
        {
            reaction.Reset();
            draggedWhileSpeaking = voice.Reading;
            performance.Physical("dragged");
            if (authoredPetGrab && FullInteractions && !draggedWhileSpeaking &&
                (reactionRandom ?? Random.Shared).NextDouble() < .6)
                ArmReaction(grabbedZone switch
                {
                    "hand" or "leg" => "lift_limb",
                    "collar" or "torso" when (reactionRandom ?? Random.Shared).NextDouble() >= .5 => "lift_limb",
                    _ => "lift_head"
                });
        }
        petDragging = true;
        actionUntil = TimeSpan.Zero;
        MoveCenter(petStage, center);
        SyncTimerCadence();
    }

    private void ReleasePet(JsonElement data = default)
    {
        bool Flag(string key) => data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty(key, out var flag) && flag.ValueKind == JsonValueKind.True;
        if (authoredPetLanding && Flag("finished"))
        {
            FinishAuthoredLanding();
            performance.Physical(null);
            actionUntil = TimeSpan.Zero;
            SyncTimerCadence();
            return;
        }
        if (authoredPetLanding && data.ValueKind == JsonValueKind.Undefined)
        {
            authoredPetLanding = false;
            performance.Physical(null);
            actionUntil = TimeSpan.Zero;
        }
        var authored = authoredPetGrab;
        authoredPetGrab = false;
        petGrab = null;
        petGrabStart = petGrabTarget = null;
        if (!petDragging || petStage is null) return;
        petDragging = false;
        if (authored)
        {
            if (Flag("cancelled") || !Flag("authored"))
            {
                authoredPetLanding = false;
                performance.Physical(null);
                actionUntil = TimeSpan.Zero;
                FinishAuthoredLanding();
                SyncTimerCadence();
                return;
            }
            if (DoubleField(data, "settleX") is { } sx && DoubleField(data, "settleY") is { } sy &&
                double.IsFinite(sx) && double.IsFinite(sy) && Math.Abs(sx) <= .85 && Math.Abs(sy) <= .85 &&
                TransientSurfacePlacement.TryReadNativeBounds(petStage, out var grabBounds))
                MoveCenter(petStage, Center(petStage) + new Vector(sx * grabBounds.Width, sy * grabBounds.Height));
            authoredPetLanding = true;
            performance.Physical("land");
            if (!Flag("partial") && !draggedWhileSpeaking)
            {
                if (FullInteractions && (Flag("dizzy") || grabbedZone == "leg"))
                    ArmReaction("land_dizzy");
                else if (Flag("completeLanding") && !Flag("dizzy"))
                    ArmReaction(FullInteractions && grabbedZone is "hand" or "collar" or "torso"
                        ? "land_quick" : "land");
            }
            // Completion arrives after the last actual rendered frame. Bound the fail-safe.
            var ms = DoubleField(data, "durationMs") ?? 1500;
            actionUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(Math.Clamp(double.IsFinite(ms) ? ms : 1500, 100, 12000) + 1600);
            SyncTimerCadence();
            return;
        }
        bool Flagged(string key) => PersonalDesktop.Enabled && data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty(key, out var flag) && flag.ValueKind == JsonValueKind.True;
        var grounded = Flagged("grounded");
        var partial = Flagged("partial");
        if (PersonalDesktop.Enabled && !grounded && !partial && DoubleField(data, "settleX") is { } x &&
            DoubleField(data, "settleY") is { } y && Math.Abs(x) <= 0.70 && Math.Abs(y) <= 0.70 &&
            TransientSurfacePlacement.TryReadNativeBounds(petStage, out var box))
            MoveCenter(petStage, Center(petStage) + new Vector(x * box.Width, y * box.Height));
        if (PersonalDesktop.Enabled) KeepPetVisible();
        petHome = Center(petStage);
        if (PersonalDesktop.Enabled && !PersonalDesktop.SavePoint(paths.StorageRoot,
                new((int)Math.Round(petHome.X), (int)Math.Round(petHome.Y))))
            LogStage("position", "STAGE_POSITION_UNSAVED");
        performance.Physical(grounded ? null : "land");
        if (Flag("completeLanding") && !grounded && !partial && !Flag("dizzy") && !Flag("cancelled") && !draggedWhileSpeaking)
            ArmReaction("land");
        var duration = !PersonalDesktop.Enabled ? 1450 : Flagged("ankle") ? 7100 : Flagged("dizzy") ? 2750 : partial ? 260 : 1550;
        actionUntil = grounded ? TimeSpan.Zero : elapsed.Elapsed + TimeSpan.FromMilliseconds(duration);
        SyncTimerCadence();
    }

    private void FinishAuthoredLanding()
    {
        authoredPetLanding = false;
        if (petStage is not { IsClosed: false } stage) return;
        if (PersonalDesktop.Enabled) KeepPetVisible();
        petHome = Center(stage);
        if (PersonalDesktop.Enabled && !PersonalDesktop.SavePoint(paths.StorageRoot,
                new((int)Math.Round(petHome.X), (int)Math.Round(petHome.Y))))
            LogStage("position", "STAGE_POSITION_UNSAVED");
    }

    private void KeepPetVisible()
    {
        if (petStage is not { IsVisible: true } stage || petDragging || petGrab is not null || authoredPetLanding ||
            fetchingProp is not null || !TransientSurfacePlacement.TryReadNativeBounds(stage, out var bounds)) return;
        var area = Screen.FromRectangle(new(bounds.X, bounds.Y, bounds.Width, bounds.Height)).WorkingArea;
        var point = PersonalCompanionship.Clamp(bounds.X, bounds.Y, bounds.Width, bounds.Height, area);
        if (point.X == bounds.X && point.Y == bounds.Y) return;
        MoveNative(stage, point.X, point.Y);
        petHome = Center(stage);
    }

    private void PublishPetPreferences() =>
        PetHost?.PostEvent(new { type = "character.preferences", preferences = preferences.Current });

    private void PublishPetPreview() =>
        PetHost?.PostEvent(new { type = "character.preview", image = pack.ReadPreview(runtime.ActiveRole) });

    private void PublishBubble()
    {
        var bubble = proactive.Bubble;
        lastBubble = bubble?.ProactiveId;
        var text = StageProactiveRoutes.BubblePreview(bubble, PersonalDesktop.Enabled);
        lastBubbleTicket = proactive.BubbleTicket;
        PetHost?.PostEvent(new { type = "proactive.bubble", id = lastBubble, text, receipt = lastBubbleTicket });
    }

    private void PublishReminder() =>
        PetHost?.PostEvent(new { type = "character.reminder", id = activeReminder?.Id, title = activeReminder?.Title });

    private void AdvanceReminder()
    {
        activeReminder = pendingReminders.Count > 0 ? pendingReminders.Dequeue() : null;
        PublishReminder();
    }

    private async Task<byte[]?> ReadCharacterBundle(string query, CancellationToken token)
    {
        if (query.StartsWith("?handoff=", StringComparison.Ordinal))
        {
            var parts = query[9..].Split("&key=", StringSplitOptions.None);
            if (parts.Length != 2 || parts[1].Length != 64 || !parts[1].All(Uri.IsHexDigit)) return null;
            var assetRole = runtime.ActiveRole;
            var asset = await Task.Run(() => pack.ReadHandoff(assetRole, parts[0], parts[1]), token);
            return runtime.ActiveRole == assetRole ? asset : null;
        }
        var clip = query.StartsWith("?clip=", StringComparison.Ordinal) ? query[6..] : null;
        if (query.Length > 0 && (clip is null || clip.Length is < 1 or > 32 ||
            clip.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))) return null;
        LogStage("bundle.receive", "STAGE_BUNDLE_REQUESTED");
        var role = runtime.ActiveRole;
        var bundle = await Task.Run(() => pack.ReadChibi(role, clip), token);
        if (runtime.ActiveRole != role)
        {
            LogStage("bundle.result", "STAGE_BUNDLE_STALE");
            return null;
        }
        LogStage("bundle.result", bundle is null ? "STAGE_CHIBI_UNAVAILABLE" : "STAGE_BUNDLE_VERIFIED");
        return bundle;
    }

    private void LogStage(string phase, string code) =>
        log.LogInformation("Stage R4 {TimeUtc} {Phase} {Code}", DateTimeOffset.UtcNow, phase, code);

    private void PublishOccupancy() =>
        DrawerHost?.PostEvent(new { type = "drawer.occupancy", open = OpenPropNames() });

    private void PublishOpen(DeskPropKind kind)
    {
        if (!propStates.TryGetValue(kind, out var initialState)) return;
        var host = Host(kind);
        if (kind == DeskPropKind.Journal)
            host?.PostEvent(new { type = "prop.open", initialState, preferences = preferences.Current,
                doubleClickMs = System.Windows.Forms.SystemInformation.DoubleClickTime });
        else
            host?.PostEvent(new { type = "prop.open", initialState, preferences = preferences.Current });
        if (host is { State: WebSurfaceState.Ready })
        {
            host.PostEvent(new { type = "prop.visibility", visible = open.GetValueOrDefault(kind)?.IsVisible == true });
            if (kind == DeskPropKind.Settings && showConnectionPage)
            {
                host.PostEvent(new { type = "settings.openConnection" });
                showConnectionPage = false;
            }
            if (kind == DeskPropKind.JournalArchive && pendingJournalChapter is { } chapter)
            {
                host.PostEvent(new { type = "journal.open", chapter });
                pendingJournalChapter = null;
            }
            if (kind == DeskPropKind.Todo && pendingTodoId is { } id)
            {
                host.PostEvent(new { type = "todo.open", id });
                pendingTodoId = null;
            }
        }
        if (kind == DeskPropKind.Letter)
        {
            host?.PostEvent(new { type = "letter.open", topicRefId = topicId });
            PublishPending();
        }
    }

    private void HidePropsForDockChange(DeskPropKind? except = null)
    {
        if (except is null) stowQueue.Clear();
        else stowQueue.RemoveWhere(k => k != except.Value);
        if (fetchingProp is { } fetching && fetching != except) CancelFetch();
        foreach (var (propKind, window) in open)
        {
            if (propKind == except) continue;
            closing.Remove(propKind);
            propStates.Remove(propKind);
            ReleaseTipsForSurface(PropName(propKind), notifyWindow: true);
            Host(propKind)?.PostEvent(new { type = "prop.visibility", visible = false });
            window.Hide();
            window.Opacity = 1.0;
        }
    }

    private void Dock()
    {
        if (disposed || drawer is null || Screen.PrimaryScreen is not { } screen) return;
        var area = screen.WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(drawer);
        var work = new DeviceRect(area.X, area.Y, area.Width, area.Height);
        var obstacles = open.Values.Where(window => window.IsVisible)
            .Select(window => TransientSurfacePlacement.TryReadNativeBounds(window, out var bounds) ? bounds : default).ToArray();
        var side = preferences.Current.DockSide;
        var width = Math.Min(Drawer.Width, area.Width / dpi.DpiScaleX);
        var height = Math.Min(Drawer.Height, area.Height / dpi.DpiScaleY);
        var scale = new Dpi2(dpi.DpiScaleX, dpi.DpiScaleY);
        var compact = !drawer.TryDock(work, scale, width, height, drawerTopDip, side == "right", obstacles);
        if (compact)
        {
            drawer.TryDock(work, scale, 36, height, drawerTopDip, side == "right", []);
        }
        DrawerHost?.PostEvent(new { type = "drawer.placement", side, compact, preferences = preferences.Current, openProps = OpenPropNames(), journalUnread });
    }

    private void Tick(object? sender, EventArgs args)
    {
        var now = elapsed.Elapsed;
        RefreshPropSound();
        if (actionUntil != TimeSpan.Zero && now >= actionUntil)
        {
            if (authoredPetLanding) FinishAuthoredLanding();
            if (performance.Snapshot.ActionId == "greet_proactive")
            {
                performance.LocalAction("greet_exit");
                actionUntil = now + AuthoredActionDuration("greeting", "exit", 1500);
            }
            else
            {
                performance.Physical(null);
                performance.LocalAction(null);
                actionUntil = TimeSpan.Zero;
            }
        }
        if (now >= nextGate)
        {
            TickWardrobe();
            nextGate = now + TimeSpan.FromMilliseconds(250);
            proactive.Tick();
            var paused = proactive.FullScreen || petStage?.IsVisible != true;
            if (paused != rendererPaused)
            {
                var hadBeenPaused = rendererPaused;
                rendererPaused = paused;
                if (paused) { ResetHandoff("suspended"); SilenceReactions(); StopPropSound(); }
                PetHost?.PostEvent(new { type = "character.suspend", suspended = paused });
                if (!PersonalDesktop.Enabled && hadBeenPaused && !paused && !routes.FocusInProgress && !HasReport && !preferences.Current.ReduceMotion)
                {
                    performance.LocalAction("greet_proactive");
                    actionUntil = now + TimeSpan.FromMilliseconds(3500);
                }
            }
            if (PersonalDesktop.Enabled && !paused && now >= nextMonitorCheck)
            {
                nextMonitorCheck = now + TimeSpan.FromSeconds(2);
                KeepPetVisible();
            }
            if (!PersonalDesktop.Enabled && Rest.Goal == RestGoal.Stand && !paused && proactive.JustResumed &&
                !routes.FocusInProgress && !HasReport && !preferences.Current.ReduceMotion)
            {
                performance.LocalAction("greet_proactive");
                actionUntil = now + TimeSpan.FromMilliseconds(3500);
            }
            TickInteraction();
            var role = runtime.ActiveRole;
            voice.Select(role, preferences.Current.InteractionVoiceEnabled);
            if (voice.Playing && !VoiceAllowedFor(voice.CurrentClip == "M29")) SilenceReactions();
            var key = (role is null ? "" : $"{role.PackageId}/{role.PackageVersion}/{role.AppearanceId}", bridge.ConnectedAdapter);
            if (lastContext != key || (PersonalDesktop.Enabled && !ReferenceEquals(lastContext?.Adapter, key.Item2)))
            {
                companionship.Reset();
                Rest.Reset();
                // A new connection may already have started its first turn between two gate ticks.
                SilenceReactions();
                StopPropSound();
                if (!ActivePersonalTurn)
                {
                    InvalidateExpression("stale_turn");
                    if (PersonalDesktop.Enabled) run = null;
                }
                invitationSelection = null;
                foreach (var (kind, scope) in journalScopes.ToArray())
                    if (scope != bridge.DiaryScope()) open.GetValueOrDefault(kind)?.Close();
                if (lastContext?.Role != key.Item1)
                {
                    localFocus = null;
                    ResetHandoff("role-changed");
                    topicId = proactiveLetter = null;
                    if (!PersonalDesktop.Enabled) run = null;
                }
                if (!bridge.IsConnected) run = null;
                if (fileDeliveryDraft is { } draft && !ReferenceEquals(draft.Adapter, bridge.ConnectedAdapter))
                    fileDeliveryDraft = null;
                lastContext = key;
                foreach (var window in open.Values)
                    if (window.Content is WebView2SurfaceHost host) host.PostEvent(new { type = "stage.changed" });
                hasThinkingClip = null;
                PetHost?.PostEvent(new { type = "character.changed",
                    wardrobeToken = wardrobeVisual?.Target == role ? wardrobeVisual?.Token : null });
                PublishPetPreview();
            }
            if (proactive.Bubble?.ProactiveId != lastBubble || proactive.BubbleTicket != lastBubbleTicket)
                PublishBubble();
            if (HasPendingReport != reportVisible) PublishReport();
        }
        if (now >= nextJournalFlag)
        {
            nextJournalFlag = now + TimeSpan.FromSeconds(4);
            bool unread;
            try { unread = bridge.HasUnreadJournal(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                unread = false;
                if (journalUnread) LogStage("journal.read-indicator", "STAGE_JOURNAL_MIRROR_UNAVAILABLE");
            }
            if (unread != journalUnread)
            {
                journalUnread = unread;
                DrawerHost?.PostEvent(new { type = "drawer.journalUnread", unread });
            }
        }
        if (now >= nextReminder && drawer?.IsVisible == true)
        {
            nextReminder = now + TimeSpan.FromSeconds(1);
            reminders.Dispatch(DateTimeOffset.UtcNow, routes.ReminderTitle, (reminderId, title) =>
            {
                var traySent = tray?.ShowNotification("待办提醒", title) == true;
                if (activeReminder is null)
                {
                    activeReminder = (reminderId, title);
                    PublishReminder();
                }
                else if (activeReminder.Value.Id != reminderId &&
                    !pendingReminders.Any(item => item.Id == reminderId))
                {
                    pendingReminders.Enqueue((reminderId, title));
                }
                return traySent || PetHost is not null;
            });
        }
        var snapshot = performance.Expressions.Check();
        // While this handoff owns the attachment read, choosingLetterImage is expected.
        // Only external preemption (rather than the in-flight read itself) cancels it.
        if (handoffActive && (!HandoffReady || HasReport || petDragging || fetchAction is not null ||
            run is not null || pending is not null || !bridge.IsConnected ||
            (!handoffPending && !handoffResultSent && !CanReceiveAttachmentDrop())))
            ResetHandoff("foreground-priority");
        if (HasReport) CancelFetch();
        if (CanFetch && stowQueue.Count > 0)
        {
            var next = stowQueue.First();
            stowQueue.Remove(next);
            StowProp(next);
        }
        var projected = StageR4Projection.Action(snapshot);
        var receiving = !handoffActive && now < attachmentCatchUntil && projected is not ("dragged" or "land") && !HasReport;
        var invitation = proactive.Bubble;
        var letterState = invitation is not null ? PersonalLetterState.Invitation
            : HasPendingReport ? PersonalLetterState.Report
            : pending is not null ? PersonalLetterState.Waiting : PersonalLetterState.None;
        var foreground = projected is "dragged" or "land" ? projected
            : !PersonalDesktop.Enabled && HasReport ? "holding_letter"
            : receiving ? "catch" : fetchAction;
        CheckDialogue(invitation, foreground);
        var daily = pack.HasDailyMotions(runtime.ActiveRole);
        var social = daily && pack.HasLetterMotions(runtime.ActiveRole);
        var action = PersonalDesktop.Enabled
            ? companionship.Project(now, foreground ?? (projected == "holding_letter" ? "idle" : projected),
                routes.FocusInProgress, ActivePersonalTurn, proactive.QuietForMotion, rendererPaused,
                preferences.Current.ReduceMotion, letterState, proactive.RecentlyUsedDesktop || proactive.JustResumed,
                daily, performance.Expressions.RestAfterGesture(run))
            : foreground ?? (projected is "idle" or "holding_letter"
                ? routes.FocusInProgress && !preferences.Current.ReduceMotion ? "write_journal"
                    : run is not null && !preferences.Current.ReduceMotion ? "thinking"
                    : DateTime.Now.Hour is >= 23 or < 5 ? "sleep" : "sit"
                : projected);
        if (social && !PersonalDesktop.Enabled && letterState == PersonalLetterState.Waiting &&
            action == "thinking" && projected is "idle" or "holding_letter")
            action = "sit";
        var opening = letterOffer.Opening(invitation, now,
            PersonalDesktop.Enabled && social && action == "holding_letter" && !ActivePersonalTurn &&
            !handoffActive && !petDragging && !authoredPetLanding && !proactive.HasNarration &&
            !voice.Reading && activeReminder is null && pending is null && foreground is null &&
            Rest.Goal == RestGoal.Stand);
        if (opening is not null) action = opening;
        var held = fetchingProp is { } prop && fetchAction is "catch" or "run" or "walk-drawer" &&
            open.GetValueOrDefault(prop)?.IsVisible != true ? PropName(prop) : receiving ? "carrier" : null;
        var emotion = PersonalDesktop.Enabled && (proactive.QuietForMotion || routes.FocusInProgress)
            ? "neutral" : snapshot.Intent?.Emotion ?? "neutral";
        if (social && (action == "holding_letter" || opening is not null) && invitation?.Emotion is
            "happy" or "shy" or "surprised" or "serious" or "sleepy")
            emotion = invitation.Emotion;
        var restful = social && pack.HasRestMotions(runtime.ActiveRole);
        var canRest = restful && proactive.ActivityAvailable && !rendererPaused && !preferences.Current.ReduceMotion &&
            !proactive.QuietForMotion && !routes.FocusInProgress && !ActivePersonalTurn && run is null &&
            !handoffActive && !petDragging && !authoredPetLanding && foreground is null &&
            action is "idle" or "sit" or "sleep" && letterState == PersonalLetterState.None &&
            activeReminder is null && !voice.Reading && snapshot.MouthLevel <= 0;
        Rest.Update(now, canRest, proactive.RecentlyUsedDesktop || proactive.JustResumed);
        var resting = Rest.Goal != RestGoal.Stand;
        if (resting) emotion = "neutral";
        // The player uses the ordinary return-to-stand path to finish a thinking gesture.
        var allowFidgets = !resting && (!PersonalDesktop.Enabled || companionship.AllowFidgets ||
            (opening == "sit" && invitation?.ActionId == "thinking")) && !handoffActive &&
            activeReminder is null && !routes.FocusInProgress && !rendererPaused && !proactive.QuietForMotion;
        var item = social ? (object?)invitation ?? (HasPendingReport ? pending : null) : null;
        var startingLetter = letterOffer.Update(item, action == "holding_letter");
        var releaseLetter = social ? letterOffer.Release : PersonalDesktop.Enabled && companionship.ReleaseLetter;
        // A completed turn may nod silently. Only explicit local/semantic acts
        // can speak, and the player still needs to acknowledge the exact pose.
        // The personal expression owns its own optional audio. A silent choice must
        // also suppress the legacy nod, thinking, wave and random face sounds.
        var personalExpression = PersonalDesktop.Enabled && ContactSounds && performance.Expressions.Tracking is not null;
        if (personalExpression && !startingLetter)
        {
            observedIntent = snapshot.Intent;
            if (reaction.Action is "nod" or "thinking" or "greet_proactive" or "happy" or "shy" or "surprised")
                reaction.Reset();
        }
        else if (social) SocialReaction(snapshot.Intent, action, emotion, startingLetter);
        if (lastRest != Rest.Goal)
        {
            if (Rest.Goal == RestGoal.Peek) ArmReaction("rest_wake");
            if (Rest.GreetOnWake) ArmReaction("rest_stand");
            LogStage("rest.transition", $"STAGE_REST_{Rest.Goal.ToString().ToUpperInvariant()}");
        }
        if (daily && !personalExpression && opening is null && action != lastFrame.Action && action == projected && action is "nod" or "thinking" &&
            (!social || !performance.HasNarration(snapshot.Intent)))
            ArmReaction(action);
        if (voice.Playing && voice.CurrentClip == "M35" && action is "sit" or "idle" or "sleep")
            emotion = "happy";
        var frame = (action, emotion,
            StageR4Projection.Mouth(voice.Speaking ? voice.Mouth : snapshot.MouthLevel), (int)snapshot.Priority, facing, held, allowFidgets);
        SyncTimerCadence(now, snapshot.MouthLevel);
        if (PersonalDesktop.Enabled)
            observationSample = (runtime.ActiveRole, bridge.ConnectedAdapter, now);
        var expressionId = performance.Expressions.FrameId;
        var expression = performance.Expressions.Tracking;
        var working = routes.FocusInProgress && !preferences.Current.ReduceMotion && !rendererPaused;
        if (reaction.Action is { } expected && !(expected switch
            {
                "focus_exit" => !working && action is "idle" or "sit" or "sleep" && !handoffActive,
                "focus_enter" => working && localFocus is not null && !handoffActive && !petDragging,
                "lift_head" or "lift_limb" => petDragging && authoredPetGrab && action == "dragged",
                "land_quick" or "land_dizzy" => authoredPetLanding && action == "land",
                "caught" => action is "peek_side" or "sit" or "idle" or "sleep",
                "rest_wake" => Rest.Goal == RestGoal.Peek,
                "rest_stand" => Rest.GreetOnWake && canRest,
                "invitation" or "question" => action == "holding_letter" && ReferenceEquals(item, reactionItem),
                "happy" or "shy" or "surprised" => !resting && emotion == expected && action is "idle" or "sit" or "sleep",
                _ => expected == action
            }))
            reaction.Reset();
        if (reaction.Id is null) reactionItem = null;
        var speaking = voice.Speaking || snapshot.MouthLevel > 0;
        var invitationReceipt = action == "holding_letter" && invitation is not null ? proactive.BubbleTicket : null;
        if (frame == lastFrame && lastRest == Rest.Goal && expressionId == lastExpressionFrame &&
            expression == lastTracking && invitationReceipt == lastInvitationReceipt && !releaseLetter &&
            lastReactionId == reaction.Id && speaking == lastSpeaking && working == lastWorking) return;
        lastWorking = working;
        lastReactionId = reaction.Id;
        lastSpeaking = speaking;
        lastExpressionFrame = expressionId;
        lastTracking = expression;
        lastInvitationReceipt = invitationReceipt;
        lastFrame = frame;
        lastRest = Rest.Goal;
        PetHost?.PostEvent(new { type = "character.frame", expressionId, expression, allowFidgets, releaseLetter, resumeLetter = letterOffer.Resume,
            restGoal = lastRest.ToString(), invitationReceipt,
            reactionId = reaction.Id, reactionAction = reaction.Action, speaking, working,
            action = frame.Item1, emotion = frame.Item2,
            mouth = frame.Item3, priority = frame.Item4, facing, held, tapSide = action == "poke_cheek" ? tapSide : null });
    }

    private void SyncTimerCadence(TimeSpan? now = null, double? mouthLevel = null)
    {
        if (timer is null) return;
        var current = now ?? elapsed.Elapsed;
        var active = petDragging || fetchingProp is not null || stowQueue.Count > 0 ||
            actionUntil != TimeSpan.Zero || run is not null || handoffActive || current < attachmentCatchUntil ||
            voice.Playing || (mouthLevel ?? performance.Snapshot.MouthLevel) > 0;
        var desired = TimeSpan.FromMilliseconds(active ? 33 : 250);
        if (timer.Interval != desired) timer.Interval = desired;
    }

    private WebView2SurfaceHost? Host(DeskPropKind kind) => open.GetValueOrDefault(kind)?.Content as WebView2SurfaceHost;
    private WebView2SurfaceHost? PetHost => petStage?.Content as WebView2SurfaceHost;
    private WebView2SurfaceHost? DrawerHost => drawer?.Content as WebView2SurfaceHost;

    private WebView2SurfaceHost? TipSurfaceHost(string surfaceKey) =>
        surfaceKey == "drawer" ? DrawerHost
        : Enum.TryParse<DeskPropKind>(surfaceKey, true, out var kind) ? Host(kind) : null;

    private void ReleaseTipsForSurface(string surfaceKey, bool notifyWindow)
    {
        if (tips.Release(surfaceKey) && notifyWindow)
            TipSurfaceHost(surfaceKey)?.PostEvent(new { type = "tips.hide" });
    }

    private void BroadcastTipsEvent(object payload)
    {
        DrawerHost?.PostEvent(payload);
        foreach (var window in open.Values)
            if (window.Content is WebView2SurfaceHost host) host.PostEvent(payload);
    }

    public void Dispose()
    {
        // DI can release the same singleton through both concrete and interface
        // registrations. A repeated release has no dispatcher work left to do.
        if (disposed) return;
        dispatcher.VerifyAccess();
        disposed = true;
        voice.LibraryChanged -= VoiceLibraryChanged;
        routes.LocalFocusStarted -= BindLocalFocus;
        routes.LocalTodoCompleted -= CelebrateLocalTodo;
        proactive.LocalFocusSignal -= FocusTransition;
        proactive.TransferBusy = null;
        proactive.TracePresentation = null;
        SilenceReactions();
        performance.Express = null;
        performance.Expressions.Stop("closed");
        DisposeVisibility();
        StopPropSound();
        foreach (var effect in effects.Values) effect.Close();
        effects.Clear();
        readyEffects.Clear();
        ClearLetterAttachments();
        ReleaseSentLetterAttachments(_ => true);
        shutdown.Cancel();
        shutdown.Dispose();
        bridge.TurnEvent -= OnTurn;
        if (tray is not null)
        {
            tray.ChatRequested -= OpenLetterFromTray;
            tray.RestoreRequested -= RestoreFromTray;
            tray.ShowHideRequested -= ToggleFromTray;
            tray.SettingsRequested -= OpenSettingsFromTray;
            tray.OpenPackFolderRequested -= OpenPackagesFromTray;
            tray.ExitRequested -= ExitFromTray;
        }
        timer?.Stop();
        stowQueue.Clear();
        CancelFetch();
        EndDrawerDrag();
        approval?.Close();
        petStage?.Close();
        drawer?.Close();
        manager?.Dispose();
    }
}
