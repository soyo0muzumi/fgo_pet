using System.Collections.Concurrent;
using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Runtime;
using FgoPet.App.Speech;
using FgoPet.Core.Portraits;
using FgoPet.Core.Speech;
using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Lifecycle;
using FgoPet.Kernel.Presentation;
using FgoPet.Speech.Settings;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed class StagePerformanceRoutes : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly AppRuntime runtime;
    private readonly Dispatcher dispatcher;
    private readonly CompanionPresentation presentation;
    private readonly ISpeechSettingsStore settings;
    private readonly ProcessLifetime lifetime;
    private readonly StageAnimationCoordinator animation;
    private readonly StageAudioCache cache;
    private readonly StageAudioMouthPlayer player;
    private readonly Func<bool> voiceEnabled;
    private readonly StageVoiceGate? voiceGate;
    private readonly ConcurrentDictionary<string, Playback> speaking = new(StringComparer.Ordinal);
    private bool privacyHidden;
    private StagePerformanceIntent? invitation;
    private Playback? activeSpeech;
    private StagePerformanceIntent? narrated;
    internal bool HasNarration(StagePerformanceIntent? intent) =>
        intent is not null && (ReferenceEquals(intent, narrated) || ReferenceEquals(intent, invitation));

    internal StagePerformanceRoutes(AppRuntime runtime, Dispatcher dispatcher, CompanionPresentation presentation,
        ISpeechSettingsStore settings, ProcessLifetime lifetime,
        StageAnimationCoordinator animation, StageAudioCache cache, StageAudioMouthPlayer player, Func<bool> voiceEnabled,
        StageVoiceGate? voiceGate = null)
    {
        this.runtime = runtime;
        this.dispatcher = dispatcher;
        this.presentation = presentation;
        this.settings = settings;
        this.lifetime = lifetime;
        this.animation = animation;
        Expressions = new(animation);
        this.cache = cache;
        this.player = player;
        this.voiceEnabled = voiceEnabled;
        this.voiceGate = voiceGate;
        player.Interrupted += OnSpeechInterrupted;
        runtime.ActiveRoleChanged += OnRoleChanged;
    }

    internal event Action<object>? SpeechInterrupted;
    internal PersonalExpressionPlayback Expressions { get; }
    internal Func<StageRpcRequest, StagePerformanceIntent, CancellationToken, Task<PersonalExpressionResult>>? Express { get; set; }
    internal StageAnimationSnapshot Snapshot => animation.Snapshot;
    internal void LocalAction(string? action) => animation.SetLocalAction(action);
    internal void AcknowledgeGreeting()
    {
        if (animation.Snapshot.Intent is { ActionId: "greet_proactive" } wave)
            animation.CancelPerformance(wave);
        LocalAction("greet_ack");
    }
    internal void SetPrivacyHidden(bool value)
    {
        privacyHidden = value;
        if (value)
        {
            Expressions.Stop("unavailable");
            StopSpeech();
        }
    }
    internal void SetHoldingLetter(bool value) => animation.SetHoldingLetter(value);
    internal void StopSpeech(StageSpeechInterruption reason = StageSpeechInterruption.UserStop)
    {
        animation.SetMouthLevel(null);
        player.Interrupt(reason);
    }
    internal void SetCue(string? cue) => animation.SetCue(cue);
    internal void EndInvitation(bool stopNarration = true)
    {
        if (invitation is not { } previous) return;
        invitation = null;
        animation.CancelPerformance(previous);
        if (stopNarration && ReferenceEquals(activeSpeech?.Owner, previous)) StopSpeech();
    }
    internal void Physical(string? action)
    {
        animation.SetPhysicalInteraction(action);
        if (action == "dragged") StopSpeech();
    }

    internal async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken token,
        Func<bool>? invitationActive = null)
    {
        var payload = request.Payload;
        var intent = payload.Deserialize<StagePerformanceIntent>(Json);
        var roleId = Text(payload, "roleId");
        var correlationId = Text(payload, "correlationId");
        if (intent is null || !StageAnimationCoordinator.IsSupported(intent) ||
            payload.TryGetProperty("dialogueVoice", out _) &&
                (!payload.TryGetProperty("expressionRun", out _) || !PersonalDialogueVoice.ValidRequest(payload, invitation: false)) ||
            !ValidId(roleId) || !ValidId(correlationId))
            return StageRpcResult.Failure(400, "INVALID_REQUEST", "A valid role and semantic performance intent are required.");
        if (runtime.ActiveRole?.PackageId != roleId)
            return StageRpcResult.Failure(409, "ROLE_SWITCH_BLOCKED", "The requested companion is not active.");

        // Only personal, turn-bound calls wait for a draw. Legacy performances and speech retain
        // their immediate acknowledgement. Never wait synchronously on the UI dispatcher.
        if (payload.TryGetProperty("expressionRun", out _) || payload.TryGetProperty("expressionLetter", out _))
        {
            if (!ValidId(Text(payload, "expressionRun")) || !ValidId(Text(payload, "expressionLetter")) ||
                intent.LookAt is not null || intent.Posture is not null || payload.TryGetProperty("speech", out _))
                return StageRpcResult.Failure(400, "INVALID_REQUEST", "Invalid turn expression.");
            var response = await dispatcher.InvokeAsync(() =>
            {
                if (lifetime.IsStopping || privacyHidden || runtime.ActiveRole?.PackageId != roleId || Express is not { } express)
                    return Task.FromResult(PersonalExpressionResult.Reject("unavailable"));
                return express(request, intent, token);
            }, DispatcherPriority.Normal, token).Task.Unwrap();
            return StageRpcResult.Success(response);
        }

        StageCachedAudio? cached = null;
        SpeechAudioSpec? speech = null;
        var audioFailure = false;
        if (payload.TryGetProperty("speech", out var audio) && audio.ValueKind != JsonValueKind.Null)
        {
            if (request.Adapter.Capabilities.Voice?.Tts != true)
                return StageRpcResult.Failure(403, "CAPABILITY_NOT_SUPPORTED", "The adapter has not enabled audio playback.");
            try { speech = audio.Deserialize<SpeechAudioSpec>(Json); }
            catch (JsonException) { }
            cached = speech is null ? null : cache.Open(speech);
            audioFailure = cached is null;
        }

        try
        {
            return await dispatcher.InvokeAsync(() =>
            {
                if (lifetime.IsStopping)
                    return StageRpcResult.Failure(503, "STAGE_OFFLINE", "The stage is shutting down.");
                if (runtime.ActiveRole is not { } active || active.PackageId != roleId)
                    return StageRpcResult.Failure(409, "ROLE_SWITCH_BLOCKED", "The requested companion is not active.");
                if (invitationActive?.Invoke() == false || !animation.TryPerform(intent))
                    return StageRpcResult.Success(new { accepted = false });
                if (invitationActive is not null) invitation = intent;
                narrated = speech is not null || audioFailure ? intent : null;
                if (ExpressionSemanticKeys.TryParseKey(intent.Emotion, out var expression))
                    presentation.Apply(active, expression);
                var playback = settings.Load().Connection;
                if (cached is { } prepared && speech is { } spec && !privacyHidden && !playback.DoNotDisturb && voiceEnabled())
                {
                    var current = new Playback(active.PackageId, intent, new(TaskCreationOptions.RunContinuationsAsynchronously));
                    if (speaking.TryAdd(spec.SpeechId, current))
                    {
                        cached = null;
                        activeSpeech = current;
                        _ = PlayAsync(spec.SpeechId, prepared, playback.Volume, current);
                    }
                }
                return audioFailure
                    ? StageRpcResult.Failure(400, "AUDIO_FORMAT_UNSUPPORTED", "Audio was not played.")
                    : StageRpcResult.Success(new { accepted = true });
            }, DispatcherPriority.Normal, token);
        }
        finally { cached?.Dispose(); }
    }

    private async Task PlayAsync(string speechId, StageCachedAudio prepared, double volume, Playback current)
    {
        CancellationToken preempted = default;
        try
        {
            using var audio = prepared;
            using var occupied = voiceGate?.BeginSpeech(out preempted);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.StoppingToken, preempted);
            await player.PlayPreparedAsync(speechId, audio, volume, linked.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsStopping) { }
        catch (OperationCanceledException) when (preempted.IsCancellationRequested)
        {
            OnSpeechInterrupted(speechId, StageSpeechInterruption.UserStop);
        }
        catch (InvalidOperationException) { }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            if (ReferenceEquals(activeSpeech, current))
            {
                activeSpeech = null;
                animation.SetMouthLevel(null);
            }
            current.Completion.TrySetResult();
            speaking.TryRemove(speechId, out _);
        }
    }

    internal Task DrainAsync() => Task.WhenAll(speaking.Values.Select(current => current.Completion.Task))
        .WaitAsync(TimeSpan.FromSeconds(5));

    private static string? Text(JsonElement data, string name) =>
        data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ValidId(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or ':');

    private void OnRoleChanged(object? sender, AppStateChangedEventArgs<ActiveRoleState> args) =>
        player.Interrupt(StageSpeechInterruption.RoleSwitched);

    private void OnSpeechInterrupted(string speechId, StageSpeechInterruption reason)
    {
        if (!speaking.TryGetValue(speechId, out var playback) ||
            Interlocked.Exchange(ref playback.Interrupted, 1) != 0) return;
        var code = reason switch
        {
            StageSpeechInterruption.RoleSwitched => "role_switched",
            StageSpeechInterruption.MuteToggled => "mute_toggled",
            StageSpeechInterruption.NewTurn => "new_turn",
            _ => "user_stop",
        };
        SpeechInterrupted?.Invoke(new { playback.RoleId, speechId, reason = code });
    }

    public void Dispose()
    {
        runtime.ActiveRoleChanged -= OnRoleChanged;
        player.Interrupted -= OnSpeechInterrupted;
        player.Dispose();
    }

    private sealed record Playback(string RoleId, StagePerformanceIntent Owner, TaskCompletionSource Completion)
    {
        internal int Interrupted;
    }
}
