using System.IO;
using System.Runtime.InteropServices;
using FgoPet.App.Speech;
using FgoPet.Core.Speech;
using Xunit;

namespace FgoPet.Speech.Desktop.Tests;

public sealed class StageAudioTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "fgo-audio-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Cache_rejects_traversal_out_of_scope_and_hard_links_then_removes_valid_audio_by_handle()
    {
        var cache = new StageAudioCache(root);
        var cacheRoot = Directory.CreateDirectory(Path.Combine(root, "runtime", "tts-cache")).FullName;
        var rawPcm = Convert.ToBase64String(Enumerable.Repeat((byte)96, 960).ToArray());
        using var inline = cache.Open(new("speech", "pcm_s16le_24k", AudioBase64: rawPcm));
        Assert.NotNull(inline);
        Assert.True(WavSpeechEnvelope.Create(inline!.WavBytes).Sample(TimeSpan.Zero) > 0);
        var outside = Path.Combine(root, "outside.wav");
        File.WriteAllBytes(outside, inline.WavBytes);
        Assert.Null(cache.Open(new("speech", "wav", outside)));
        Assert.Null(cache.Open(new("speech", "wav", Path.Combine(cacheRoot, "..", "tts-cache", "candidate.wav"))));

        var linked = Path.Combine(cacheRoot, "linked.wav");
        Assert.True(CreateHardLinkW(linked, outside, IntPtr.Zero));
        Assert.Null(cache.Open(new("speech", "wav", linked)));
        Assert.True(File.Exists(outside));
        var accepted = Path.Combine(cacheRoot, "accepted.wav");
        File.WriteAllBytes(accepted, inline.WavBytes);
        using (var file = cache.Open(new("speech", "wav", accepted))) Assert.NotNull(file);
        Assert.False(File.Exists(accepted));
    }

    [Fact]
    public async Task Interrupted_playback_notifies_once_and_cancels_the_player()
    {
        var cache = new StageAudioCache(root);
        using var wrapper = new StageAudioMouthPlayer(cache, new Playback());
        var interruptions = new List<(string, StageSpeechInterruption)>();
        wrapper.Interrupted += (id, reason) => interruptions.Add((id, reason));
        var audio = Convert.ToBase64String(Enumerable.Repeat((byte)96, 960).ToArray());
        var running = wrapper.TryPlayAsync(new("speech", "pcm_s16le_24k", AudioBase64: audio), 1);
        Assert.False(running.IsCompleted);
        wrapper.Interrupt(StageSpeechInterruption.UserStop);
        wrapper.Interrupt(StageSpeechInterruption.NewTurn);
        Assert.True(await running);
        Assert.Equal(("speech", StageSpeechInterruption.UserStop), Assert.Single(interruptions));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr reserved);

    private sealed class Playback : ISpeechAudioPlayer
    {
        public Task PlayAsync(SpeechSynthesisResult audio, SpeechPlaybackOptions options,
            CancellationToken cancellationToken = default) => Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        public void Stop() { }
        public void Dispose() { }
    }
}
