namespace FgoPet.App.Privacy;

/// <summary>Serializes Stage state restore before the runtime opens.</summary>
public sealed class AppMaintenanceCoordinator : IAppMaintenanceCoordinator
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _runtimeStarted;

    public async Task<IAsyncDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_runtimeStarted) throw new InvalidOperationException("Restore requires an exclusive application restart.");
            return new Lease(_gate);
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    public void CompleteStartup()
    {
        if (!_gate.Wait(0)) throw new InvalidOperationException("Restore is still in progress.");
        try { _runtimeStarted = true; }
        finally { _gate.Release(); }
    }

    private sealed class Lease(SemaphoreSlim gate) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }

            return ValueTask.CompletedTask;
        }
    }
}
