using System.IO;
using System.Windows.Media;
using FgoPet.App.Windowing;

namespace FgoPet.App.Stage;

internal sealed class StageFoley
{
    // Only the host owns file names. A surface cannot borrow another surface's effects.
    private static readonly Dictionary<(DeskPropKind? Kind, bool Pet, string? Cue), string> Clips = new()
    {
        [(DeskPropKind.Settings, false, null)] = "paper-turn.wav",
        [(DeskPropKind.Letter, false, null)] = "paper-turn.wav",
        [(DeskPropKind.JournalArchive, false, null)] = "paper-turn.wav",
        [(DeskPropKind.Focus, false, null)] = "brass-click.wav",
        [(DeskPropKind.Focus, false, "button")] = "brass-click.wav",
        [(DeskPropKind.Todo, false, null)] = "pencil-stroke.wav",
        [(DeskPropKind.Todo, false, "erase")] = "eraser.wav",
        [(DeskPropKind.Todo, false, "clip")] = "clip-snap.wav",
        [(DeskPropKind.Letter, false, "tear")] = "paper-tear.wav",
        [(DeskPropKind.Letter, false, "fold")] = "paper-fold.wav",
        [(DeskPropKind.Letter, false, "stamp")] = "stamp.wav",
        [(DeskPropKind.Journal, false, "cover")] = "book-cover.wav",
        [(DeskPropKind.Journal, false, "page")] = "paper-turn.wav",
        [(null, false, "open")] = "drawer-open.wav",
        [(null, false, "close")] = "drawer-close.wav",
        [(null, true, "brush")] = "hair-brush.wav",
        [(null, true, "sleeve")] = "sleeve.wav",
        [(null, true, "land")] = "shoe-land.wav",
        [(null, true, "reach")] = "sleeve.wav",
        [(null, true, "grip")] = "paper-grip.wav",
        [(null, true, "switch")] = "paper-turn.wav",
        [(null, true, "stow")] = "paper-fold.wav",
        [(null, true, "letter")] = "paper-fold.wav",
        [(null, true, "offer")] = "paper-turn.wav",
        [(null, true, "gear")] = "brass-click.wav",
    };
    internal static IEnumerable<string> Files => Clips.Values.Distinct();
    internal static string? Resolve(DeskPropKind? kind, bool pet, string? cue) =>
        Clips.GetValueOrDefault((kind, pet, cue));

    internal static double Level(StageR4Preferences prefs, double fallback, bool muted, bool speaking)
    {
        if (muted || !prefs.EffectsEnabled) return 0;
        var volume = prefs.EffectsVolume is { } value ? value / 100d : fallback;
        return double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) * .55 * (speaking ? .4 : 1) : 0;
    }

    private TimeSpan? last;
    internal bool TryStart(TimeSpan now)
    {
        if (last is { } previous && now - previous < TimeSpan.FromMilliseconds(105)) return false;
        last = now;
        return true;
    }
}

// Separate the native media endpoint from cue routing so the latter can also be
// tested on a Windows host that lacks an audio device.
internal interface IStageFoleyPlayer
{
    event EventHandler? MediaOpened;
    event EventHandler<ExceptionEventArgs>? MediaFailed;
    event EventHandler? MediaEnded;
    bool IsMuted { get; set; }
    double Volume { get; set; }
    TimeSpan Position { get; set; }
    void Open(Uri source);
    void Play();
    void Stop();
    void Close();
}

internal sealed class StageFoleyMediaPlayer : IStageFoleyPlayer
{
    private readonly MediaPlayer player = new();

    public event EventHandler? MediaOpened
    {
        add => player.MediaOpened += value;
        remove => player.MediaOpened -= value;
    }

    public event EventHandler<ExceptionEventArgs>? MediaFailed
    {
        add => player.MediaFailed += value;
        remove => player.MediaFailed -= value;
    }

    public event EventHandler? MediaEnded
    {
        add => player.MediaEnded += value;
        remove => player.MediaEnded -= value;
    }

    public bool IsMuted { get => player.IsMuted; set => player.IsMuted = value; }
    public double Volume { get => player.Volume; set => player.Volume = value; }
    public TimeSpan Position { get => player.Position; set => player.Position = value; }
    public void Open(Uri source) => player.Open(source);
    public void Play() => player.Play();
    public void Stop() => player.Stop();
    public void Close() => player.Close();
}

internal sealed partial class StageR4Desktop
{
    private readonly StageFoley foley = new();
    private readonly Dictionary<string, IStageFoleyPlayer> effects = [];
    private readonly HashSet<IStageFoleyPlayer> readyEffects = [];
    private IStageFoleyPlayer? propSound;
    private (bool Muted, double Volume)? cachedPropSoundSettings;

    private void UpdatePropSoundSettings(bool? muted, double? volume)
    {
        var current = cachedPropSoundSettings ?? ReadPropSoundSettings();
        cachedPropSoundSettings = (muted ?? current.Muted, volume ?? current.Volume);
    }

    private (bool Muted, double Volume) ReadPropSoundSettings()
    {
        var conn = speech.Load().Connection;
        var resolved = (conn.DoNotDisturb, Math.Clamp(conn.Volume, 0d, 1d));
        cachedPropSoundSettings = resolved;
        return resolved;
    }

    private void PreparePropSounds()
    {
        foreach (var clip in StageFoley.Files)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip);
            if (!File.Exists(path)) continue;
            var player = createFoleyPlayer?.Invoke() ?? new StageFoleyMediaPlayer();
            player.Volume = 0;
            effects.Add(clip, player);
            player.MediaEnded += (_, _) =>
            {
                if (propSound != player) return;
                propSound = null;
                LogStage("foley.ended", clip);
            };
            player.MediaFailed += (_, args) =>
            {
                if (!readyEffects.Remove(player)) return;
                if (propSound == player) propSound = null;
                LogStage("foley.failed", $"{clip}/{args.ErrorException.HResult:X8}");
            };
        }
        _ = OpenEffectsAsync(shutdown.Token);
    }

    private async Task OpenEffectsAsync(CancellationToken token)
    {
        // Opening the full bank at once can make WPF reject a valid short WAV.
        // Retry decoding, never a contact that was missed while warming up.
        // Preserve the normal fast path, but let a cold media engine settle
        // before retrying failed files. Never replay a missed contact.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0)
            {
                if (readyEffects.Count == effects.Count) break;
                try { await Task.Delay(TimeSpan.FromMilliseconds(300), token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            }
            foreach (var (clip, player) in effects)
            {
                if (readyEffects.Contains(player)) continue;
                var path = Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip);
                var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Opened(object? sender, EventArgs args) => ready.TrySetResult(0);
                void Failed(object? sender, ExceptionEventArgs args) =>
                    ready.TrySetResult(args.ErrorException.HResult);
                player.MediaOpened += Opened;
                player.MediaFailed += Failed;
                int result;
                try
                {
                    token.ThrowIfCancellationRequested();
                    player.Open(new Uri(path));
                    result = await ready.Task.WaitAsync(TimeSpan.FromSeconds(attempt == 2 ? 5 : 2), token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex) when (ex is TimeoutException or System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    result = ex.HResult;
                }
                finally
                {
                    player.MediaOpened -= Opened;
                    player.MediaFailed -= Failed;
                }
                if (token.IsCancellationRequested) return;
                if (result == 0) { readyEffects.Add(player); continue; }
                LogStage(attempt < 2 ? "foley.retry" : "foley.failed", $"{clip}/{result:X8}");
                var muted = player.IsMuted;
                player.Close();
                player.Volume = 0;
                player.IsMuted = muted;
            }
        }
        LogStage("foley.ready", readyEffects.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private double PropSoundVolume()
    {
        var (muted, volume) = cachedPropSoundSettings ?? ReadPropSoundSettings();
        return StageFoley.Level(preferences.Current, volume, muted || rendererPaused || proactive.QuietForVoice,
            voice.Playing || voice.Reading);
    }

    private void StopPropSound()
    {
        propSound?.Stop();
        propSound = null;
    }

    private void RefreshPropSound()
    {
        if (propSound is null) return;
        var level = PropSoundVolume();
        if (level <= 0) StopPropSound();
        else if (propSound.Volume != level) propSound.Volume = level;
    }

    private void PlayPropSound(string clip)
    {
        // Missed contact frames must not turn into delayed sounds after decoding.
        if (!effects.TryGetValue(clip, out var player) || !readyEffects.Contains(player)) return;
        var level = PropSoundVolume();
        if (level <= 0 || !foley.TryStart(elapsed.Elapsed)) return;
        StopPropSound();
        propSound = player;
        player.Volume = level;
        player.Position = TimeSpan.Zero;
        player.Play();
        LogStage(voice.Playing || voice.Reading ? "foley.duck" : "foley.play", clip);
    }
}
