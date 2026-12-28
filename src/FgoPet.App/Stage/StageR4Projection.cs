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
        "write_journal" or "greet_proactive" or "greet_ack" or "greet_exit" or "nod" or "thinking" or "present_prop" or "react_touch"
            or "head_pat" or "poke_cheek" or "react_touch_alt" or "react_hand" or "react_leg"
            or "peek_side" or "stretch_yawn" or "idle_tidy" or "idle_shift" or "land_dizzy"
            or "dragged" or "land" or "holding_letter" or "pending_cue"
            or "walk-drawer" or "run" or "catch" or "sit" or "sleep" => state.ActionId,
        null or "idle" => "idle",
        _ => "unknown",
    };
}

internal sealed record StageR4Preferences(string ProactiveRemind = "bubble", string DockSide = "left",
    string Theme = "system", bool PetTop = true, bool PropTop = false, bool Fold = false, int Scale = 100,
    bool VoiceEnabled = true, string[]? SeenTips = null, bool ReduceMotion = false, string BackendMode = "auto",
    bool TopicSearch = false, bool RoutinePaused = false, bool DailyNotes = true, bool WeeklyReview = true,
    int InvitationLimit = 4, long SearchSince = 0, long DiarySince = 0, long WeeklySince = 0,
    double DrawerTopDip = 40, bool InteractionVoiceEnabled = false, int InteractionVoiceVolume = 65,
    bool EffectsEnabled = true, int? EffectsVolume = null);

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
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var resumed = current.RoutinePaused && !next.RoutinePaused;
            next = next with
            {
                SearchSince = resumed || (!current.TopicSearch && next.TopicSearch) ? now : current.SearchSince,
                DiarySince = resumed || (!current.DailyNotes && next.DailyNotes) ? now : current.DiarySince,
                WeeklySince = resumed || (!current.WeeklyReview && next.WeeklyReview) ? now : current.WeeklySince,
            };
            if (PreferencesEqual(next, current)) return true;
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

    private static bool PreferencesEqual(StageR4Preferences left, StageR4Preferences right) =>
        left.ProactiveRemind == right.ProactiveRemind && left.DockSide == right.DockSide &&
        left.Theme == right.Theme && left.PetTop == right.PetTop && left.PropTop == right.PropTop &&
        left.Fold == right.Fold && left.Scale == right.Scale && left.VoiceEnabled == right.VoiceEnabled &&
        left.InteractionVoiceEnabled == right.InteractionVoiceEnabled && left.InteractionVoiceVolume == right.InteractionVoiceVolume &&
        left.EffectsEnabled == right.EffectsEnabled && left.EffectsVolume == right.EffectsVolume &&
        left.TopicSearch == right.TopicSearch && left.RoutinePaused == right.RoutinePaused &&
        left.DailyNotes == right.DailyNotes && left.WeeklyReview == right.WeeklyReview &&
        left.InvitationLimit == right.InvitationLimit && left.ReduceMotion == right.ReduceMotion && left.BackendMode == right.BackendMode &&
        Math.Abs(left.DrawerTopDip - right.DrawerTopDip) < 0.5 &&
        (left.SeenTips ?? []).SequenceEqual(right.SeenTips ?? [], StringComparer.Ordinal);

    private static bool Valid(StageR4Preferences prefs) =>
        (prefs.ProactiveRemind is "bubble" or "silent") && (prefs.DockSide is "left" or "right") &&
        (prefs.Theme is "system" or "light" or "dark") && prefs.Scale is 50 or 60 or 75 or 100 &&
        prefs.InteractionVoiceVolume is >= 0 and <= 100 && prefs.EffectsVolume is null or (>= 0 and <= 100) &&
        prefs.InvitationLimit is 0 or 2 or 4 or 8 &&
        double.IsFinite(prefs.DrawerTopDip) && prefs.DrawerTopDip is >= 0 and <= 4096 &&
        StageR4Tips.IsValidSeenList(prefs.SeenTips) && prefs.BackendMode is "auto" or "external-dsh" or "offline";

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
