using FgoPet.Core.Settings;

namespace FgoPet.Dialogue.Settings;

public sealed record DialogueSettings(ModelConnectionSettings? ModelConnection, bool ShowReasoning)
{
    private readonly ModelLibrary? _modelLibrary;

    public static DialogueSettings Defaults { get; } = new(null, true);

    /// <summary>
    /// Every saved model profile, reconciled against <see cref="ModelConnection"/> so existing writers
    /// that mutate <see cref="ModelConnection"/> directly keep the active profile and entry in sync.
    /// </summary>
    public ModelLibrary ModelLibrary
    {
        get => ModelLibrary.Reconcile(_modelLibrary, ModelConnection);
        init => _modelLibrary = value ?? throw new ArgumentNullException(nameof(ModelLibrary));
    }

    /// <summary>Creates dialogue settings from a <see cref="ModelLibrary"/>, projecting its active entry to <see cref="ModelConnection"/>.</summary>
    public static DialogueSettings FromLibrary(ModelLibrary library, bool showReasoning = true)
    {
        ArgumentNullException.ThrowIfNull(library);
        return new DialogueSettings(library.ResolveActive(), showReasoning) { ModelLibrary = library };
    }

    public bool Equals(DialogueSettings? other) =>
        other is not null
        && ModelConnection == other.ModelConnection
        && ShowReasoning == other.ShowReasoning
        && ModelLibrary.Equals(other.ModelLibrary);

    public override int GetHashCode() => HashCode.Combine(ModelConnection, ShowReasoning, ModelLibrary);
}

public interface IDialogueSettingsStore
{
    DialogueSettings Load();
    void Save(DialogueSettings settings);
}
