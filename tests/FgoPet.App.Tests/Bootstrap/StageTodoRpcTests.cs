using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Bootstrap;
using FgoPet.App.Focus;
using FgoPet.App.Runtime;
using FgoPet.App.Services;
using FgoPet.App.Stage;
using FgoPet.Core.Focus;
using FgoPet.Infrastructure.Focus;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageTodoRpcTests
{
    [Fact]
    public async Task Paper_marks_round_trip_through_the_local_Stage_owner()
    {
        var sandbox = Directory.CreateTempSubdirectory("fgo-paper-marks-");
        var database = new RuntimeDatabase(Path.Combine(sandbox.FullName, "runtime.db"));
        try
        {
            new RuntimeDatabaseMigrator(database).Migrate();
            var todos = new TodoApplicationService(new SqliteTodoRepository(database), TimeProvider.System);
            using var changes = new TodoChangeFeed(todos);
            var owner = new StageDeskKitRoutes(new TodoWebAdapter(todos, changes), new UnusedFocus(),
                new SqliteFocusRepository(database), () => "official.mash", Dispatcher.CurrentDispatcher, TimeProvider.System);
            var local = new StageAdapterConnection("stage", "Stage", "1", "local", StageAdapterTier.L1,
                new(true, false, false, false, null, false, false, false, false, null), null, null);
            foreach (var mark in new[] { "low", "normal", "high" })
            {
                var fields = new Dictionary<string, string> { ["title"] = "Synthetic paper" };
                if (mark != "low") fields.Add("priority", mark);
                var result = await owner.ExecuteAsync(new("todo.create", JsonSerializer.SerializeToElement(fields), local), default);
                Assert.True(result.Ok);
                var data = JsonSerializer.SerializeToElement(result.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var id = data.GetProperty("id").GetString()!;
                Assert.Equal(mark, data.GetProperty("priority").GetString());
                var stepId = $"step-{Guid.NewGuid():N}";
                var notes = string.Concat(Enumerable.Repeat("复习📚", 1000));
                var patch = JsonSerializer.SerializeToElement(new
                {
                    title = "Edited", expectedEtag = data.GetProperty("etag"), description = notes,
                    steps = new[] { new { id = stepId, title = "Read", order = 0, isCompleted = true } },
                });
                Assert.True((await owner.ExecuteAsync(new("todo.update", patch, local, id), default)).Ok);
                var saved = todos.Get(id)!;
                Assert.Equal(mark, saved.Priority.ToString().ToLowerInvariant());
                Assert.Equal(notes, saved.Description);
                var step = Assert.Single(saved.Steps);
                Assert.Equal(stepId, step.Id);
                Assert.True(step.IsCompleted);
                var stale = await owner.ExecuteAsync(new("todo.update", patch, local, id), default);
                Assert.Equal("TODO_CONFLICT", stale.Error?.Code);
            }
        }
        finally
        {
            using (var db = database.Open()) SqliteConnection.ClearPool(db);
            sandbox.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Voice_receipt_requires_a_committed_local_completion()
    {
        var sandbox = Directory.CreateTempSubdirectory("fgo-todo-voice-");
        var database = new RuntimeDatabase(Path.Combine(sandbox.FullName, "runtime.db"));
        try
        {
            new RuntimeDatabaseMigrator(database).Migrate();
            var todos = new TodoApplicationService(new SqliteTodoRepository(database), TimeProvider.System);
            using var changes = new TodoChangeFeed(todos);
            var adapter = new TodoWebAdapter(todos, changes);
            var owner = new StageDeskKitRoutes(adapter, new UnusedFocus(), new SqliteFocusRepository(database),
                () => "official.mash", Dispatcher.CurrentDispatcher, TimeProvider.System);
            var local = new StageAdapterConnection("stage", "Stage", "1", "local", StageAdapterTier.L1,
                new(true, false, false, false, null, false, false, false, false, null), null, null);
            var receipts = 0;
            owner.LocalTodoCompleted += () => receipts++;
            var result = await owner.ExecuteAsync(new("todo.create", JsonSerializer.SerializeToElement(
                new { title = "Synthetic task", steps = new[] { "Pending" } }), local), default);
            Assert.True(result.Ok);
            var id = JsonSerializer.SerializeToElement(result.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .GetProperty("id").GetString()!;
            StageRpcRequest Change(bool completed, bool confirm = true) => new("todo.completion",
                JsonSerializer.SerializeToElement(new { completed, expectedEtag = adapter.GetTask(id)!.Etag,
                    confirmIncompleteSteps = confirm }), local, id);
            Assert.Equal("TODO_CONFIRM_INCOMPLETE_STEPS",
                (await owner.ExecuteAsync(Change(true, false), default)).Error?.Code);
            Assert.Equal(0, receipts);
            var finish = Change(true);
            Assert.True((await owner.ExecuteAsync(finish, default)).Ok);
            Assert.Equal(1, receipts);
            Assert.Equal("TODO_CONFLICT", (await owner.ExecuteAsync(finish, default)).Error?.Code);
            Assert.True((await owner.ExecuteAsync(Change(false), default)).Ok);
            var remote = Change(true) with { Adapter = local with { HarnessKind = "fixture" } };
            Assert.True((await owner.ExecuteAsync(remote, default)).Ok);
            Assert.Equal(1, receipts);
        }
        finally
        {
            using (var db = database.Open()) SqliteConnection.ClearPool(db);
            sandbox.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Rpc_todo_uses_the_same_sqlite_owner_and_returns_current_version_on_conflict()
    {
        var sandbox = Directory.CreateTempSubdirectory("fgo-stage-todo-");
        var database = new RuntimeDatabase(Path.Combine(sandbox.FullName, "runtime.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            new RuntimeDatabaseMigrator(database).Migrate();
            var todos = new TodoApplicationService(new SqliteTodoRepository(database), TimeProvider.System);
            using var changes = new TodoChangeFeed(todos);
            var owner = new StageDeskKitRoutes(new TodoWebAdapter(todos, changes), new UnusedFocus(),
                new SqliteFocusRepository(database), () => "official.mash", Dispatcher.CurrentDispatcher, TimeProvider.System);
            var paths = new AppPaths(sandbox.FullName, Path.Combine(sandbox.FullName, "Packages"));
            var bridge = StageApplicationRuntime.CreateBridge(sandbox.FullName, paths, new AppRuntime(),
                owner, TimeProvider.System);
            await using var host = await StageRpcHost.StartAsync(sandbox.FullName, bridge, timeout.Token);
            var discoveryPath = Path.Combine(sandbox.FullName, "runtime", "stage-endpoint.json");
            using var discovery = JsonDocument.Parse(File.ReadAllText(discoveryPath));
            var token = discovery.RootElement.GetProperty("token").GetString();
            using var http = new HttpClient { BaseAddress = host.BaseUri };
            http.DefaultRequestHeaders.Authorization = new("Bearer", token);
            using var hello = await http.PostAsJsonAsync("v1/adapter/hello", new
            {
                adapterId = "fixture", adapterName = "Fixture", adapterVersion = "1.0", harnessKind = "fixture",
                supportedProtocolVersions = new[] { "1.0" }, adapterTier = "L1", capabilities = new { stageControl = true },
            }, timeout.Token);
            hello.EnsureSuccessStatusCode();
            var snapshot = (await hello.Content.ReadFromJsonAsync<JsonElement>(timeout.Token))
                .GetProperty("data").GetProperty("activeSnapshot");
            Assert.Equal("main:official.mash", snapshot.GetProperty("mainChannelId").GetString());
            Assert.Equal("ltr_initial:official.mash", snapshot.GetProperty("activeLetterId").GetString());
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            await socket.ConnectAsync(host.EventsUri, timeout.Token);

            var due = DateTimeOffset.UtcNow.AddDays(2);
            using var created = await http.PostAsJsonAsync("v1/todo/items", new
            {
                title = "Synthetic task", dueAtUtc = due, priority = "high", steps = new[] { "Synthetic step" },
            }, timeout.Token);
            created.EnsureSuccessStatusCode();
            var item = (await created.Content.ReadFromJsonAsync<JsonElement>(timeout.Token)).GetProperty("data");
            string id = item.GetProperty("id").GetString()!;
            string etag = item.GetProperty("etag").GetString()!;
            Assert.Equal(due, todos.Get(id)!.DueAt);
            Assert.Equal("high", item.GetProperty("priority").GetString());
            using var changed = await http.PatchAsJsonAsync($"v1/todo/items/{id}",
                new { expectedEtag = etag, dueAtUtc = (DateTimeOffset?)null }, timeout.Token);
            changed.EnsureSuccessStatusCode();
            Assert.Null(todos.Get(id)!.DueAt);
            using var stale = await http.PatchAsJsonAsync($"v1/todo/items/{id}",
                new { expectedEtag = etag, title = "Stale write" }, timeout.Token);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var conflict = await stale.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            Assert.Equal("TODO_CONFLICT", conflict.GetProperty("error").GetProperty("code").GetString());
            var newEtag = conflict.GetProperty("data").GetProperty("etag").GetString();
            Assert.NotEqual(etag, newEtag);
            using var unconfirmed = await http.PostAsJsonAsync($"v1/todo/items/{id}/completion",
                new { expectedEtag = newEtag, completed = true }, timeout.Token);
            var blocked = await unconfirmed.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            Assert.Equal("TODO_CONFIRM_INCOMPLETE_STEPS", blocked.GetProperty("error").GetProperty("code").GetString());
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            await host.DisposeAsync();
            Assert.False(File.Exists(discoveryPath));
        }
        finally
        {
            using (var db = database.Open()) SqliteConnection.ClearPool(db);
            sandbox.Delete(recursive: true);
        }
    }

    private sealed class UnusedFocus : IFocusSessionService
    {
        public FocusSession Current => FocusSession.Idle;
        public event EventHandler? SnapshotChanged { add { } remove { } }
        public event EventHandler? PersistenceFailed { add { } remove { } }
        public void Start(FocusPreset preset, string servantId) => throw new NotSupportedException();
        public void Pause() => throw new NotSupportedException();
        public void Resume() => throw new NotSupportedException();
        public void Stop() => throw new NotSupportedException();
        public void Tick() => throw new NotSupportedException();
        public void Restore() => throw new NotSupportedException();
    }
}
