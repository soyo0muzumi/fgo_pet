using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using FgoPet.App.Speech;
using FgoPet.Core.Speech;

namespace FgoPet.App.Stage;

/// <summary>Pre-open verified bytes so a short reaction never waits for the media pipeline to start.</summary>
internal sealed class StageVoiceClip : IDisposable
{
    private readonly MediaPlayer player = new();
    private readonly WavSpeechEnvelope envelope;
    private readonly string file;
    private bool disposed;
    private long generation;

    private StageVoiceClip(byte[] bytes)
    {
        envelope = WavSpeechEnvelope.Create(bytes, pcmOnly: true);
        file = Path.Combine(Path.GetTempPath(), "fgo-pet", "speech-session", Guid.NewGuid().ToString("N")+".wav");
    }

    internal static async Task<StageVoiceClip?> PreloadAsync(SpeechSynthesisResult audio, CancellationToken token)
    {
        var clip = new StageVoiceClip(audio.WavBytes);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Opened(object? sender, EventArgs args) => ready.TrySetResult(true);
        void Failed(object? sender, ExceptionEventArgs args) => ready.TrySetResult(false);
        var keep = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(clip.file)!);
            await using (var stream = new FileStream(clip.file, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
                await stream.WriteAsync(audio.WavBytes,token);
            token.ThrowIfCancellationRequested();
            clip.player.MediaOpened += Opened;
            clip.player.MediaFailed += Failed;
            clip.player.Open(new Uri(clip.file));
            if (!await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token)) return null;
            keep = true;
            return clip;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or TimeoutException) { return null; }
        finally
        {
            clip.player.MediaOpened -= Opened;
            clip.player.MediaFailed -= Failed;
            if (!keep) clip.Dispose();
        }
    }

    internal async Task PlayAsync(double volume, Action<double> sample, CancellationToken token)
    {
        var ticket = ++generation;
        var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = new DispatcherTimer(DispatcherPriority.Background, player.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(33) };
        void Ended(object? sender, EventArgs args) => end.TrySetResult();
        void Failed(object? sender, ExceptionEventArgs args) =>
            end.TrySetException(new InvalidOperationException("STAGE_VOICE_DEVICE_FAILED"));
        void Stop()
        {
            timer.Stop();
            if (!disposed && ticket == generation) player.Stop();
        }
        timer.Tick += (_,_) =>
        {
            if (!disposed && ticket == generation && !token.IsCancellationRequested)
                sample(envelope.Sample(player.Position));
        };
        player.MediaEnded += Ended;
        player.MediaFailed += Failed;
        var dispatcher = player.Dispatcher;
        using var registration = token.Register(() =>
        {
            end.TrySetCanceled(token);
            if (dispatcher.CheckAccess()) Stop();
            else if (!dispatcher.HasShutdownStarted) _ = dispatcher.InvokeAsync(Stop, DispatcherPriority.Send);
        });
        try
        {
            player.Volume = volume;
            player.Position = TimeSpan.Zero;
            token.ThrowIfCancellationRequested();
            player.Play();
            sample(0);
            timer.Start();
            await end.Task.WaitAsync(token);
        }
        finally
        {
            player.MediaEnded -= Ended;
            player.MediaFailed -= Failed;
            Stop();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        player.Close();
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
