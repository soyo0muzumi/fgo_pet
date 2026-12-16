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
    StagePerformanceRoutes performance, ICompanionSignalSource focusSignals, AppRuntime runtime) : IDisposable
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

    private static bool Blocked(StageInterruptibility state) =>
        state.Muted || state.FullScreen || state.FocusRunning || state.QuietHours || state.SensorUnavailable;
    internal StageProactiveProposal? Bubble { get; private set; }

    internal void Attach(CompanionStageBridge value)
    {
        bridge = value;
        focusSignals.Signal += OnFocusSignal;
    }

    public void Dispose() => focusSignals.Signal -= OnFocusSignal;

    internal async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken token)
    {
        StageProactiveProposal? proposal;
        try { proposal = request.Payload.Deserialize<StageProactiveProposal>(Json); }
        catch (JsonException) { proposal = null; }
        if (proposal is null || !ValidId(proposal.ProactiveId) || !ValidId(proposal.RoleId) ||
            proposal.TtlSeconds is < 1 or > 86400 || string.IsNullOrWhiteSpace(proposal.Text) || proposal.Text.Length > 4000 ||
            (proposal.TopicRefId is { } topic && !ValidId(topic)))
            return StageRpcResult.Failure(400, "INVALID_REQUEST", "Invalid proactive proposal.");
        return await dispatcher.InvokeAsync(() =>
        {
            var snapshot = bridge.GetViewState();
            Reconcile(snapshot.RoleId);
            if (proposal.RoleId != snapshot.RoleId)
                return StageRpcResult.Failure(409, "ROLE_SWITCH_BLOCKED", "The companion has changed.");
            if (snapshot.Profile.ProactivePreferences.Mode == "off")
                return StageRpcResult.Failure(403, "CAPABILITY_NOT_SUPPORTED", "Proactive reminders are disabled.");
            var desktop = Interruptibility(snapshot.Profile);
            if (PersonalDesktop.Enabled && Blocked(desktop))
                return StageRpcResult.Success(new { outcome = "expired" });
            var result = gate.Propose(proposal, desktop);
            if (ReferenceEquals(result.Cue, proposal)) cueStarted = clock.GetUtcNow();
            if (ReferenceEquals(result.Cue, proposal) || ReferenceEquals(result.Deliver, proposal))
                pendingRequest = request;
            Apply(result);
            var ack = result.Acknowledgements.Last(x => x.ProactiveId == proposal.ProactiveId);
            return StageRpcResult.Success(new { outcome = ack.Outcome });
        }, DispatcherPriority.Normal, token);
    }

    internal bool QuietForMotion { get; private set; }
    private DateTimeOffset nextMotionCheck;

    internal void Tick()
    {
        var sample = ReadActivity();
        if (PersonalDesktop.Enabled && clock.GetUtcNow() >= nextMotionCheck)
        {
            nextMotionCheck = clock.GetUtcNow().AddSeconds(1);
            var profile = bridge.GetViewState().Profile;
            var context = Interruptibility(profile, sample);
            QuietForMotion = context.Muted || context.QuietHours || profile.ProactivePreferences.Mode == "off";
        }
        if (sample is { Available: true, RecentInput: true }) firstActiveAt ??= clock.GetUtcNow();
        if (!bridge.IsConnected && pendingRequest is null && Bubble is null)
        {
            idleResumeHigh = idleResumePending = false;
            return;
        }
        bool resumed = idleResumePending;
        idleResumePending = false;
        var local = clock.GetLocalNow();
        var localDay = DateOnly.FromDateTime(local.DateTime);
        var window = PersonalDesktop.Enabled && bridge.IsConnected && local.Hour is 12 or 18 &&
            lastWindow != (localDay, local.Hour) && sample is { Available: true, RecentInput: true } &&
            firstActiveAt is { } active && clock.GetUtcNow() >= active.AddSeconds(75);
        var morning = bridge.IsConnected && lastMorningPulse != localDay && firstActiveAt is { } started &&
            clock.GetUtcNow() >= started.AddSeconds(75) && sample is { Available: true, RecentInput: true };
        if (!morning && !window && !resumed && pendingRequest is null && Bubble is null) return;
        var state = bridge.GetViewState();
        Reconcile(state.RoleId);
        var desktop = Interruptibility(state.Profile, sample);
        if (PersonalDesktop.Enabled && (Blocked(desktop) || state.Profile.ProactivePreferences.Mode == "off"))
        {
            if (cue is not null)
            {
                bridge.TryPublishProactive("ambient.proactive_ack", new StageProactiveAcknowledgement(cue.ProactiveId, "expired"));
                gate = new(clock, TimeSpan.FromMinutes(1));
                cue = null;
                pendingRequest = null;
                performance.SetCue(null);
            }
            if (Bubble is not null) performance.StopSpeech();
            Bubble = null;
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
        if (resumed && (!PersonalDesktop.Enabled || (!window && !morning))) PublishPulse(state, "idle_resumed", desktop, new { });
        if (Bubble is not null && (desktop is { FullScreen: true } or { FocusRunning: true } or { Muted: true } or
            { QuietHours: true } or { SensorUnavailable: true }))
        {
            Bubble = null;
            performance.StopSpeech();
        }
        if (Bubble is not null && clock.GetUtcNow() >= bubbleExpires)
            TakeBubble(Bubble.ProactiveId, PersonalDesktop.Enabled);
        if (PersonalDesktop.Enabled && cue is not null && clock.GetUtcNow() >= cueStarted.AddSeconds(30))
            performance.SetCue(null);
        if (cue is not null)
        {
            var result = gate.Evaluate(desktop);
            if (!PersonalDesktop.Enabled || result.Cue is null) Apply(result);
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

    internal StageProactiveProposal? TakeBubble(string? id, bool dismissed)
    {
        if (Bubble is not { } bubble || bubble.ProactiveId != id) return null;
        Bubble = null;
        if (dismissed && gate.Dismiss(bubble.ProactiveId) is { } ack)
            bridge.TryPublishProactive("ambient.proactive_ack", ack);
        return bubble;
    }

    private void Reconcile(string roleId)
    {
        if (role == roleId && pendingRequest?.Channel?.IsConnected != false) return;
        role = roleId;
        gate = new(clock, TimeSpan.FromMinutes(1));
        cue = Bubble = null;
        pendingRequest = null;
        performance.SetCue(null);
    }

    private void Apply(StageProactiveTransition transition)
    {
        cue = transition.Cue;
        performance.SetCue(cue is null ? null : "pending_cue");
        foreach (var ack in transition.Acknowledgements)
            bridge.TryPublishProactive("ambient.proactive_ack", ack);
        if (transition.Deliver is not { } deliver)
        {
            if (cue is null) pendingRequest = null;
            return;
        }
        var request = pendingRequest;
        pendingRequest = null;
        if (preferences.Current.ProactiveRemind == "silent")
        {
            Bubble = null;
            bridge.RecordSilentProactive(deliver.RoleId, deliver.ProactiveId, deliver.Text);
            return;
        }
        Bubble = deliver;
        bubbleExpires = clock.GetUtcNow().AddSeconds(PersonalDesktop.Enabled
            ? Math.Min(30, deliver.TtlSeconds) : deliver.TtlSeconds);
        if (request is null) return;
        var payload = JsonSerializer.SerializeToElement(new
        {
            correlationId = deliver.ProactiveId, roleId = deliver.RoleId, actionId = "greet_proactive",
            emotion = deliver.Emotion,
            speech = preferences.Current.VoiceEnabled && request.Payload.TryGetProperty("speech", out var speech)
                ? speech : (JsonElement?)null,
        }, Json);
        _ = PresentAsync(request with { Action = "stage.perform", Payload = payload });
    }

    private async Task PresentAsync(StageRpcRequest request)
    {
        try { await performance.ExecuteAsync(request, CancellationToken.None); }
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
        if (value) Bubble = null;
    }

    internal bool RecentlyUsedDesktop => activity is { Available: true, RecentInput: true };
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
        var paused = PersonalDesktop.Enabled && (prefs.RoutinePaused || prefs.InvitationLimit == 0);
        if (PersonalDesktop.Enabled && !profile.ProactivePreferences.QuietHoursLocal.Any()) quiet = DefaultQuiet(local);
        return new(desktop.SuppressNotifications, focus.Current.Status == FocusStatus.Focusing,
            paused || privacyHidden || speechSettings.Load().Connection.DoNotDisturb, desktop.RecentInput, quiet, !desktop.Available);
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':');
}
