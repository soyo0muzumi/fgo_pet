using System.IO;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.App.CardDeck;
using FgoPet.App.Dialogue;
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
        session.SetMode(CardDeckMode.Expanded, "todo");
        var expandedTodo = session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!;
        Assert.Equal(earliest.Id, Assert.Single(expandedTodo.CompletedToday!).Id);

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

    [Theory]
    [InlineData(CardDeckHostNavigationTargets.SettingsMemory, CardDeckHostNavigationTargets.SettingsMemory)]
    [InlineData(CardDeckHostNavigationTargets.SettingsAwareness, CardDeckHostNavigationTargets.SettingsAwareness)]
    [InlineData(CardDeckHostNavigationTargets.SettingsTopics, CardDeckHostNavigationTargets.SettingsTopics)]
    [InlineData("unsupported", CardDeckHostNavigationTargets.Settings)]
    public async Task Journal_chapters_use_only_registered_settings_targets(string requested, string expected)
    {
        using var session = new CardDeckSession();
        string? target = null;
        session.HostNavigationRequested += value => target = value;

        var result = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.ExpandSettings, new { target = requested }), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(expected, target);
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

        var badPresetHigh = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 100 }), CancellationToken.None);
        Assert.False(badPresetHigh.Success);
        Assert.Equal("FOCUS_PRESET_INVALID", badPresetHigh.ErrorCode);

        var maximumPreset = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 99 }), CancellationToken.None);
        Assert.True(maximumPreset.Success);
        Assert.Equal(5_940, session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!.RemainingSeconds);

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

    [Fact]
    public async Task Window_action_rejects_a_different_title_from_the_same_application()
    {
        var window = new FakeWindowSelection();
        using var session = new CardDeckSession(windowSelection: window);
        session.PresentFedWindow(new CardDeckFedWindowRequest("Different window", "Code", "violet", null));
        var card = Assert.Single(session.ReadSnapshot().Cards.Where(item => item.IsTemporary));

        var result = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = card.Id }), default);

        Assert.False(result.Success);
        Assert.Equal("WINDOW_TARGET_UNAVAILABLE", result.ErrorCode);
        Assert.Null(window.PreviewedToken);
    }

    [Fact]
    public async Task Native_handle_selects_one_window_even_when_legacy_metadata_is_ambiguous()
    {
        var window = new FakeWindowSelection { DuplicateTitle = true };
        using var session = new CardDeckSession(windowSelection: window);
        var request = new CardDeckFedWindowRequest("Program.cs - Code", "Code", "violet", null);
        session.PresentFedWindow(request);
        var legacyCard = session.ReadSnapshot().Cards[0];
        var ambiguous = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = legacyCard.Id }), default);
        Assert.Equal("WINDOW_TARGET_UNAVAILABLE", ambiguous.ErrorCode);
        Assert.Null(window.PreviewedToken);

        session.PresentFedWindow(request with { TrustedWindowHandle = 42 });
        var exactCard = session.ReadSnapshot().Cards[0];
        Assert.True((await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = exactCard.Id }), default)).Success);
        Assert.Equal("tok-exact", window.PreviewedToken);
    }

    [Fact]
    public async Task A_file_drop_does_not_read_until_the_file_card_action()
    {
        var file = new FakeFileSelection();
        using var session = new CardDeckSession(fileSelection: file);
        const string path = @"C:\Repo\notes.md";
        session.PresentFedFile(new CardDeckFedFileRequest(path, false, "notes.md", "MD", "12 B", null, "cobalt", null));
        var card = session.ReadSnapshot().Cards[0];
        Assert.Null(file.ChosenPath);
        Assert.True((await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = card.Id }), default)).Success);
        Assert.Equal(path, file.ChosenPath);
    }

    [Fact]
    public async Task A_textless_window_is_captured_only_on_the_disclosed_card_action()
    {
        var reader = new TextlessReader();
        var images = new FakeImageSelection();
        using var window = new ChatWindowSelection(reader, () => "fixture", images: images);
        using var session = new CardDeckSession(windowSelection: window);
        session.PresentFedWindow(new CardDeckFedWindowRequest("Fixture window", "Fixture", "violet", null));
        var card = session.ReadSnapshot().Cards[0];
        Assert.Null(reader.CapturedToken);

        var result = await session.HandleCommandAsync(Cmd(CardDeckCommands.FedAction, new { cardId = card.Id }), default);

        Assert.True(result.Success, result.ErrorCode);
        Assert.Contains("截图", card.PrimaryActionLabel);
        Assert.Equal("fixture-token", reader.CapturedToken);
        Assert.Equal("image/png", images.ImportedMimeType);
    }

    [Fact]
    public async Task Phase3_focus_stop_and_detail_fields_track_pause_stop_and_cycle()
    {
        var focus = new FakeFocusSessionService();
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var session = new CardDeckSession(focus: focus, runtime: runtime);

        await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusPreset, new { minutes = 15 }), CancellationToken.None);
        await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusToggle), CancellationToken.None);

        var runningDetail = session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!;
        Assert.True(runningDetail.IsRunning);
        Assert.False(runningDetail.IsPaused);
        Assert.True(runningDetail.CanStop);
        Assert.Equal(900, runningDetail.TotalSeconds);
        Assert.Equal("专注阶段", runningDetail.PhaseLabel);
        Assert.Equal(1, runningDetail.CurrentCycle);
        Assert.Equal(1, runningDetail.TotalCycles);

        await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusToggle), CancellationToken.None);
        var pausedCard = session.ReadSnapshot().Cards.Single(c => c.Id == "focus");
        Assert.Equal("继续", pausedCard.PrimaryActionLabel);
        Assert.True(pausedCard.FocusDetail!.IsPaused);
        Assert.True(pausedCard.FocusDetail.CanStop);

        var stopped = await session.HandleCommandAsync(Cmd(CardDeckCommands.FocusStop), CancellationToken.None);
        Assert.True(stopped.Success);
        var stoppedDetail = session.ReadSnapshot().Cards.Single(c => c.Id == "focus").FocusDetail!;
        Assert.False(stoppedDetail.IsRunning);
        Assert.False(stoppedDetail.IsPaused);
        Assert.False(stoppedDetail.CanStop);
        Assert.Equal(900, stoppedDetail.RemainingSeconds);
    }

    [Fact]
    public async Task Phase3_todo_toggle_step_and_quick_add_priority_due_today()
    {
        var now = DateTimeOffset.Parse("2026-11-20T09:00:00Z");
        var repo = new InMemoryTodoRepository();
        var todos = new TodoApplicationService(repo, new FixedTimeProvider(now));
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var presentation = new CompanionPresentation(runtime);
        using var session = new CardDeckSession(todos: todos, runtime: runtime, presentation: presentation, time: new FixedTimeProvider(now));

        var stepped = todos.Create("Multi-step", null, TodoPriority.Normal, now.AddHours(2), ["Step A", "Step B"]);
        var entry = session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.TopItems.Single();
        Assert.Equal(2, entry.Steps!.Count);
        Assert.Equal("normal", entry.Priority);

        var step1Res = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoToggleStep, new { todoId = stepped.Id, stepId = entry.Steps[0].Id }),
            CancellationToken.None);
        Assert.True(step1Res.Success);
        Assert.Equal(ExpressionSemantic.Happy, presentation.Current?.Expression);
        var afterStep1 = session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.TopItems.Single();
        Assert.True(afterStep1.Steps![0].IsCompleted);
        Assert.True(afterStep1.HasIncompleteSteps);

        var step2Res = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoToggleStep, new { todoId = stepped.Id, stepId = entry.Steps[1].Id }),
            CancellationToken.None);
        Assert.True(step2Res.Success);
        var afterStep2 = session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.TopItems.Single();
        Assert.False(afterStep2.HasIncompleteSteps);

        var completeRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoToggleComplete, new { id = stepped.Id }),
            CancellationToken.None);
        Assert.True(completeRes.Success);

        var addRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TodoQuickAdd, new { title = "Urgent fix", priority = "high", dueToday = true }),
            CancellationToken.None);
        Assert.True(addRes.Success);
        var addedEntry = session.ReadSnapshot().Cards.Single(c => c.Id == "todo").TodoDetail!.TopItems.Single();
        Assert.Equal("high", addedEntry.Priority);
        var persisted = Assert.Single(todos.ListActive());
        Assert.Equal(TodoPriority.High, persisted.Priority);
        Assert.NotNull(persisted.DueAt);
    }

    [Fact]
    public async Task Phase3_screen_configure_and_clear_windows_respect_approval()
    {
        var awareness = new FakeAwarenessControls(approved: false);
        awareness.WindowsList.Add(new CompanionAwarenessWindow("tok-1", "Editor", "Code"));
        using var session = new CardDeckSession(awareness: awareness);

        string? requestedTarget = null;
        session.HostNavigationRequested += target => requestedTarget = target;

        var blocked = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.ScreenConfigure, new { backgroundEnabled = true }),
            CancellationToken.None);
        Assert.False(blocked.Success);
        Assert.Equal("SCREEN_APPROVAL_REQUIRED", blocked.ErrorCode);
        Assert.Equal(CardDeckHostNavigationTargets.SettingsAwareness, requestedTarget);

        awareness.Approved = true;

        var configured = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.ScreenConfigure, new { activityContextEnabled = false, backgroundEnabled = true }),
            CancellationToken.None);
        Assert.True(configured.Success);
        var screenDetail = session.ReadSnapshot().Cards.Single(c => c.Id == "screen").ScreenDetail!;
        Assert.False(screenDetail.ActivityContextEnabled);
        Assert.True(screenDetail.BackgroundEnabled);
        Assert.Single(screenDetail.AllowedWindows!);

        var cleared = await session.HandleCommandAsync(Cmd(CardDeckCommands.ScreenClearWindows), CancellationToken.None);
        Assert.True(cleared.Success);
        Assert.Empty(session.ReadSnapshot().Cards.Single(c => c.Id == "screen").ScreenDetail!.AllowedWindows!);
    }

    [Fact]
    public async Task Phase3_fed_preview_snippet_prompt_and_topic_quick_send_guards()
    {
        var file = new FakeFileSelection();
        using var session = new CardDeckSession(fileSelection: file);

        session.PresentFedFile(new CardDeckFedFileRequest(
            @"C:\Repo\notes.md",
            false,
            "notes.md",
            "MD",
            "12 B",
            "First line snippet",
            "cobalt",
            null));
        var fedCard = session.ReadSnapshot().Cards[0];
        Assert.Equal("First line snippet", fedCard.FedDetail!.PreviewSnippet);

        var fedRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.FedAction, new { cardId = fedCard.Id, prompt = "总结文件重点" }),
            CancellationToken.None);
        Assert.True(fedRes.Success);
        Assert.Equal(@"C:\Repo\notes.md", file.ChosenPath);

        var blankTopic = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TopicQuickSend, new { text = "   " }),
            CancellationToken.None);
        Assert.False(blankTopic.Success);
        Assert.Equal("TOPIC_TEXT_INVALID", blankTopic.ErrorCode);

        var offlineTopic = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.TopicQuickSend, new { text = "你好" }),
            CancellationToken.None);
        Assert.False(offlineTopic.Success);
        Assert.Equal("TOPIC_MODEL_OFFLINE", offlineTopic.ErrorCode);
    }

    [Fact]
    public async Task Knock_ddl_reminders_respect_focus_dnd_and_complete_inline()
    {
        var now = DateTimeOffset.Parse("2026-11-20T09:00:00Z");
        var repo = new InMemoryTodoRepository();
        var todos = new TodoApplicationService(repo, new FixedTimeProvider(now));
        var focus = new FakeFocusSessionService();
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var presentation = new CompanionPresentation(runtime);

        using var session = new CardDeckSession(
            focus: focus,
            todos: todos,
            runtime: runtime,
            presentation: presentation,
            time: new FixedTimeProvider(now));

        // Start Focusing -> DND must prevent auto-opening the deck while still queuing the knock card
        focus.Start(FocusPreset.Create(25, 5, 1), TestRole.ServantId);
        var urgent = todos.Create("Submit report", null, TodoPriority.High, now.AddMinutes(15));

        var duringFocus = session.ReadSnapshot();
        Assert.Equal(CardDeckMode.IdlePeek, duringFocus.Mode);
        Assert.Equal(1, duringFocus.UnreadCount);
        var knockCard = Assert.Single(duringFocus.Cards.Where(c => c.Kind == CardKind.Knock));
        Assert.Equal("DDL 临近", knockCard.Pill);
        Assert.Equal("Submit report", knockCard.Title);

        // Stop focus -> subsequent knock card opens stack automatically
        focus.Stop();
        session.PresentKnock(new CardDeckKnockRequest(
            "manual-1",
            "敲门",
            "休息一下？",
            "已经忙了一阵子了",
            PrimaryActionLabel: "去聊聊",
            RespectDoNotDisturb: true));
        Assert.Equal(CardDeckMode.Stack, session.ReadSnapshot().Mode);
        Assert.Equal(ExpressionSemantic.WantsToTalk, presentation.Current?.Expression);

        // Clicking knock action on an inline-completable DDL todo completes it and removes the knock card
        var knockRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.KnockAction, new { cardId = knockCard.Id }),
            CancellationToken.None);
        Assert.True(knockRes.Success);
        Assert.Empty(todos.ListActive());
        Assert.DoesNotContain(session.ReadSnapshot().Cards, c => c.Id == knockCard.Id);
        Assert.Equal(ExpressionSemantic.Happy, presentation.Current?.Expression);
    }

    [Fact]
    public async Task Fed_text_and_url_create_cards_and_route_to_dialogue()
    {
        using var session = new CardDeckSession();
        var targets = new List<string>();
        session.HostNavigationRequested += target => targets.Add(target);

        session.PresentFedText("https://example.com/docs/guide");
        var urlCard = session.ReadSnapshot().Cards[0];
        Assert.Equal(CardKind.FedFile, urlCard.Kind);
        Assert.Equal("URL", urlCard.Pill);
        Assert.Equal("url", urlCard.FedDetail!.SourceKind);
        Assert.Equal("example.com", urlCard.Title);

        session.PresentFedText("First line of snippet\nSecond line of snippet");
        var textCard = session.ReadSnapshot().Cards[0];
        Assert.Equal(CardKind.FedFile, textCard.Kind);
        Assert.Equal("TEXT", textCard.Pill);
        Assert.Equal("text", textCard.FedDetail!.SourceKind);
        Assert.Equal("First line of snippet", textCard.Title);

        var actRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.FedAction, new { cardId = textCard.Id, prompt = "总结一下" }),
            CancellationToken.None);
        Assert.True(actRes.Success);
        Assert.Equal(CardDeckMode.IdlePeek, session.ReadSnapshot().Mode);
        Assert.Equal([CardDeckHostNavigationTargets.Dialogue], targets);
    }

    [Fact]
    public async Task Screen_list_and_allow_windows_bind_candidate_when_approved()
    {
        var awareness = new FakeAwarenessControls(approved: true);
        awareness.CandidateWindows.Add(new CompanionAwarenessWindow("cand-1", "Program.cs - Code", "Code"));
        using var session = new CardDeckSession(awareness: awareness);

        var listRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.ScreenListWindows), CancellationToken.None);
        Assert.True(listRes.Success);

        var allowRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.ScreenAllowWindow, new { token = "cand-1" }),
            CancellationToken.None);
        Assert.True(allowRes.Success);

        var bound = Assert.Single(session.ReadSnapshot().Cards.Single(c => c.Id == "screen").ScreenDetail!.AllowedWindows!);
        Assert.Equal("cand-1", bound.Token);
        Assert.Equal("Program.cs - Code", bound.Title);
    }

    [Fact]
    public void Knock_auto_fades_after_timeout_and_respects_external_fullscreen_dnd()
    {
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-11-20T09:00:00Z"));
        var runtime = new AppRuntime();
        runtime.SetActiveRole(TestRole);
        using var presentation = new CompanionPresentation(runtime);
        using var session = new CardDeckSession(
            runtime: runtime,
            presentation: presentation,
            time: clock);

        // External fullscreen DND prevents knock from popping open the stack while queuing the unread card
        session.SetExternalDoNotDisturb(true);
        session.PresentKnock(new CardDeckKnockRequest(
            "fullscreen-1",
            "敲门",
            "全屏免打扰测试",
            "稍后再看",
            RespectDoNotDisturb: true));
        Assert.Equal(CardDeckMode.IdlePeek, session.ReadSnapshot().Mode);
        Assert.Equal(1, session.ReadSnapshot().UnreadCount);

        // Clear external DND -> knock auto-opens the stack, then auto-fades back to IdlePeek after 8s if untouched
        session.SetExternalDoNotDisturb(false);
        session.PresentKnock(new CardDeckKnockRequest(
            "auto-fade-1",
            "敲门",
            "休息提醒",
            "8 秒未点自动退回卡角",
            RespectDoNotDisturb: true));
        Assert.Equal(CardDeckMode.Stack, session.ReadSnapshot().Mode);

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.False(session.EvaluateKnockAutoFade());
        Assert.Equal(CardDeckMode.Stack, session.ReadSnapshot().Mode);

        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.True(session.EvaluateKnockAutoFade());
        Assert.Equal(CardDeckMode.IdlePeek, session.ReadSnapshot().Mode);
        Assert.Equal(2, session.ReadSnapshot().UnreadCount);

        // Feed hover triggers WantsToTalk reaction with 3-second cooldown
        presentation.Apply(TestRole, ExpressionSemantic.Neutral);
        session.NotifyFeedHover(true);
        Assert.Equal(ExpressionSemantic.WantsToTalk, presentation.Current?.Expression);
        presentation.Apply(TestRole, ExpressionSemantic.Neutral);
        session.NotifyFeedHover(true);
        Assert.Equal(ExpressionSemantic.Neutral, presentation.Current?.Expression);
        clock.Advance(TimeSpan.FromSeconds(4));
        session.NotifyFeedHover(true);
        Assert.Equal(ExpressionSemantic.WantsToTalk, presentation.Current?.Expression);
    }

    [Fact]
    public async Task Clipboard_5s_prompt_and_in_memory_image_bytes_import_to_chat_image_selection()
    {
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-11-20T10:00:00Z"));
        var imageSel = new FakeImageSelection();
        var readerCallCount = 0;
        using var session = new CardDeckSession(
            time: clock,
            imageSelection: imageSel);

        session.RegisterClipboardImageReader(() =>
        {
            readerCallCount++;
            return new CardDeckFedImageBytesRequest(
                "剪贴板截图",
                [0x89, 0x50, 0x4E, 0x47],
                320,
                180,
                AccentToken: "cobalt",
                SourceBadge: "CLIP");
        });

        // Detection must NOT invoke the pixel reader until user explicitly accepts
        session.NotifyClipboardImageDetected();
        Assert.Equal(0, readerCallCount);
        Assert.True(session.ReadSnapshot().HasClipboardImagePrompt);

        // Expiry after 5 seconds clears the prompt without reading pixels
        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.True(session.EvaluateClipboardPromptExpiry());
        Assert.False(session.ReadSnapshot().HasClipboardImagePrompt);
        Assert.Equal(0, readerCallCount);

        // Re-detect and accept -> reads pixels once, deals CLIP card, and imports into IChatImageSelection on FedAction
        session.NotifyClipboardImageDetected();
        var acceptRes = await session.HandleCommandAsync(Cmd(CardDeckCommands.ClipboardAccept), CancellationToken.None);
        Assert.True(acceptRes.Success);
        Assert.Equal(1, readerCallCount);
        Assert.False(session.ReadSnapshot().HasClipboardImagePrompt);
        var clipCard = session.ReadSnapshot().Cards[0];
        Assert.Equal("CLIP", clipCard.Pill);
        Assert.Equal("image", clipCard.FedDetail!.SourceKind);

        var fedRes = await session.HandleCommandAsync(
            Cmd(CardDeckCommands.FedAction, new { cardId = clipCard.Id, prompt = "看看报错" }),
            CancellationToken.None);
        Assert.True(fedRes.Success);
        Assert.Equal("image/png", imageSel.ImportedMimeType);
    }

    private sealed class TextlessReader : IWindowTextReader
    {
        private static readonly WindowTextSnapshot Snapshot =
            new("Fixture window", "Fixture", "", DateTimeOffset.UtcNow, WindowTextReadStatus.NoReadableText);

        public string? CapturedToken { get; private set; }
        public IReadOnlyList<WindowTextCandidate> ListCandidates() => [new("fixture-token", "Fixture window", "Fixture")];
        public Task<WindowTextSnapshot> ReadAsync(string candidateToken, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot);
        public Task<WindowTextSnapshot> CaptureAsync(string candidateToken, CancellationToken cancellationToken)
        {
            CapturedToken = candidateToken;
            return Task.FromResult(Snapshot with { Status = WindowTextReadStatus.Visual, VisualPng = [1] });
        }
    }

    private sealed class FakeFileSelection : IChatFileSelection
    {
        public string? ChosenPath { get; private set; }
        public bool CanChoose => true;
        public string? Label => ChosenPath;
        public Task<ChatFileSelectionResult> AttachAsync(string trustedLocalPath, CancellationToken cancellationToken)
        {
            ChosenPath = trustedLocalPath;
            return Task.FromResult(new ChatFileSelectionResult(true));
        }
        public void Clear() => ChosenPath = null;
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
        public string? ImportedMimeType { get; private set; }
        public bool CanChoose => true;
        public string? Label => ChosenPath;
        public string Disclosure => "test";
        public event EventHandler? Changed { add { } remove { } }
        public Task<bool> ChooseAsync(Func<string?> nativePicker, CancellationToken token)
        {
            ChosenPath = nativePicker();
            return Task.FromResult(ChosenPath is not null);
        }
        public Task<bool> ImportAsync(byte[] bytes, string mimeType, CancellationToken token)
        {
            ImportedMimeType = mimeType;
            return Task.FromResult(bytes.Length > 0);
        }
        public void Clear() => ChosenPath = null;
    }

    private sealed class FakeWindowSelection : IChatWindowSelection
    {
        public bool DuplicateTitle { get; init; }
        public string? PreviewedToken { get; private set; }
        public bool Attached { get; private set; }
        public bool CanChoose => true;
        public bool IsReading => false;
        public WindowTextSnapshot? Current => null;
        public WindowTextSnapshot? Preview { get; private set; }
        public SelectedWindowContent? CurrentContent => null;
        public event EventHandler? Changed { add { } remove { } }
        public IReadOnlyList<WindowTextCandidate> ListCandidates() =>
            DuplicateTitle
                ? [new("tok-code", "Program.cs - Code", "Code"), new("tok-exact", "Program.cs - Code", "Code")]
                : [new("tok-code", "Program.cs - Code", "Code")];
        public WindowTextCandidate? IdentifyWindow(nint trustedHandle) =>
            trustedHandle == 42 ? new("tok-exact", "Program.cs - Code", "Code") : null;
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
        private DateTimeOffset _now = now;
        public void Advance(TimeSpan delta) => _now += delta;
        public override DateTimeOffset GetUtcNow() => _now;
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
        public List<CompanionAwarenessWindow> WindowsList { get; } = [];
        public List<CompanionAwarenessWindow> CandidateWindows { get; } = [];

        public CompanionAwarenessStatus GetStatus() => new(
            "ctx-1",
            _revision,
            Available: true,
            ModelRecipient: "test-model",
            ModelApprovalCurrent: Approved,
            Options: _options,
            RequestsUsed: 0,
            Windows: WindowsList.ToArray(),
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
            ValueTask.FromResult<IReadOnlyList<CompanionAwarenessWindow>>(
                (CandidateWindows.Count > 0 ? CandidateWindows : WindowsList).ToArray());

        public ValueTask<CompanionAwarenessStatus> AllowWindowAsync(
            string contextToken,
            long expectedRevision,
            string candidateToken,
            CancellationToken token)
        {
            var match = (CandidateWindows.Count > 0 ? CandidateWindows : WindowsList)
                .FirstOrDefault(w => w.Token == candidateToken)
                ?? throw new InvalidOperationException("AWARENESS_STALE_OR_UNAVAILABLE");
            WindowsList.Clear();
            WindowsList.Add(match);
            _revision++;
            return ValueTask.FromResult(GetStatus());
        }

        public ValueTask<CompanionAwarenessStatus> ClearWindowsAsync(
            string contextToken,
            long expectedRevision,
            CancellationToken token)
        {
            WindowsList.Clear();
            _revision++;
            return ValueTask.FromResult(GetStatus());
        }
    }
}
