using System.Collections.Concurrent;
using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Runtime;
using FgoPet.App.Speech;
using FgoPet.App.Windowing;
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
    private readonly PortraitWindowCoordinator portrait;
    private readonly ISpeechSettingsStore settings;
    private readonly ProcessLifetime lifetime;
    private readonly StageAnimationCoordinator animation;
    private readonly StageAudioCache cache;
    private readonly StageAudioMouthPlayer player;
    private readonly Func<bool> voiceEnabled;
    private readonly ConcurrentDictionary<string, Playback> speaking = new(StringComparer.Ordinal);

    internal StagePerformanceRoutes(AppRuntime runtime, Dispatcher dispatcher, CompanionPresentation presentation,
        PortraitWindowCoordinator portrait, ISpeechSettingsStore settings, ProcessLifetime lifetime,
        StageAnimationCoordinator animation, StageAudioCache cache, StageAudioMouthPlayer player, Func<bool> voiceEnabled)
    {
        this.runtime = runtime;
        this.dispatcher = dispatcher;
        this.presentation = presentation;
        this.portrait = portrait;
        this.settings = settings;
        this.lifetime = lifetime;
        this.animation = animation;
        this.cache = cache;
        this.player = player;
        this.voiceEnabled = voiceEnabled;
        player.Interrupted += OnSpeechInterrupted;
        portrait.DragStateChanged += OnDragStateChanged;
        runtime.ActiveRoleChanged += OnRoleChanged;
    }

    internal event Action<object>? SpeechInterrupted;
    internal StageAnimationSnapshot Snapshot => animation.Snapshot;
    internal void LocalAction(string? action) => animation.SetLocalAction(action);
    internal void SetHoldingLetter(bool value) => animation.SetHoldingLetter(value);
    internal void StopSpeech(StageSpeechInterruption reason = StageSpeechInterruption.UserStop)
    {
        animation.SetMouthLevel(null);
        player.Interrupt(reason);
    }
    internal void SetCue(string? cue) => animation.SetCue(cue);
    internal void Physical(string? action)
    {
        animation.SetPhysicalInteraction(action);
        if (action == "dragged") StopSpeech();
    }

    internal async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken token)
    {
        var payload = request.Payload;
        var intent = payload.Deserialize<StagePerformanceIntent>(Json);
        var roleId = Text(payload, "roleId");
        var correlationId = Text(payload, "correlationId");
        if (intent is null || !StageAnimationCoordinator.IsSupported(intent) ||
            !ValidId(roleId) || !ValidId(correlationId))
            return StageRpcResult.Failure(400, "INVALID_REQUEST", "A valid role and semantic performance intent are required.");
        if (runtime.ActiveRole?.PackageId != roleId)
            return StageRpcResult.Failure(409, "ROLE_SWITCH_BLOCKED", "The requested companion is not active.");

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
                if (!animation.TryPerform(intent)) return StageRpcResult.Success(new { accepted = false });
                if (ExpressionSemanticKeys.TryParseKey(intent.Emotion, out var expression))
                    presentation.Apply(active, expression);
                var playback = settings.Load().Connection;
                if (cached is { } prepared && speech is { } spec && !playback.DoNotDisturb && voiceEnabled())
                {
                    var current = new Playback(active.PackageId, new(TaskCreationOptions.RunContinuationsAsynchronously));
                    if (speaking.TryAdd(spec.SpeechId, current))
                    {
                        cached = null;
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
        try
        {
            using (prepared) await player.PlayPreparedAsync(speechId, prepared, volume, lifetime.StoppingToken);
        }
        catch (OperationCanceledException) when (lifetime.IsStopping) { }
        catch (InvalidOperationException) { }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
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

    private void OnDragStateChanged(bool dragged)
    {
        animation.SetPhysicalInteraction(dragged ? "dragged" : null);
        if (dragged) player.Interrupt(StageSpeechInterruption.UserStop);
    }

    private void OnSpeechInterrupted(string speechId, StageSpeechInterruption reason)
    {
        if (!speaking.TryGetValue(speechId, out var playback)) return;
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
        portrait.DragStateChanged -= OnDragStateChanged;
        player.Interrupted -= OnSpeechInterrupted;
        player.Dispose();
    }

    private sealed record Playback(string RoleId, TaskCompletionSource Completion);
}
