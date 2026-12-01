using System.ComponentModel;
using FgoPet.Core.Portraits;

namespace FgoPet.Kernel.Companion;

public sealed record RoleLibrarySelection(string ServantId, string DisplayName, string? PreviewSource);

/// <summary>Shell-facing projection for the selected role and the native pack-open workflow.</summary>
public interface IRoleLibraryPresentation : INotifyPropertyChanged
{
    RoleLibrarySelection? SelectedRole { get; }
    Task EnsureLoadedAsync();
    void OfferPack(string path);
}

public interface IStartupPortraitResolver
{
    Task<PortraitSelection?> ResolveStartupPortraitAsync(PortraitSelection? requested, CancellationToken cancellationToken);
}
