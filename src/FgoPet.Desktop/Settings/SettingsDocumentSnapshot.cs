using FgoPet.Character.Settings;
using FgoPet.Speech.Settings;
using FgoPet.UiFoundation.Theming;

namespace FgoPet.SettingsHost;

internal sealed record SettingsDocumentSnapshot(
    CharacterSettings Character,
    SpeechSettings Speech,
    ThemeSettings Theme)
{
    public static SettingsDocumentSnapshot Defaults { get; } = new(
        CharacterSettings.Defaults,
        SpeechSettings.Defaults,
        ThemeSettings.Defaults);
}
