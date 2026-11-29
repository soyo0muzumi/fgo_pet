using System.IO;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.App.CardDeck;
using FgoPet.App.Focus;
using FgoPet.App.Runtime;
using FgoPet.Core.Bond;
using FgoPet.Core.Events;
using FgoPet.Core.Focus;
using FgoPet.Infrastructure.Bond;
using FgoPet.Infrastructure.Events;
using FgoPet.Infrastructure.Focus;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Timeline;
using FgoPet.Extensibility;
using FgoPet.Plugin.Focus;
using Xunit;

namespace FgoPet.App.Tests.Focus;

public sealed class FocusSessionServiceTests : IDisposable
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.Parse("2026-08-27T09:00:00Z");

    private readonly MutableTimeProvider _time;
    private readonly SqliteFocusRepository _repository;
    private readonly SqliteFocusCompletionUnit _completion;
    private readonly FocusSessionService _service;
    private readonly RuntimeDatabase _database;

    public FocusSessionServiceTests()
    {
        _time = new MutableTimeProvider(Epoch);
        _database = TestRuntimeDatabase.Create(Path.Combine(Path.GetTempPath(), $"fgo-service-{Guid.NewGuid():N}.db"));
        new RuntimeDatabaseMigrator(_database).Migrate();
        _repository = new SqliteFocusRepository(_database);
        _completion = new SqliteFocusCompletionUnit(
            _database,
            new SqliteEventStore(_database),
            new SqliteTimelineRepository(_database),
            new SqliteBondRepository(_database),
            new DefaultBondProgressionPolicy());
        _service = new FocusSessionService(_time, new SqliteFocusSnapshotStore(_repository), _completion);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = _database.DatabasePath + suffix;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void Tick_uses_elapsed_time_not_callback_count()
    {
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        _time.Advance(TimeSpan.FromSeconds(7));
        _service.Tick();
        Assert.Equal(1_493, _service.Current.RemainingSeconds);
    }

    [Fact]
    public async Task Card_deck_reset_after_completion_recalls_preset_without_recrediting_the_session()
    {
        using var deck = new CardDeckSession(focus: _service);
        var payload = JsonSerializer.SerializeToElement(new { minutes = 50 });
        Assert.True((await deck.HandleCommandAsync(new(CardDeckCommands.FocusPreset, null, payload),
            CancellationToken.None)).Success);

        _service.Start(FocusPreset.Create(5, 5, 1), "servant-mash");
        _time.Advance(TimeSpan.FromMinutes(5));
        _service.Tick();
        Assert.Equal(FocusStatus.Completed, _service.Current.Status);
        var completed = deck.ReadSnapshot().Cards.Single(card => card.Id == "focus").FocusDetail!;
        Assert.Equal(0, completed.RemainingSeconds);
        Assert.False(completed.CanStop);
        var bonds = new SqliteBondRepository(_database);
        var credited = bonds.GetBond("servant-mash");

        var reset = new CardDeckCommand(CardDeckCommands.FocusStop, null, JsonSerializer.SerializeToElement(new { }));
        Assert.True((await deck.HandleCommandAsync(reset, CancellationToken.None)).Success);
        Assert.Equal(FocusStatus.Idle, _service.Current.Status);
        var ready = deck.ReadSnapshot().Cards.Single(card => card.Id == "focus").FocusDetail!;
        Assert.Equal("就绪", ready.Status);
        Assert.Equal(3_000, ready.RemainingSeconds);
        Assert.True((await deck.HandleCommandAsync(reset, CancellationToken.None)).Success);
        Assert.Equal(credited, bonds.GetBond("servant-mash"));
    }

    [Theory]
    [InlineData(1_000L)]
    [InlineData(1_000_000_000L)]
    public void Tick_retains_fractional_time_using_the_providers_timestamp_frequency(long frequency)
    {
        var time = new FrequencyTimeProvider(frequency);
        var service = new FocusSessionService(time, new SqliteFocusSnapshotStore(_repository), _completion);
        service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        time.Advance(1.25);
        service.Tick();
        Assert.Equal(1_499, service.Current.RemainingSeconds);
        time.Advance(0.5);
        service.Tick();
        Assert.Equal(1_499, service.Current.RemainingSeconds);
        time.Advance(0.25);
        service.Tick();
        Assert.Equal(1_498, service.Current.RemainingSeconds);
    }

    private sealed class FrequencyTimeProvider(long frequency) : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => frequency;
        public override long GetTimestamp() => _timestamp;
        public override DateTimeOffset GetUtcNow() => Epoch.AddSeconds((double)_timestamp / frequency);
        public void Advance(double seconds) => _timestamp += (long)(seconds * frequency);
    }

    [Fact]
    public void Restore_converts_an_active_snapshot_to_paused_without_offline_advance()
    {
        var active = FocusSession.Start("stored-1", "servant-mash", FocusPreset.Create(25, 5, 4), Epoch)
            with { RemainingSeconds = 1_200 };
        _repository.SaveSnapshot(active);

        _time.Advance(TimeSpan.FromHours(8));
        _service.Restore();

        Assert.Equal(FocusStatus.PausedFocus, _service.Current.Status);
        Assert.Equal(1_200, _service.Current.RemainingSeconds);
    }

    [Fact]
    public void Restored_legacy_duration_keeps_its_time_and_can_complete()
    {
        // A persisted session from before the 99-minute input limit.
        var legacy = FocusSession.Start("legacy-long", "servant-mash", new FocusPreset(7_200, 300, 1), Epoch);
        _repository.SaveSnapshot(legacy);

        _time.Advance(TimeSpan.FromHours(8));
        _service.Restore();
        Assert.Equal(FocusStatus.PausedFocus, _service.Current.Status);
        Assert.Equal(7_200, _service.Current.RemainingSeconds);

        _service.Resume();
        _time.Advance(TimeSpan.FromMinutes(120));
        _service.Tick();

        Assert.Equal(FocusStatus.Completed, _service.Current.Status);
        Assert.Equal(0, _service.Current.RemainingSeconds);
    }

    [Fact]
    public void Restore_with_no_stored_session_stays_idle()
    {
        _service.Restore();
        Assert.Equal(FocusStatus.Idle, _service.Current.Status);
    }

    [Fact]
    public void Paused_snapshot_restores_as_paused()
    {
        var paused = FocusSession.Start("stored-1", "servant-mash", FocusPreset.Create(25, 5, 4), Epoch)
            .RestorePaused() with { RemainingSeconds = 900 };
        _repository.SaveSnapshot(paused);

        _time.Advance(TimeSpan.FromHours(2));
        _service.Restore();

        Assert.Equal(FocusStatus.PausedFocus, _service.Current.Status);
        Assert.Equal(900, _service.Current.RemainingSeconds);
    }

    [Fact]
    public void Resume_uses_a_fresh_monotonic_baseline()
    {
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        _time.Advance(TimeSpan.FromSeconds(10));
        _service.Tick();
        _service.Pause();
        _time.Advance(TimeSpan.FromMinutes(5));
        _service.Resume();
        _time.Advance(TimeSpan.FromSeconds(2));
        _service.Tick();

        Assert.Equal(1_488, _service.Current.RemainingSeconds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_resume_restores_the_existing_phase_and_cycle_without_offline_time_or_duplicate_writes(bool breakPhase)
    {
        var stored = FocusSession.Start("restored-session", "servant-mash", FocusPreset.Create(25, 5, 4), Epoch)
            with
            {
                Status = breakPhase ? FocusStatus.Breaking : FocusStatus.Focusing,
                Phase = breakPhase ? FocusPhase.Break : FocusPhase.Focus,
                RemainingSeconds = breakPhase ? 200 : 1_400,
                PhaseElapsedSeconds = 100,
                CurrentCycle = 2,
            };
        _repository.SaveSnapshot(stored);
        _time.Advance(TimeSpan.FromHours(8));
        _service.Restore();
        var resume = NativeFocusTools.Create(_service, new InlineFocusDispatcher(), () => "servant-mash")
            .Single(tool => tool.Descriptor.Name == "focus.resume");
        var scope = new ToolScope("conversation", "servant-mash", null);
        var invocation = new ToolInvocation(scope, JsonSerializer.SerializeToElement(new { expectedSessionId = stored.SessionId }))
        {
            ExecutionContext = new("run", 1, "resume", "resume")
            {
                ResourceAuthorization = ((IToolResourceAuthorizationProvider)resume).GetAuthorization(scope),
            },
        };
        var changes = 0;
        _service.SnapshotChanged += (_, _) => changes++;

        var result = await resume.InvokeAsync(invocation, default);
        var saved = _repository.LoadCurrent();
        var replay = await resume.InvokeAsync(invocation, default);

        Assert.True(result.Success);
        Assert.Equal(ToolExecutionState.Committed, result.ExecutionState);
        Assert.Equal(result, replay);
        Assert.Equal(1, changes);
        Assert.Equal(stored.Status, _service.Current.Status);
        Assert.Equal(stored.Phase, _service.Current.Phase);
        Assert.Equal(stored.CurrentCycle, _service.Current.CurrentCycle);
        Assert.Equal(stored.RemainingSeconds, _service.Current.RemainingSeconds);
        Assert.Equal(stored.PhaseElapsedSeconds, _service.Current.PhaseElapsedSeconds);
        Assert.Equal(_service.Current, saved);

        _time.Advance(TimeSpan.FromSeconds(2));
        _service.Tick();
        Assert.Equal(stored.RemainingSeconds - 2, _service.Current.RemainingSeconds);
        Assert.Equal(stored.PhaseElapsedSeconds + 2, _service.Current.PhaseElapsedSeconds);
        Assert.Equal(2, _service.Current.CurrentCycle);
    }

    private sealed class InlineFocusDispatcher : IFocusNativeDispatcher
    {
        public T Invoke<T>(Func<T> operation) => operation();
        public ValueTask<T> InvokeAsync<T>(Func<T> operation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(operation());
        }
    }

    [Fact]
    public void Focus_boundary_persists_the_completion_transaction_and_starts_break()
    {
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        _time.Advance(TimeSpan.FromMinutes(25));
        _service.Tick();

        Assert.Equal(FocusStatus.Breaking, _service.Current.Status);
        Assert.Equal(300, _service.Current.RemainingSeconds);
        var stored = _repository.LoadCurrent();
        Assert.NotNull(stored);
        Assert.Equal(FocusStatus.Breaking, stored!.Status);
    }

    [Fact]
    public void Stop_resets_to_idle_and_no_longer_takes_time()
    {
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        _time.Advance(TimeSpan.FromMinutes(10));
        _service.Tick();
        _service.Stop();

        Assert.Equal(FocusStatus.Idle, _service.Current.Status);
        _time.Advance(TimeSpan.FromMinutes(30));
        _service.Tick();
        Assert.Equal(FocusStatus.Idle, _service.Current.Status);
    }

    [Fact]
    public void Snapshots_are_saved_every_30_consumed_seconds_while_running()
    {
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");

        _time.Advance(TimeSpan.FromSeconds(31));
        _service.Tick();
        var persisted = _repository.LoadCurrent();
        Assert.NotNull(persisted);
        Assert.Equal(1_469, persisted!.RemainingSeconds);

        // Between cadence windows nothing new persists.
        _time.Advance(TimeSpan.FromSeconds(2));
        _service.Tick();
        var stale = _repository.LoadCurrent();
        Assert.Equal(1_469, stale!.RemainingSeconds);
    }

    [Fact]
    public void Persistence_failure_pauses_and_raises_the_event_until_retry()
    {
        var failing = new ThrowingSnapshotStore();
        var service = new FocusSessionService(_time, failing, _completion);
        var persistenceFailures = 0;
        service.PersistenceFailed += (_, _) => persistenceFailures++;

        service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        Assert.Equal(1, persistenceFailures);
        Assert.Equal(FocusStatus.PausedFocus, service.Current.Status);

        // While paused-with-persistence-failure, elapsed time is not applied.
        _time.Advance(TimeSpan.FromMinutes(5));
        service.Tick();
        Assert.Equal(1_500, service.Current.RemainingSeconds);

        // Retry from the paused state succeeds (nothing to save for a paused transition).
        failing.Throw = false;
        service.Resume();
        _time.Advance(TimeSpan.FromSeconds(5));
        service.Tick();
        Assert.Equal(1_495, service.Current.RemainingSeconds);
    }

    [Fact]
    public void SnapshotChanged_fires_on_commands_and_boundaries()
    {
        var changes = 0;
        _service.SnapshotChanged += (_, _) => changes++;
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        _time.Advance(TimeSpan.FromSeconds(5));
        _service.Tick();
        _service.Pause();
        _service.Resume();
        _service.Stop();

        Assert.True(changes >= 4);
    }

    [Fact]
    public void FocusChanged_publishes_the_current_focus_snapshot()
    {
        FocusSnapshot? published = null;
        _service.FocusChanged += (_, args) => published = args.State;

        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");

        Assert.NotNull(published);
        Assert.Equal(_service.Current, published!.Session);
    }

    [Fact]
    public void Custom_preset_persists_only_when_valid_and_round_trips()
    {
        var repository = _repository;
        repository.SavePreset(new StoredFocusPreset(
            SqliteFocusRepository.CustomPresetId, "custom", 45 * 60, 9 * 60, 3, Epoch));

        var stored = repository.LoadPreset(SqliteFocusRepository.CustomPresetId);
        Assert.NotNull(stored);
        Assert.Equal(2_700, stored!.FocusSeconds);
        Assert.Equal(540, stored.BreakSeconds);
        Assert.Equal(3, stored.Cycles);

        // Out-of-bounds custom values are rejected by the preset factory, never saved.
        Assert.Throws<ArgumentOutOfRangeException>(() => FocusPreset.Create(4, 5, 2));
    }

    [Fact]
    public void Start_assigns_a_stable_session_id_once_per_session()
    {
        string? first = null;
        _service.Start(FocusPreset.Create(25, 5, 4), "servant-mash");
        first = _service.Current.SessionId;
        Assert.False(string.IsNullOrEmpty(first));
        Assert.Equal(first, _repository.LoadCurrent()!.SessionId);
    }

    private sealed class ThrowingSnapshotStore : IFocusSnapshotStore
    {
        public bool Throw { get; set; } = true;

        public void SaveSnapshot(FocusSession session)
        {
            if (Throw)
            {
                throw new InvalidOperationException("simulated disk failure");
            }
        }

        public FocusSession? LoadCurrent() => null;
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => Now;

        public override long GetTimestamp() => Now.UtcTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public void Advance(TimeSpan delta) => Now += delta;
    }
}
