using System.IO;
using System.Text.Json;
using FgoPet.Kernel.Presentation;

namespace FgoPet.App.Stage;

internal static class StageR4Projection
{
    internal static string Mouth(double rms) => rms switch
    {
        > 0.58 => "mouth_round",
        > 0.28 => "mouth_open",
        > 0.04 => "mouth_slight",
        _ => "closed",
    };

    internal static string Action(StageAnimationSnapshot state) => state.ActionId switch
    {
        "write_journal" or "greet_proactive" or "nod" or "thinking" or "present_prop"
            or "dragged" or "land" or "holding_letter" or "pending_cue"
            or "walk-drawer" or "run" or "catch" or "sit" or "sleep" => state.ActionId,
        null or "idle" => "idle",
        _ => "unknown",
    };
}

internal sealed record StageR4Preferences(string ProactiveRemind = "bubble", string DockSide = "left",
    string Theme = "system", bool PetTop = true, bool PropTop = false, bool Fold = false, int Scale = 100,
    bool VoiceEnabled = true);

internal sealed class StageR4PreferenceStore
{
    private readonly object gate = new();
    private readonly string path;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private StageR4Preferences current;

    internal StageR4PreferenceStore(string root)
    {
        path = Path.Combine(root, "stage-r4-preferences.json");
        current = Read(path);
    }

    internal StageR4Preferences Current { get { lock (gate) return current; } }

    internal bool TryUpdate(Func<StageR4Preferences, StageR4Preferences> update)
    {
        lock (gate)
        {
            var next = update(current);
            if (!Valid(next)) return false;
            if (next == current) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
                File.Move(temp, path, overwrite: true);
                current = next;
                return true;
            }
            finally { File.Delete(temp); }
        }
    }

    private static bool Valid(StageR4Preferences prefs) =>
        (prefs.ProactiveRemind is "bubble" or "silent") && (prefs.DockSide is "left" or "right") &&
        (prefs.Theme is "system" or "light" or "dark") && prefs.Scale is 50 or 60 or 75 or 100;

    private static StageR4Preferences Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length <= 16_384 &&
                JsonSerializer.Deserialize<StageR4Preferences>(File.ReadAllText(path), Json) is
                    { } saved && Valid(saved))
                return saved;
        }
        catch (IOException) { }
        catch (JsonException) { }
        return new();
    }
}
