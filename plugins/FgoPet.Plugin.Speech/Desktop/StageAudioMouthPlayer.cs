using FgoPet.Core.Speech;

namespace FgoPet.App.Speech;

/// <summary>Plays prepared cache entries with the existing local WPF playback and mouth envelope.</summary>
public sealed class StageAudioMouthPlayer(StageAudioCache cache, ISpeechAudioPlayer player) : IStageAudioMouthPlayer
{
    private readonly object gate = new();
    private Session? active;
    private bool disposed;
    public event Action<string, StageSpeechInterruption>? Interrupted;

    public async Task<bool> TryPlayAsync(SpeechAudioSpec speech, double volume,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var audio = cache.Open(speech);
        if (audio is null) return false;
        await PlayPreparedAsync(speech.SpeechId, audio, volume, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task PlayPreparedAsync(string speechId, StageCachedAudio audio, double volume,
        CancellationToken cancellationToken = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var session = new Session(speechId, cancellation);
        Task playback;
        string? replaced;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            replaced = StopActive();
            active = session;
            try
            {
                playback = player.PlayAsync(new(audio.WavBytes), new(Volume: volume), cancellation.Token);
            }
            catch
            {
                if (ReferenceEquals(active, session)) active = null;
                throw;
            }
        }
        try
        {
            if (replaced is not null) Interrupted?.Invoke(replaced, StageSpeechInterruption.NewTurn);
            await playback.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested &&
                                                  !cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            lock (gate)
                if (ReferenceEquals(active, session)) active = null;
        }
    }

    public void Interrupt(StageSpeechInterruption reason)
    {
        string? id;
        lock (gate) id = StopActive();
        if (id is not null) Interrupted?.Invoke(id, reason);
    }

    private string? StopActive()
    {
        var previous = active;
        if (previous is null) return null;
        active = null;
        previous.Cancellation.Cancel();
        player.Stop();
        return previous.SpeechId;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            StopActive();
            player.Dispose();
        }
    }

    private sealed record Session(string SpeechId, CancellationTokenSource Cancellation);
}
