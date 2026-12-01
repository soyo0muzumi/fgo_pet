using FgoPet.Character.Settings;
using FgoPet.Infrastructure.Backup;
using FgoPet.Infrastructure.Persistence;

namespace FgoPet.App.Privacy;

/// <summary>Clears local Stage desk data under the exclusive pre-startup maintenance lease.</summary>
public sealed class UserDataDeletionService(RuntimeDatabase database, ICharacterSettingsStore settings,
    IAppMaintenanceCoordinator maintenance)
{
    public async Task DeleteAllAsync(CancellationToken cancellationToken)
    {
        await using var lease = await maintenance.EnterAsync(cancellationToken).ConfigureAwait(false);
        StageRuntimeData.Replace(database, sourcePath: null, cancellationToken);
        settings.Save(CharacterSettings.Defaults);
    }
}
