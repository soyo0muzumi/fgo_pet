using System.Diagnostics;
using System.IO;
using System.Windows.Media;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private MediaPlayer? propSound;
    private long lastPropSound;

    private void PlayPropSound(string clip)
    {
        if (lastPropSound != 0 && Stopwatch.GetElapsedTime(lastPropSound) < TimeSpan.FromMilliseconds(105))
            return;
        var path = Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip);
        if (!File.Exists(path)) return;
        lastPropSound = Stopwatch.GetTimestamp();
        propSound ??= new MediaPlayer();
        propSound.Close();
        propSound.Open(new Uri(path));
        propSound.Play();
    }
}
