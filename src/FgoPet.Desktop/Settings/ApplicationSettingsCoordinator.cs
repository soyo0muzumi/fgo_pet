using System.Text.Json;
using FgoPet.Character.Settings;
using FgoPet.Platform.Settings;
using FgoPet.Speech.Settings;
using FgoPet.UiFoundation.Theming;

namespace FgoPet.SettingsHost;

public sealed class ApplicationSettingsCoordinator :
    IApplicationSettingsDocument,
    ICharacterSettingsStore,
    ISpeechSettingsStore,
    IThemeSettingsStore
{
    private readonly object _gate = new();
    private readonly ISettingsDocumentStore _documents;
    private readonly SettingsDocumentV2Codec _codec = new();

    public ApplicationSettingsCoordinator(ISettingsDocumentStore documents) =>
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));

    public string Location => _documents.Location;

    CharacterSettings ICharacterSettingsStore.Load() => ReadLive().Character;

    void ICharacterSettingsStore.Save(CharacterSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Update(snapshot => snapshot with
        {
            Character = settings,
        });
    }

    SpeechSettings ISpeechSettingsStore.Load() => ReadLive().Speech;

    void ISpeechSettingsStore.Save(SpeechSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Update(snapshot => snapshot with
        {
            Speech = settings,
        });
    }

    ThemeSettings IThemeSettingsStore.Load() => ReadLive().Theme;

    void IThemeSettingsStore.Save(ThemeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Update(snapshot => snapshot with
        {
            Theme = settings,
        });
    }

    public string Export()
    {
        lock (_gate)
        {
            // Reference audio is machine-specific private data. Keep every
            // schema-v2 field and voice entry, but export empty path values.
            return _codec.SerializeForBackup(ReadLiveUnsafe());
        }
    }

    public SettingsRestoreMetadata ValidateForRestore(string document)
    {
        _codec.Deserialize(document);
        return new SettingsRestoreMetadata(false);
    }

    private SettingsDocumentSnapshot ReadLive()
    {
        lock (_gate)
        {
            return ReadLiveUnsafe();
        }
    }

    private SettingsDocumentSnapshot ReadLiveUnsafe()
    {
        var document = _documents.Read();
        if (document is null)
        {
            return SettingsDocumentSnapshot.Defaults;
        }

        try
        {
            return _codec.Deserialize(document);
        }
        catch (JsonException)
        {
            _documents.Quarantine();
            return SettingsDocumentSnapshot.Defaults;
        }
    }

    private void Update(Func<SettingsDocumentSnapshot, SettingsDocumentSnapshot> replace)
    {
        lock (_gate)
        {
            var next = replace(ReadLiveUnsafe());
            _documents.Write(_codec.Serialize(next));
        }
    }
}
