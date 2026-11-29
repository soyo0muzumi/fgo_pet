namespace FgoPet.Core.Speech;

public sealed record SpeechAudioSpec(string SpeechId, string Format, string? FilePath = null,
    string? Transcript = null, bool Interruptible = true, string? AudioBase64 = null);

public enum StageSpeechInterruption { UserStop, MuteToggled, RoleSwitched, NewTurn }

public interface IStageAudioMouthPlayer : IDisposable
{
    event Action<string, StageSpeechInterruption>? Interrupted;
    Task<bool> TryPlayAsync(SpeechAudioSpec speech, double volume, CancellationToken cancellationToken = default);
    void Interrupt(StageSpeechInterruption reason);
}

// Reserved for STT and real-time voice negotiation. Playback has no capture dependency.
public interface IStageVoiceSessionBridge;
