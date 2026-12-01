using FgoPet.App.Runtime;
using FgoPet.Core.Portraits;

namespace FgoPet.App.Servants;

public enum RoleActivationFailure
{
    None,
    NoSelection,
    MissingPackage,
    ActivationFailed,
}

public sealed record RoleActivationResult(
    bool Succeeded,
    ActiveRoleState? ActiveRole,
    RoleActivationFailure Failure,
    string? Error)
{
    public static RoleActivationResult Success(ActiveRoleState role) => new(true, role, RoleActivationFailure.None, null);

    public static RoleActivationResult Failed(RoleActivationFailure failure, string? error = null) =>
        new(false, null, failure, error);
}

/// <summary>Runs the complete role activation use case for every entry point.</summary>
public interface IRoleActivationService
{
    Task<RoleActivationResult> ActivateAsync(PortraitSelection selection, CancellationToken cancellationToken);

    Task<RoleActivationResult> RestoreAsync(CancellationToken cancellationToken);
}
