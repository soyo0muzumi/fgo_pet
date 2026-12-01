namespace FgoPet.App.Runtime;

/// <summary>Owns the current companion identity; rendering state belongs to the renderer.</summary>
public sealed class AppRuntime
{
    private ActiveRoleState? activeRole;
    public ActiveRoleState? ActiveRole => Volatile.Read(ref activeRole);

    public event EventHandler<AppStateChangedEventArgs<ActiveRoleState>>? ActiveRoleChanged;

    public void SetActiveRole(ActiveRoleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Volatile.Write(ref activeRole, state);
        ActiveRoleChanged?.Invoke(this, new AppStateChangedEventArgs<ActiveRoleState>(state));
    }

}
