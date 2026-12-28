using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Focus;
using FgoPet.App.Services;
using FgoPet.Core.Focus;
using FgoPet.Core.Todo;
using FgoPet.Infrastructure.Focus;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

/// <summary>Projects Stage RPC operations through the existing Focus and Todo state owners.</summary>
internal sealed class StageDeskKitRoutes(TodoWebAdapter todo, IFocusSessionService focus, SqliteFocusRepository focusHistory,
    Func<string?> activeRole, Dispatcher focusDispatcher, TimeProvider clock, Func<string, DateTimeOffset?>? readReminder = null)
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private string? selectedTodoId;
    private string? linkedSessionId;

    internal bool FocusInProgress => focus.Current.Status == FocusStatus.Focusing;
    internal event Action<string>? LocalFocusStarted;
    internal event Action? LocalTodoCompleted;

    private void SetCompletion(string id, bool completed, bool confirmed, CancellationToken token,
        string etag, bool local)
    {
        var before = local && completed ? todo.GetTask(id, token) : null;
        var result = todo.SetCompletion(id, completed, confirmed, token, etag);
        if (before is { Status: TodoStatus.Planned } && before.Etag == etag &&
            result.Id == id && result.Status == TodoStatus.Completed)
            LocalTodoCompleted?.Invoke();
    }

    internal bool SelectFocusTodo(string? id)
    {
        if (focus.Current.Status is not (FocusStatus.Idle or FocusStatus.Completed) ||
            (id is not null && todo.GetTask(id) is not { Status: TodoStatus.Planned })) return false;
        linkedSessionId = null;
        selectedTodoId = id;
        return true;
    }

    internal async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (request.Action is "focus.state" or "focus.command")
                return await focusDispatcher.InvokeAsync(() => Focus(request), DispatcherPriority.Normal, cancellationToken);
            return Todo(request, cancellationToken);
        }
        catch (JsonException) { return Invalid(); }
        catch (ArgumentException) { return Invalid(); }
        catch (KeyNotFoundException) { return StageRpcResult.Failure(404, "TODO_NOT_FOUND", "The Todo item was not found."); }
        catch (InvalidOperationException error) when (request.Action.StartsWith("todo.", StringComparison.Ordinal))
        {
            if (error.Message.StartsWith("Completing this Todo requires confirmation", StringComparison.Ordinal))
                return StageRpcResult.Failure(409, "TODO_CONFIRM_INCOMPLETE_STEPS", "Incomplete steps require confirmation.");
            return request.ResourceId is { } id && todo.GetTask(id) is { } current
                ? StageRpcResult.Failure(409, "TODO_CONFLICT", "The Todo has changed. Refresh it and retry.", data: Project(current))
                : StageRpcResult.Failure(409, "TODO_CONFLICT", "The Todo could not be changed.");
        }
    }

    internal void DeleteLocalTodo(string id, string etag, CancellationToken token) => todo.DeleteTask(id, etag, token);
    internal string? ReminderTitle(string id) =>
        todo.GetTask(id) is { Status: not TodoStatus.Completed } task ? task.Title : null;

    private StageRpcResult Focus(StageRpcRequest request)
    {
        var roleId = activeRole() ?? "official.mash";
        var session = focus.Current;
        var status = session.Status switch
        {
            FocusStatus.Focusing or FocusStatus.Breaking => "running",
            FocusStatus.PausedFocus or FocusStatus.PausedBreak => "paused",
            _ => "idle",
        };
        if (request.Action == "focus.command")
        {
            switch (String(request.Payload, "command"))
            {
                case "start" when status == "idle" && roleId is not null:
                    int minutes = 25;
                    if (request.Payload.TryGetProperty("minutes", out var supplied) &&
                        (supplied.ValueKind != JsonValueKind.Number || !supplied.TryGetInt32(out minutes)))
                        return Invalid();
                    focus.Start(FocusPreset.Create(minutes, 5, 1), roleId);
                    linkedSessionId = focus.Current.SessionId;
                    // Start commits synchronously. Only its successful return binds a local session.
                    if (request.Adapter.HarnessKind == "local" && FocusInProgress && linkedSessionId is { } started)
                        LocalFocusStarted?.Invoke(started);
                    break;
                case "clearTodo" when status == "idle" && request.Adapter.HarnessKind == "local":
                    SelectFocusTodo(null);
                    break;
                case "completeTodo" when session.Status == FocusStatus.Completed && request.Adapter.HarnessKind == "local":
                    if (linkedSessionId != session.SessionId || selectedTodoId is not { } taskId ||
                        todo.GetTask(taskId) is not { Status: TodoStatus.Planned } task)
                        return StageRpcResult.Failure(409, "FOCUS_TODO_UNAVAILABLE", "There is no task to complete.");
                    var confirmIncomplete = request.Payload.TryGetProperty("confirmIncompleteSteps", out var confirmProp) &&
                        confirmProp.ValueKind == JsonValueKind.True;
                    if (task.Steps.Any(step => !step.IsCompleted) && !confirmIncomplete)
                        return StageRpcResult.Failure(409, "TODO_CONFIRM_INCOMPLETE_STEPS", "Incomplete steps require confirmation.");
                    SetCompletion(taskId, true, confirmIncomplete, default, task.Etag, true);
                    selectedTodoId = null;
                    break;
                case "pause" when status == "running": focus.Pause(); break;
                case "resume" when status == "paused": focus.Resume(); break;
                case "stop" when status is "running" or "paused": focus.Stop(); linkedSessionId = null; break;
                case "start" or "pause" or "resume" or "stop":
                    return StageRpcResult.Failure(409, "FOCUS_INVALID_STATE", "Focus cannot change from its current state.");
                default: return Invalid();
            }
            return Focus(request with { Action = "focus.state" });
        }

        var today = clock.GetLocalNow().Date;
        var start = TimeZoneInfo.ConvertTimeToUtc(today, clock.LocalTimeZone);
        var end = TimeZoneInfo.ConvertTimeToUtc(today.AddDays(1), clock.LocalTimeZone);
        var localView = request.Adapter.HarnessKind == "local";
        var linkedTodo = localView && selectedTodoId is { } linked && todo.GetTask(linked) is { Status: TodoStatus.Planned } selected
            ? selected.Title : null;
        return StageRpcResult.Success(new
        {
            status, presetMinutes = session.FocusSeconds == 0 ? 25 : session.FocusSeconds / 60,
            remainingSeconds = session.RemainingSeconds,
            todayMinutes = roleId is null ? 0 : focusHistory.ReadCompletedSeconds(roleId, start, end) / 60,
            linkedTodo,
            canCompleteLinkedTodo = localView && linkedSessionId == session.SessionId && session.Status == FocusStatus.Completed && linkedTodo is not null,
        });
    }

    private StageRpcResult Todo(StageRpcRequest request, CancellationToken token)
    {
        var data = request.Payload;
        switch (request.Action)
        {
            case "todo.list":
                var snapshot = todo.QueryTasks(token);
                var items = request.Query?.GetValueOrDefault("filter") switch
                {
                    "today" => snapshot.Today,
                    "deadline" => snapshot.All.Where(item => item.DueAt is not null),
                    "done" => snapshot.Completed,
                    null or "all" => snapshot.All.Concat(snapshot.Completed),
                    _ => null,
                };
                return items is null ? Invalid() : StageRpcResult.Success(items.Select(Project).ToArray());
            case "todo.create":
                if (String(data, "title") is not { } title) return Invalid();
                var stepTitles = ReadSteps(data)?.Select(step => step.Title).ToArray();
                return StageRpcResult.Success(Project(todo.CreateTask(title, String(data, "description"),
                    Priority(data) ?? TodoPriority.Low, DueAt(data), stepTitles, token)));
            case "todo.update" when request.ResourceId is { } id && String(data, "expectedEtag") is { Length: 64 } etag:
                var current = todo.GetTask(id, token) ?? throw new KeyNotFoundException();
                return StageRpcResult.Success(Project(todo.UpdateTask(id, etag, String(data, "title") ?? current.Title,
                    data.TryGetProperty("description", out _) ? String(data, "description") : current.Description,
                    ReadSteps(data), token, Priority(data), DueAt(data), data.TryGetProperty("dueAtUtc", out _))));
            case "todo.completion" when request.ResourceId is { } key && String(data, "expectedEtag") is { Length: 64 } version:
                if (!data.TryGetProperty("completed", out var completed) ||
                    completed.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Invalid();
                bool confirmed = data.TryGetProperty("confirmIncompleteSteps", out var flag) && flag.ValueKind == JsonValueKind.True;
                SetCompletion(key, completed.GetBoolean(), confirmed, token, version, request.Adapter.HarnessKind == "local");
                return StageRpcResult.Success(Project(todo.GetTask(key, token) ?? throw new KeyNotFoundException()));
            default: return StageRpcResult.Failure(403, "CAPABILITY_NOT_SUPPORTED", "The stage capability is unavailable.");
        }
    }

    private static IReadOnlyList<TodoStep>? ReadSteps(JsonElement payload)
    {
        if (!payload.TryGetProperty("steps", out var value)) return null;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 20) throw new JsonException();
        return value.EnumerateArray().Select((step, position) => step.ValueKind switch
        {
            JsonValueKind.String => new TodoStep($"step-{Guid.NewGuid():N}", step.GetString()!, position),
            JsonValueKind.Object => step.Deserialize<TodoStep>(WireJson) ?? throw new JsonException(),
            _ => throw new JsonException(),
        }).ToArray();
    }

    private static TodoPriority? Priority(JsonElement payload) => String(payload, "priority") switch
    {
        "low" => TodoPriority.Low,
        "normal" => TodoPriority.Normal,
        "high" => TodoPriority.High,
        null when !payload.TryGetProperty("priority", out _) => null,
        _ => throw new JsonException(),
    };

    private static DateTimeOffset? DueAt(JsonElement payload)
    {
        if (!payload.TryGetProperty("dueAtUtc", out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var instant)
            ? instant.ToUniversalTime() : throw new JsonException();
    }

    private static string? String(JsonElement payload, string name)
    {
        if (!payload.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new JsonException();
    }

    private object Project(TodoTaskDetail task) => new
    {
        task.Id, task.Etag, task.Title, task.Description, dueAtUtc = task.DueAt?.ToUniversalTime(),
        priority = task.Priority.ToString().ToLowerInvariant(), status = task.Status.ToString().ToLowerInvariant(),
        task.Steps, task.CreatedAt, task.CompletedAt,
        remindAtUtc = readReminder?.Invoke(task.Id)?.ToUniversalTime(),
    };

    private static StageRpcResult Invalid() => StageRpcResult.Failure(400, "INVALID_REQUEST", "The command payload is invalid.");
}
