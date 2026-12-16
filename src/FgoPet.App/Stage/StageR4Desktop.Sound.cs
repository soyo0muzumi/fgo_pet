using System.Diagnostics;
using System.IO;
using System.Windows.Media;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private MediaPlayer? propSound;
    private long lastPropSound;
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

    private void PlayPropSound(string clip)
    {
        var (muted, volume) = cachedPropSoundSettings ?? ReadPropSoundSettings();
        if (muted || volume <= 0) return;
        if (lastPropSound != 0 && Stopwatch.GetElapsedTime(lastPropSound) < TimeSpan.FromMilliseconds(105))
            return;
        var path = Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip);
        if (!File.Exists(path)) return;
        lastPropSound = Stopwatch.GetTimestamp();
        propSound ??= new MediaPlayer();
        propSound.Close();
        propSound.Volume = Math.Clamp(volume * 0.55, 0d, 1d);
        propSound.Open(new Uri(path));
        propSound.Play();
    }
}
