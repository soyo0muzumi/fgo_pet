using System.Globalization;
using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Focus;
using FgoPet.App.Runtime;
using FgoPet.Core.Focus;
using FgoPet.Extensibility;
using FgoPet.Kernel.Companion;
using FgoPet.Plugin.DesktopContext;
using FgoPet.Speech.Settings;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed class StageProactiveRoutes(Dispatcher dispatcher, TimeProvider clock, Func<DesktopActivity> sampleDesktop,
    IFocusSessionService focus, ISpeechSettingsStore speechSettings, StageR4PreferenceStore preferences,
    StagePerformanceRoutes performance, ICompanionSignalSource focusSignals, AppRuntime runtime, StageRolePackData pack,
    bool personalMode) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private ProactiveGateCoordinator gate = new(clock, TimeSpan.FromMinutes(1));
    private CompanionStageBridge bridge = null!;
    private string? role;
    private StageRpcRequest? pendingRequest;
    private StageProactiveProposal? cue;
    private DateTimeOffset bubbleExpires;
    private bool idleResumeHigh;
    private bool idleResumePending;
    private bool privacyHidden;
    private DesktopActivity? activity;
    private DateTimeOffset? firstActiveAt;
    private DateOnly? lastMorningPulse;
    private (DateOnly Day, int Hour)? lastWindow;
    private DateTimeOffset cueStarted;

    internal static bool DefaultQuiet(TimeOnly local) => local >= new TimeOnly(23, 30) || local.Hour < 8;

    // The small bubble previews the final question. ReceiveBubble opens the original proposal.
    internal static string? BubblePreview(StageProactiveProposal? proposal, bool personal)
    {
        if (!personal || proposal?.TopicRefId is null) return proposal?.Text;
        var text = proposal.Text;
        var boundary = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (boundary <= 0) return text;
        var question = text[(boundary + 2)..];
        return question.Length is > 1 and <= 40 && question.EndsWith('？') && !question.Contains('\n')
            ? question : text;
    }

    private static bool Blocked(StageInterruptibility state) =>
        state.Muted || state.FullScreen || state.FocusRunning || state.QuietHours || state.SensorUnavailable;
    private StageProactiveProposal? activeBubble;
    private readonly PersonalInvitationPlayback presentation = new();
    internal string? BubbleTicket => Bubble is null ? null : presentation.Ticket;
    internal Action<string, string>? TracePresentation { get; set; }
    internal bool HasNarration { get; private set; }
    internal bool RequestArrivalVoice { get; private set; }
    internal bool CanCall => !HasNarration && (!personalMode || presentation.Held);
    internal Func<bool>? TransferBusy { get; set; }
    private PersonalActivityOwner bubbleOwner, gateOwner;
    // Tick owns expiry and acknowledgements. A faster animation tick must not restore a stale invitation.
    internal StageProactiveProposal? Bubble => personalMode && activeBubble is { } current &&
        (clock.GetUtcNow() >= bubbleExpires || !bubbleOwner.Matches(runtime.ActiveRole, bridge.ConnectedAdapter) ||
         current.RoleId != runtime.ActiveRole?.PackageId) ? null : activeBubble;

    private void Trace(string phase)
    {
        if (presentation.Ticket is { } ticket) TracePresentation?.Invoke(ticket, phase);
    }

    private StageProactiveAcknowledgement Project(StageProactiveAcknowledgement ack) =>
        personalMode ? presentation.Project(ack) : ack;

    internal bool ConfirmPresentation(string ticket, string phase, bool holding)
    {
        if (!personalMode || presentation.Ticket != ticket) return false;
        Tick();
        if (Bubble is not { } bubble || !presentation.Observe(ticket, phase, holding)) return false;
        Trace(phase);
        if (phase == "visible" && !bridge.TryPublishProactive("ambient.proactive_ack",
                new StageProactiveAcknowledgement(bubble.ProactiveId, "spoken")))
            Trace("delivery_unavailable");
        return true;
    }

    private void ClearBubble(string phase = "interrupted")
    {
        Trace(phase);
        if (presentation.End() is { } unseen && bubbleOwner.Matches(runtime.ActiveRole, bridge.ConnectedAdapter))
            bridge.TryPublishProactive("ambient.proactive_ack", unseen);
        if (activeBubble is not null) performance.EndInvitation(stopNarration: personalMode && phase != "opened");
        activeBubble = null;
        RequestArrivalVoice = false;
        HasNarration = false;
        bubbleOwner = default;
    }

    internal void Attach(CompanionStageBridge value)
    {
        bridge = value;
        focusSignals.Signal += OnFocusSignal;
    }

    public void Dispose() => focusSignals.Signal -= OnFocusSignal;
    internal event Action<CompanionSignal> LocalFocusSignal
    {
        add => focusSignals.Signal += value;
        remove => focusSignals.Signal -= value;
    }

    internal async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken token)
    {
        StageProactiveProposal? proposal;
        try { proposal = request.Payload.Deserialize<StageProactiveProposal>(Json); }
        catch (JsonException) { proposal = null; }
        if (proposal is null || !ValidId(proposal.ProactiveId) || !ValidId(proposal.RoleId) ||
            proposal.TtlSeconds is < 1 or > 86400 || string.IsNullOrWhiteSpace(proposal.Text) || proposal.Text.Length > 4000 ||
            (proposal.TopicRefId is { } topic && !ValidId(topic)))
            return StageRpcResult.Failure(400, "INVALID_REQUEST", "Invalid proactive proposal.");
        if (request.Payload.TryGetProperty("dialogueVoice", out _) &&
            (!personalMode || !PersonalDialogueVoice.ValidRequest(request.Payload, invitation: true) ||
             request.Adapter is not { AdapterId: "hermes-mash", HarnessKind: "hermes", Tier: StageAdapterTier.L3,
                 Capabilities.StageControl: true } ||
             proposal is not { RoleId: "official.mash.paladin", TopicRefId: not null,
                 Emotion: "happy" or "shy" or "serious" or "surprised" or "sleepy" }))
            return StageRpcResult.Failure(400, "INVALID_REQUEST", "Invalid invitation voice.");
        return await dispatcher.InvokeAsync(() =>
        {
            var snapshot = bridge.GetViewState();
            Reconcile(snapshot.RoleId);
            if (proposal.RoleId != snapshot.RoleId || personalMode &&
                !ReferenceEquals(request.Adapter, bridge.ConnectedAdapter))
                return StageRpcResult.Failure(409, "ROLE_SWITCH_BLOCKED", "The companion has changed.");
            if (snapshot.Profile.ProactivePreferences.Mode == "off")
                return StageRpcResult.Failure(403, "CAPABILITY_NOT_SUPPORTED", "Proactive reminders are disabled.");
            var desktop = Interruptibility(snapshot.Profile);
            if (personalMode && (Blocked(desktop) || TransferBusy?.Invoke() == true))
                return StageRpcResult.Success(new { outcome = "expired" });
            var result = gate.Propose(proposal, desktop);
            if (ReferenceEquals(result.Cue, proposal)) cueStarted = clock.GetUtcNow();
            if (ReferenceEquals(result.Cue, proposal) || ReferenceEquals(result.Deliver, proposal))
                pendingRequest = request;
            Apply(result);
            var ack = result.Acknowledgements.Last(x => x.ProactiveId == proposal.ProactiveId);
            return StageRpcResult.Success(new { outcome = Project(ack).Outcome });
        }, DispatcherPriority.Normal, token);
    }

    internal bool QuietForMotion { get; private set; }
    internal bool QuietForVoice { get; private set; }
    private DateTimeOffset nextMotionCheck;

    internal void Tick()
    {
        var sample = ReadActivity();
        if ((personalMode || preferences.Current.InteractionVoiceEnabled) && clock.GetUtcNow() >= nextMotionCheck)
        {
            nextMotionCheck = clock.GetUtcNow().AddSeconds(1);
            var profile = bridge.GetViewState().Profile;
            var context = Interruptibility(profile, sample);
            QuietForVoice = context.QuietHours || privacyHidden || speechSettings.Load().Connection.DoNotDisturb;
            if (personalMode)
                QuietForMotion = context.Muted || context.QuietHours || profile.ProactivePreferences.Mode == "off";
        }
        if (sample is { Available: true, RecentInput: true }) firstActiveAt ??= clock.GetUtcNow();
        if (!bridge.IsConnected && pendingRequest is null && activeBubble is null)
        {
            idleResumeHigh = idleResumePending = false;
            return;
        }
        bool resumed = idleResumePending;
        idleResumePending = false;
        var local = clock.GetLocalNow();
        var localDay = DateOnly.FromDateTime(local.DateTime);
        var window = personalMode && bridge.IsConnected && local.Hour is 12 or 18 &&
            lastWindow != (localDay, local.Hour) && sample is { Available: true, RecentInput: true } &&
            firstActiveAt is { } active && clock.GetUtcNow() >= active.AddSeconds(75);
        var morning = bridge.IsConnected && lastMorningPulse != localDay && firstActiveAt is { } started &&
            clock.GetUtcNow() >= started.AddSeconds(75) && sample is { Available: true, RecentInput: true };
        if (!morning && !window && !resumed && pendingRequest is null && activeBubble is null) return;
        var state = bridge.GetViewState();
        Reconcile(state.RoleId);
        var desktop = Interruptibility(state.Profile, sample);
        if (personalMode && (Blocked(desktop) || TransferBusy?.Invoke() == true ||
            state.Profile.ProactivePreferences.Mode == "off"))
        {
            if (cue is not null)
            {
                bridge.TryPublishProactive("ambient.proactive_ack", new StageProactiveAcknowledgement(cue.ProactiveId, "expired"));
                gate = new(clock, TimeSpan.FromMinutes(1));
                cue = null;
                pendingRequest = null;
                performance.SetCue(null);
            }
            if (activeBubble is not null) performance.StopSpeech();
            ClearBubble();
            return;
        }
        if (window)
        {
            lastWindow = (localDay, local.Hour);
            lastMorningPulse = localDay;
            PublishPulse(state, "idle_resumed", desktop, new { opportunity = local.Hour == 12 ? "lunch" : "evening" });
        }
        else if (morning && desktop is { FullScreen: false, FocusRunning: false, Muted: false, QuietHours: false })
        {
            lastMorningPulse = localDay;
            PublishPulse(state, "day_started", desktop, new { });
        }
        if (resumed && (!personalMode || (!window && !morning))) PublishPulse(state, "idle_resumed", desktop, new { });
        if (activeBubble is not null && (desktop is { FullScreen: true } or { FocusRunning: true } or { Muted: true } or
            { QuietHours: true } or { SensorUnavailable: true }))
        {
            ClearBubble();
            performance.StopSpeech();
        }
        if (activeBubble is { } expired && clock.GetUtcNow() >= bubbleExpires)
            TakeBubble(expired.ProactiveId, personalMode, timedOut: true);
        if (personalMode && cue is not null && clock.GetUtcNow() >= cueStarted.AddSeconds(30))
            performance.SetCue(null);
        if (cue is not null)
        {
            var result = gate.Evaluate(desktop);
            if (!personalMode || result.Cue is null) Apply(result);
        }
    }

    internal bool ClickCue()
    {
        if (cue is null) return false;
        var state = bridge.GetViewState();
        Reconcile(state.RoleId);
        if (cue is null) return false;
        var dnd = Interruptibility(state.Profile);
        PublishPulse(state, "cue_clicked", dnd, new { });
        Apply(gate.Evaluate(dnd, clicked: true));
        return true;
    }

    internal StageProactiveProposal? TakeBubble(string? id, bool dismissed, bool timedOut = false)
    {
        if ((dismissed ? activeBubble : Bubble) is not { } bubble || bubble.ProactiveId != id) return null;
        var shown = !personalMode || presentation.Shown;
        ClearBubble(timedOut ? "timeout" : dismissed ? "dismissed" : "opened");
        if (dismissed && shown && gate.Dismiss(bubble.ProactiveId) is { } ack)
            bridge.TryPublishProactive("ambient.proactive_ack", ack);
        return bubble;
    }

    private void Reconcile(string roleId)
    {
        if (role == roleId && pendingRequest?.Channel?.IsConnected != false &&
            (!personalMode || gateOwner.Matches(runtime.ActiveRole, bridge.ConnectedAdapter))) return;
        role = roleId;
        if (personalMode) gateOwner = new(runtime.ActiveRole, bridge.ConnectedAdapter);
        gate = new(clock, TimeSpan.FromMinutes(1));
        cue = null;
        ClearBubble("stale");
        presentation.Reset();
        pendingRequest = null;
        performance.SetCue(null);
    }

    private void Apply(StageProactiveTransition transition)
    {
        cue = transition.Cue;
        performance.SetCue(cue is null ? null : "pending_cue");
        var silent = preferences.Current.ProactiveRemind == "silent";
        if (transition.Deliver is { } next)
        {
            ClearBubble("superseded");
            if (personalMode)
            {
                presentation.Begin(next);
                Trace(silent ? "journal_only" : "pending");
                if (silent) presentation.End();
            }
        }
        foreach (var ack in transition.Acknowledgements)
            bridge.TryPublishProactive("ambient.proactive_ack", Project(ack));
        if (transition.Deliver is not { } deliver)
        {
            if (cue is null) pendingRequest = null;
            return;
        }
        var request = pendingRequest;
        pendingRequest = null;
        if (silent)
        {
            bridge.RecordSilentProactive(deliver.RoleId, deliver.ProactiveId, deliver.Text);
            return;
        }
        activeBubble = deliver;
        RequestArrivalVoice = request is not null && request.Payload.TryGetProperty("dialogueVoice", out _) &&
            request.Payload.TryGetProperty("proactiveId", out var id) && id.ValueKind == JsonValueKind.String &&
            id.GetString() == deliver.ProactiveId;
        HasNarration = preferences.Current.VoiceEnabled && request is not null &&
            request.Payload.TryGetProperty("speech", out var narration) && narration.ValueKind == JsonValueKind.Object;
        bubbleOwner = new(runtime.ActiveRole, request?.Adapter);
        bubbleExpires = clock.GetUtcNow().AddSeconds(personalMode
            ? Math.Min(30, deliver.TtlSeconds) : deliver.TtlSeconds);
        if (request is null) return;
        var payload = JsonSerializer.SerializeToElement(new
        {
            correlationId = deliver.ProactiveId, roleId = deliver.RoleId,
            actionId = personalMode && deliver.TopicRefId is not null && deliver.Emotion is not null
                ? StageLetterOffer.Gesture(deliver) : "greet_proactive",
            emotion = deliver.Emotion,
            speech = preferences.Current.VoiceEnabled && request.Payload.TryGetProperty("speech", out var speech)
                ? speech : (JsonElement?)null,
        }, Json);
        _ = PresentAsync(request with { Action = "stage.perform", Payload = payload }, deliver);
    }

    private async Task PresentAsync(StageRpcRequest request, StageProactiveProposal deliver)
    {
        try
        {
            await performance.ExecuteAsync(request, CancellationToken.None,
                personalMode || pack.HasLetterMotions(runtime.ActiveRole)
                    ? () => ReferenceEquals(Bubble, deliver) : null);
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or JsonException) { }
    }

    private void OnFocusSignal(CompanionSignal signal)
    {
        if (!bridge.IsConnected || signal.RoleId != runtime.ActiveRole?.ServantId ||
            signal.Kind is not (CompanionSignalKind.PhaseCompleted or CompanionSignalKind.ActivityCompleted) ||
            signal.Phase != CompanionActivityPhase.Work || signal.ElapsedSeconds < 60) return;
        var state = bridge.GetViewState();
        PublishPulse(state, "focus_done", Interruptibility(state.Profile),
            new { focusMinutesCompleted = signal.ElapsedSeconds / 60 });
    }

    private void PublishPulse(CompanionStageViewState state, string trigger, StageInterruptibility dnd, object context)
    {
        if (state.Profile.ProactivePreferences.Mode == "off") return;
        bridge.TryPublishProactive("ambient.pulse", new
        {
            pulseId = $"pls_{Guid.NewGuid():N}", roleId = state.RoleId, trigger,
            dnd = new { active = dnd.FullScreen || dnd.FocusRunning || dnd.Muted || dnd.QuietHours || dnd.SensorUnavailable },
            context,
        });
    }

    internal bool IsTipsSuppressed()
    {
        var sample = sampleDesktop();
        return focus.Current.Status == FocusStatus.Focusing || (sample.Available && sample.SuppressNotifications);
    }

    internal void SetPrivacyHidden(bool value)
    {
        privacyHidden = value;
        if (value) ClearBubble();
    }

    internal bool RecentlyUsedDesktop => activity is { Available: true, RecentInput: true };
    internal bool ActivityAvailable => activity is { Available: true };
    internal bool FullScreen => activity is { Available: true, SuppressNotifications: true };
    internal bool JustResumed => activity is { Available: true, IdleResumed: true };

    private DesktopActivity ReadActivity()
    {
        var sample = sampleDesktop();
        activity = sample;
        idleResumePending |= sample.Available && sample.IdleResumed && !idleResumeHigh;
        idleResumeHigh = sample.Available && sample.IdleResumed;
        return sample;
    }

    private StageInterruptibility Interruptibility(CompanionRelationshipProfileV1 profile, DesktopActivity? sample = null)
    {
        var desktop = sample ?? ReadActivity();
        var local = TimeOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var quiet = profile.ProactivePreferences.QuietHoursLocal.Any(period =>
        {
            var fields = period.Split('-', 2);
            return fields.Length == 2 &&
                TimeOnly.TryParseExact(fields[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
                TimeOnly.TryParseExact(fields[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) &&
                (start < end ? local >= start && local < end : local >= start || local < end);
        });
        var prefs = preferences.Current;
        var paused = personalMode && (prefs.RoutinePaused || prefs.InvitationLimit == 0);
        if (personalMode && !profile.ProactivePreferences.QuietHoursLocal.Any()) quiet = DefaultQuiet(local);
        return new(desktop.SuppressNotifications, focus.Current.Status == FocusStatus.Focusing,
            paused || privacyHidden || speechSettings.Load().Connection.DoNotDisturb, desktop.RecentInput, quiet, !desktop.Available);
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':');
}
