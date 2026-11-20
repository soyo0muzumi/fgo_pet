using System.IO;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.App.CardDeck;
using FgoPet.App.Focus;
using FgoPet.App.Runtime;
using FgoPet.App.Services;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Focus;
using FgoPet.Core.Portraits;
using FgoPet.Core.Todo;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using FgoPet.Kernel.Companion;
using FgoPet.Platform.WindowText;
using Xunit;

namespace FgoPet.App.Tests.CardDeck;

public sealed class CardDeckSessionTests
{
    private static readonly ActiveRoleState TestRole = new("pkg-mash", "default", "1.0.0", "servant-mash");

    [Fact]
    public async Task Focus_toggle_and_preset_work_offline_and_require_active_role()
    {
        var focus = new FakeFocusSessionService();
        var runtime = new AppRuntime();
        using var session = new CardDeckSession(focus: focus, runtime: runtime);

        Assert.True(session.ReadSnapshot().IsOfflineModel);

        var blocked = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusToggle), CancellationToken.None);
        Assert.False(blocked.Success);
        Assert.Equal("FOCUS_ROLE_REQUIRED", blocked.ErrorCode);

        runtime.SetActiveRole(TestRole);

        var preset = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 15 }), CancellationToken.None);
        Assert.True(preset.Success);
        Assert.Equal(15, session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!.FocusMinutes);

        var started = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusToggle), CancellationToken.None);
        Assert.True(started.Success);
        var focusCard = session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!;
        Assert.True(focusCard.IsRunning);
        Assert.Equal(15 * 60, focusCard.RemainingSeconds);

        var paused = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusToggle), CancellationToken.None);
        Assert.True(paused.Success);
        Assert.False(session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!.IsRunning);
    }

    [Fact]
    public async Task Todo_orders_by_due_date_enforces_steps_quick_adds_and_triggers_happy_expression()
    {
        var now = DateTimeOffset.Parse("2026-11-20T09:00:00Z");
        var repo = new InMemoryTodoRepository();
        var todos = new TodoApplicationService(repo, new FixedTimeProvider(now));
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var presentation = new CompanionPresentation(runtime);
        using var session = new CardDeckSession(todos: todos, runtime: runtime, presentation: presentation, time: new FixedTimeProvider(now));

        var later = todos.Create("Later task", null, TodoPriority.Normal, now.AddHours(6));
        var earliest = todos.Create("Earliest task", null, TodoPriority.High, now.AddHours(1));
        var stepped = todos.Create("Stepped task", null, TodoPriority.Normal, now.AddHours(3), ["Step 1"]);

        var snap = session.ReadSnapshot();
        var todoCard = snap.Cards.Single(c => c.Id == "todo");
        Assert.Equal(3, todoCard.TodoDetail!.ActiveCount);
        Assert.Equal(new[] { earliest.Id, stepped.Id, later.Id }, todoCard.TodoDetail.TopItems.Select(t => t.Id).ToArray());

        var blockedStep = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoToggleComplete, new { id = stepped.Id }),
            CancellationToken.None);
        Assert.False(blockedStep.Success);
        Assert.Equal("TODO_HAS_INCOMPLETE_STEPS", blockedStep.ErrorCode);

        var completed = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoToggleComplete, new { id = earliest.Id }),
            CancellationToken.None);
        Assert.True(completed.Success);
        Assert.Equal(2, session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.ActiveCount);
        Assert.Equal(ExpressionSemantic.Happy, presentation.Current?.Expression);

        var invalidBlank = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoQuickAdd, new { title = "   " }),
            CancellationToken.None);
        Assert.False(invalidBlank.Success);
        Assert.Equal("TODO_TITLE_INVALID", invalidBlank.ErrorCode);

        var invalidLong = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoQuickAdd, new { title = new string('a', 161) }),
            CancellationToken.None);
        Assert.False(invalidLong.Success);
        Assert.Equal("TODO_TITLE_INVALID", invalidLong.ErrorCode);

        var added = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoQuickAdd, new { title = "Buy milk" }),
            CancellationToken.None);
        Assert.True(added.Success);
        Assert.Equal(3, session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.ActiveCount);
    }

    [Fact]
    public async Task Screen_toggle_requests_settings_when_unapproved_and_configures_when_approved()
    {
        var awareness = new FakeAwarenessControls(approved: false);
        using var session = new CardDeckSession(awareness: awareness);

        string? requestedTarget = null;
        session.HostNavigationRequested += target => requestedTarget = target;

        var unapprovedResult = await session.HandleCommandAsync(Cmd(CardDeckCommands.ScreenToggle), CancellationToken.None);
        Assert.False(unapprovedResult.Success);
        Assert.Equal("SCREEN_APPROVAL_REQUIRED", unapprovedResult.ErrorCode);
        Assert.Equal(CardDeckHostNavigationTargets.SettingsAwareness, requestedTarget);

        awareness.Approved = true;

        var enabledResult = await session.HandleCommandAsync(Cmd(CardDeckCommands.ScreenToggle), CancellationToken.None);
        Assert.True(enabledResult.Success);
        Assert.True(session.ReadSnapshot().ScreenWatchActive);

        var disabledResult = await session.HandleCommandAsync(Cmd(CardDeckCommands.ScreenToggle), CancellationToken.None);
        Assert.True(disabledResult.Success);
        Assert.False(session.ReadSnapshot().ScreenWatchActive);
    }

    [Fact]
    public async Task Protocol_validation_rejects_bad_commands_and_normalizes_hit_regions()
    {
        using var session = new CardDeckSession();

        var unknown = await session.HandleCommandAsync(Cmd("deck.unknown"), CancellationToken.None);
        Assert.False(unknown.Success);
        Assert.Equal("DECK_COMMAND_UNKNOWN", unknown.ErrorCode);

        var badMode = await session.HandleCommandAsync(Cmd(CardDeckCommands.Mode, new { mode = "invalid_mode" }), CancellationToken.None);
        Assert.False(badMode.Success);
        Assert.Equal("DECK_COMMAND_INVALID", badMode.ErrorCode);

        var badPresetLow = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 4 }), CancellationToken.None);
        Assert.False(badPresetLow.Success);
        Assert.Equal("FOCUS_PRESET_INVALID", badPresetLow.ErrorCode);

        var badPresetHigh = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 181 }), CancellationToken.None);
        Assert.False(badPresetHigh.Success);
        Assert.Equal("FOCUS_PRESET_INVALID", badPresetHigh.ErrorCode);

        IReadOnlyList<CardDeckHitRect>? capturedRegions = null;
        session.HitRegionsChanged += rects => capturedRegions = rects;

        var manyRects = new List<object>
        {
            new { x = -10.0, y = 5.0, width = 100.0, height = 40.0 },
            new { x = 10.0, y = 10.0, width = 0.0, height = 40.0 },
            new { x = 10.0, y = 10.0, width = 40.0, height = -5.0 },
        };
        for (var i = 0; i < 70; i++)
        {
            manyRects.Add(new { x = (double)i, y = 1.0, width = 20.0, height = 20.0 });
        }

        var hitResult = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.HitRegions, new { rects = manyRects }),
            CancellationToken.None);
        Assert.True(hitResult.Success);
        Assert.NotNull(capturedRegions);
        Assert.Equal(64, capturedRegions!.Count);
        Assert.Equal(0.0, capturedRegions[0].X);
        Assert.Equal(5.0, capturedRegions[0].Y);
        Assert.All(capturedRegions, r => Assert.True(r.Width > 0 && r.Height > 0));
    }

    [Fact]
    public async Task Phase2_fed_file_and_window_cards_deduplicate_cap_at_8_evict_icons_and_redact_paths()
    {
        const string TinyPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

        var iconStore = new CardDeckIconStore();
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var presentation = new CompanionPresentation(runtime);
        using var session = new CardDeckSession(runtime: runtime, presentation: presentation, iconStore: iconStore);

        var firstIcon = iconStore.RegisterPngDataUrl(TinyPng)!;
        session.PresentFedFile(new CardDeckFedFileRequest(
            @"C:\Work\SecretFolder\review.md",
            false,
            "review.md",
            "MD",
            "12.0 KB",
            "# Heading",
            "cobalt",
            firstIcon));

        var snap = session.ReadSnapshot();
        Assert.Equal(CardDeckMode.Stack, snap.Mode);
        Assert.Equal(ExpressionSemantic.Happy, presentation.Current?.Expression);
        var top = snap.Cards[0];
        Assert.Equal(CardKind.FedFile, top.Kind);
        Assert.Equal("NEW", top.IndexLabel);
        Assert.True(top.IsTemporary);
        Assert.True(top.VisualShell?.PreferBlurTextPane);
        Assert.Equal(firstIcon, top.VisualShell?.IconAssetId);

        // Snapshot JSON must never expose raw filesystem directory paths to WebView
        var json = JsonSerializer.Serialize(snap);
        Assert.DoesNotContain(@"C:\Work\SecretFolder", json, StringComparison.OrdinalIgnoreCase);

        // Same file re-dropped deduplicates and evicts previous icon
        var secondIcon = iconStore.RegisterPngDataUrl(TinyPng)!;
        session.PresentFedFile(new CardDeckFedFileRequest(
            @"C:\Work\SecretFolder\review.md",
            false,
            "review.md",
            "MD",
            "12.5 KB",
            "# Updated",
            "cobalt",
            secondIcon));
        Assert.Equal(1, session.ReadSnapshot().Cards.Count(c => c.IsTemporary));
        Assert.Null(await iconStore.LoadAsync(firstIcon, CancellationToken.None));
        Assert.NotNull(await iconStore.LoadAsync(secondIcon, CancellationToken.None));

        // Exceeding MaxTemporaryCards (8) evicts the oldest fed card and its icon
        for (var i = 0; i < 8; i++)
        {
            var icon = iconStore.RegisterPngDataUrl(TinyPng)!;
            session.PresentFedFile(new CardDeckFedFileRequest(
                $@"C:\Work\file-{i}.txt",
                false,
                $"file-{i}.txt",
                "TXT",
                "1 KB",
                null,
                "cobalt",
                icon));
        }
        Assert.Equal(8, session.ReadSnapshot().Cards.Count(c => c.IsTemporary));
        Assert.Null(await iconStore.LoadAsync(secondIcon, CancellationToken.None));

        // Explicit dismiss clears temporary card and its icon
        var newest = session.ReadSnapshot().Cards[0];
        var dismissResult = await session.HandleCommandAsync(Cmd(CardDeckCommands.Dismiss, new { cardId = newest.Id }), CancellationToken.None);
        Assert.True(dismissResult.Success);
        Assert.Equal(7, session.ReadSnapshot().Cards.Count(c => c.IsTemporary));
        Assert.Null(await iconStore.LoadAsync(newest.VisualShell!.IconAssetId!, CancellationToken.None));
    }

    [Fact]
    public async Task Phase2_fed_action_routes_folder_image_window_and_pack_explicitly()
    {
        var workspace = new FakeWorkspaceSelection();
        var image = new FakeImageSelection();
        var window = new FakeWindowSelection();
        using var session = new CardDeckSession(
            workspaceSelection: workspace,
            imageSelection: image,
            windowSelection: window);

        var targets = new List<string>();
        session.HostNavigationRequested += target => targets.Add(target);

        session.PresentFedFile(new CardDeckFedFileRequest(@"C:\Repos\fgo_pet", true, "fgo_pet", "DIR", "本地目录", null, "amber", null));
        var folderCard = session.ReadSnapshot().Cards[0];
        var folderRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = folderCard.Id }), CancellationToken.None);
        Assert.True(folderRes.Success);
        Assert.Equal(@"C:\Repos\fgo_pet", workspace.ChosenPath);
        Assert.Equal(CardDeckMode.IdlePeek, session.ReadSnapshot().Mode);

        session.PresentFedFile(new CardDeckFedFileRequest(@"C:\Pics\shot.png", false, "shot.png", "PNG", "32.0 KB", null, "violet", null, IsImage: true));
        var imgCard = session.ReadSnapshot().Cards[0];
        var imgRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = imgCard.Id }), CancellationToken.None);
        Assert.True(imgRes.Success);
        Assert.Equal(@"C:\Pics\shot.png", image.ChosenPath);

        session.PresentFedWindow(new CardDeckFedWindowRequest("Program.cs - Code", "Code", "violet", null));
        var winCard = session.ReadSnapshot().Cards[0];
        var winRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = winCard.Id }), CancellationToken.None);
        Assert.True(winRes.Success);
        Assert.Equal("tok-code", window.PreviewedToken);
        Assert.True(window.Attached);

        session.PresentFedFile(new CardDeckFedFileRequest(@"C:\Packs\mash.fgopetpack", false, "mash.fgopetpack", "PACK", "2.0 MB", null, "violet", null));
        var packCard = session.ReadSnapshot().Cards[0];
        var packRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = packCard.Id }), CancellationToken.None);
        Assert.True(packRes.Success);

        Assert.Equal(
            [
                CardDeckHostNavigationTargets.Dialogue,
                CardDeckHostNavigationTargets.Dialogue,
                CardDeckHostNavigationTargets.Dialogue,
                CardDeckHostNavigationTargets.Settings,
            ],
            targets);
    }

    private sealed class FakeWorkspaceSelection : IChatWorkspaceSelection
    {
        public string? ChosenPath { get; private set; }
        public bool CanChoose => true;
        public string? Label => ChosenPath;
        public event EventHandler? Changed { add { } remove { } }
        public bool Choose(Func<string?> nativePicker)
        {
            ChosenPath = nativePicker();
            return ChosenPath is not null;
        }
        public void Clear() => ChosenPath = null;
    }

    private sealed class FakeImageSelection : IChatImageSelection
    {
        public string? ChosenPath { get; private set; }
        public bool CanChoose => true;
        public string? Label => ChosenPath;
        public string Disclosure => "test";
        public event EventHandler? Changed { add { } remove { } }
        public Task<bool> ChooseAsync(Func<string?> nativePicker, CancellationToken token)
        {
            ChosenPath = nativePicker();
            return Task.FromResult(ChosenPath is not null);
        }
        public void Clear() => ChosenPath = null;
    }

    private sealed class FakeWindowSelection : IChatWindowSelection
    {
        public string? PreviewedToken { get; private set; }
        public bool Attached { get; private set; }
        public bool CanChoose => true;
        public bool IsReading => false;
        public WindowTextSnapshot? Current => null;
        public WindowTextSnapshot? Preview { get; private set; }
        public SelectedWindowContent? CurrentContent => null;
        public event EventHandler? Changed { add { } remove { } }
        public IReadOnlyList<WindowTextCandidate> ListCandidates() =>
            [new WindowTextCandidate("tok-code", "Program.cs - Code", "Code")];
        public Task<WindowTextSnapshot?> PreviewAsync(string candidateToken, CancellationToken cancellationToken)
        {
            PreviewedToken = candidateToken;
            Preview = new WindowTextSnapshot("Program.cs - Code", "Code", "sample text", DateTimeOffset.UtcNow, WindowTextReadStatus.Complete);
            return Task.FromResult<WindowTextSnapshot?>(Preview);
        }
        public Task<WindowTextSnapshot?> RereadAsync(CancellationToken cancellationToken) => Task.FromResult<WindowTextSnapshot?>(null);
        public bool AttachPreview()
        {
            if (Preview?.CanAttach != true) return false;
            Attached = true;
            return true;
        }
        public void CancelPreview() { }
        public void Clear() { }
    }

    private static CardDeckCommand Cmd(string type, object? payload = null) =>
        new(type, "req-1", JsonSerializer.SerializeToElement(payload ?? new { }));

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeFocusSessionService : IFocusSessionService
    {
        public FocusSession Current { get; private set; } = FocusSession.Idle;
        public event EventHandler? SnapshotChanged;
        public event EventHandler? PersistenceFailed { add { } remove { } }

        public void Start(FocusPreset preset, string servantId)
        {
            Current = FocusSession.Start("session-1", servantId, preset, DateTimeOffset.UtcNow);
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Pause()
        {
            Current = Current.RestorePaused();
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Resume()
        {
            Current = Current with { Status = FocusStatus.Focusing };
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            Current = FocusSession.Idle;
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Tick() { }
        public void Restore() { }
    }

    private sealed class InMemoryTodoRepository : ITodoRepository
    {
        private readonly Dictionary<string, TodoItem> _items = new(StringComparer.Ordinal);

        public void Save(TodoItem todo) => _items[todo.Id] = todo;

        public TodoItem? Get(string id) => _items.GetValueOrDefault(id);

        public IReadOnlyList<TodoItem> List(TodoStatus? status = null) =>
            status is null
                ? _items.Values.ToArray()
                : _items.Values.Where(item => item.Status == status.Value).ToArray();

        public IReadOnlyList<TodoItem> ListCompletedOn(DateOnly localDate) =>
            _items.Values.Where(item => item.Status == TodoStatus.Completed
                && item.CompletedAt?.ToLocalTime().Date == localDate.ToDateTime(TimeOnly.MinValue).Date).ToArray();

        public void Delete(string id) => _items.Remove(id);
    }

    private sealed class FakeAwarenessControls(bool approved) : ICompanionAwarenessControls
    {
        private CompanionAwarenessOptions _options = new();
        private long _revision = 1;
        public bool Approved { get; set; } = approved;

        public CompanionAwarenessStatus GetStatus() => new(
            "ctx-1",
            _revision,
            Available: true,
            ModelRecipient: "test-model",
            ModelApprovalCurrent: Approved,
            Options: _options,
            RequestsUsed: 0,
            Windows: [],
            ActivityStatus: "ready");

        public ValueTask<CompanionAwarenessStatus> ConfigureAsync(
            string contextToken,
            long expectedRevision,
            CompanionAwarenessOptions options,
            CancellationToken token)
        {
            _options = options;
            _revision++;
            return ValueTask.FromResult(GetStatus());
        }

        public ValueTask<IReadOnlyList<CompanionAwarenessWindow>> ListWindowsAsync(string contextToken, CancellationToken token) =>
            ValueTask.FromResult<IReadOnlyList<CompanionAwarenessWindow>>([]);

        public ValueTask<CompanionAwarenessStatus> AllowWindowAsync(
            string contextToken,
            long expectedRevision,
            string candidateToken,
            CancellationToken token) => ValueTask.FromResult(GetStatus());

        public ValueTask<CompanionAwarenessStatus> ClearWindowsAsync(
            string contextToken,
            long expectedRevision,
            CancellationToken token) => ValueTask.FromResult(GetStatus());
    }
}
