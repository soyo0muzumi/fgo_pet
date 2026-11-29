using FgoPet.App.Dialogue;
using Xunit;

namespace FgoPet.App.Tests.Dialogue;

public sealed class DialogueContextLifetimeTests
{
    [Fact]
    public async Task Foreground_commit_can_acquire_a_nested_lease_during_background_admission()
    {
        var lifetime = new DialogueContextLifetime();
        var backgroundResult = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var background = new Thread(() =>
        {
            using var lease = lifetime.TryAcquireBackground(default);
            backgroundResult.SetResult(lease is not null);
        }) { IsBackground = true };

        await Task.Run(async () =>
        {
            using var foreground = lifetime.Acquire(default);
            var committed = foreground.TryCommit(() =>
            {
                background.Start();
                // Start the nested acquisition only after the other thread has
                // reached admission and is either blocked or already done.
                Assert.True(SpinWait.SpinUntil(() => backgroundResult.Task.IsCompleted
                    || (background.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                using var nested = lifetime.Acquire(default);
                nested.CheckCurrent();
            });
            Assert.True(committed);
            Assert.False(await backgroundResult.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }).WaitAsync(TimeSpan.FromSeconds(10));

        lifetime.Dispose();
    }

    [Fact]
    public async Task Independent_owner_survives_desktop_invalidation_but_joins_maintenance_and_background_fence()
    {
        var desktop = new DialogueContextLifetime();
        using var remote = desktop.CreateIndependentOwner();
        var lease = remote.Acquire(default);
        desktop.Invalidate();
        Assert.False(lease.Token.IsCancellationRequested);
        Assert.Null(desktop.TryAcquireBackground(default));
        var suspension = desktop.SuspendAsync(default);
        Assert.True(lease.Token.IsCancellationRequested);
        Assert.False(suspension.IsCompleted);
        lease.Dispose();
        using (await suspension)
            Assert.Throws<OperationCanceledException>(() => remote.Acquire(default));
        using var next = remote.Acquire(default);
    }

    [Fact]
    public void Process_shutdown_cancels_active_leases_and_rejects_new_ones()
    {
        using var stopping = new CancellationTokenSource();
        var lifetime = new DialogueContextLifetime(stopping.Token);
        using var lease = lifetime.Acquire(default);
        stopping.Cancel();
        Assert.True(lease.Token.IsCancellationRequested);
        Assert.Throws<OperationCanceledException>(() => lifetime.Acquire(default));
        Assert.False(lease.TryCommit(() => throw new InvalidOperationException("No late commit allowed")));
    }

    [Fact]
    public async Task Maintenance_prevents_new_leases_until_deletion_finishes()
    {
        var lifetime = new DialogueContextLifetime();
        using (await lifetime.SuspendAsync(default))
            Assert.Throws<OperationCanceledException>(() => lifetime.Acquire(default));
        using var allowed = lifetime.Acquire(default);
        allowed.CheckCurrent();
    }
    [Fact]
    public async Task Invalidation_cancels_old_work_waits_for_drain_and_rejects_stale_commits()
    {
        var lifetime = new DialogueContextLifetime();
        var old = lifetime.Acquire(default);
        var oldGeneration = lifetime.Generation;
        var draining = lifetime.InvalidateAsync(default);
        Assert.True(old.Token.IsCancellationRequested);
        Assert.False(draining.IsCompleted);
        Assert.True(lifetime.Generation > oldGeneration);
        Assert.False(old.TryCommit(() => throw new Exception("stale commit")));
        old.Dispose();
        await draining.WaitAsync(TimeSpan.FromSeconds(5));
        using var current = lifetime.Acquire(default);
        var saved = false;
        Assert.True(current.TryCommit(() => saved = true));
        Assert.True(saved);
    }
}
