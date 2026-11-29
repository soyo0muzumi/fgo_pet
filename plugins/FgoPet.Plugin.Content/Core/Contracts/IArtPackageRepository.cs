using FgoPet.Core.Portraits;
using FgoPet.Kernel.Companion;

namespace FgoPet.Core.Packs;

public interface IArtPackageRepository : IStartupPortraitResolver
{
    Task<PackCatalog> ScanAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<InstalledServant>> ListServantsAsync(CancellationToken cancellationToken);

    Task<AppearanceLocation?> GetAppearanceAsync(PortraitSelection selection, CancellationToken cancellationToken);

    Task<AppearanceLocation?> ResolveStartupSelectionAsync(
        PortraitSelection? requested,
        CancellationToken cancellationToken);

    Task<bool> RemoveAsync(string packageId, string packageVersion, CancellationToken cancellationToken);

    Task MarkLastKnownGoodAsync(PortraitSelection selection, CancellationToken cancellationToken);

    async Task<PortraitSelection?> IStartupPortraitResolver.ResolveStartupPortraitAsync(
        PortraitSelection? requested, CancellationToken cancellationToken)
    {
        var location = await ResolveStartupSelectionAsync(requested, cancellationToken).ConfigureAwait(false);
        return location is null ? null : new(location.Identity.PackageId, location.AppearanceId, location.Identity.PackageVersion);
    }
}

public interface IPackScanDiagnostics
{
    IReadOnlyList<string> LastScanIssues { get; }
}

/// <summary>A servant with its browsable appearances across installed package versions.</summary>
public sealed record InstalledServant(
    string PackageId,
    string ServantId,
    string DisplayName,
    string? PreviewPath,
    string? Publisher,
    IReadOnlyList<ServantAppearance> Appearances)
{
    public string PackageVersion { get; init; } = string.Empty;

    public string? MinAppVersion { get; init; }

    public string? DefaultAddress { get; init; }

    public IReadOnlyList<string> Capabilities { get; init; } = [];

    public IReadOnlyList<PackSettingDefinition> Settings { get; init; } = [];
}

public sealed record ServantAppearance(
    string AppearanceId,
    string PackageVersion,
    string AppearanceRoot,
    string? PreviewPath);
