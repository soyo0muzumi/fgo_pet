using FgoPet.Core.Todo;

namespace FgoPet.App.Services;

/// <summary>Owns local Todo operations and status-based editing rules.</summary>
public sealed class TodoApplicationService
{
    private readonly ITodoRepository _repository;
    private readonly TimeProvider _time;
    public event Action? Changed;

    public TodoApplicationService(ITodoRepository repository, TimeProvider time)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public TodoItem Create(string title, string? description, TodoPriority priority, DateTimeOffset? dueAt,
        IReadOnlyList<string>? stepTitles = null)
        => CreateWithId(Guid.NewGuid().ToString("N"), title, description, priority, dueAt, stepTitles);

    public TodoItem CreateWithId(string id, string title, string? description, TodoPriority priority, DateTimeOffset? dueAt,
        IReadOnlyList<string>? stepTitles = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var now = _time.GetUtcNow();
        var steps = stepTitles?.Select((title, index) =>
            new TodoStep($"step-{Guid.NewGuid():N}", title, index)).ToArray();
        var todo = new TodoItem(id, title, description, priority, dueAt, now, now, steps: steps);
        Persist(todo);
        return todo;
    }

    public IReadOnlyList<TodoItem> ListActive() => _repository.List()
        .Where(item => item.Status is TodoStatus.Planned or TodoStatus.Active).ToArray();
    public IReadOnlyList<TodoItem> ListHistory() => _repository.List(TodoStatus.Completed)
        .OrderByDescending(item => item.CompletedAt ?? item.UpdatedAt).ToArray();
    public IReadOnlyList<TodoItem> ListHistoryOn(DateOnly localDate) => _repository.ListCompletedOn(localDate)
        .OrderByDescending(item => item.CompletedAt ?? item.UpdatedAt).ToArray();
    public TodoItem? Get(string id) => _repository.Get(id);
    public TodoAgentCommitResult CommitAgentCommand(TodoAgentCommit command)
    {
        var result = (_repository as ITodoAgentCommandRepository)?.CommitAgentCommand(command)
            ?? new(TodoAgentCommitKind.Unavailable);
        if (result.Kind == TodoAgentCommitKind.Committed) NotifyChanged();
        return result;
    }
    public void Save(TodoItem todo) => Persist(todo);

    public bool IsProtected(TodoItem todo) => todo.Status == TodoStatus.Active;

    public TodoItem Update(string id, string title, string? description, IReadOnlyList<TodoStep>? steps = null)
    {
        return Update(RequireEditable(id), title, description, steps);
    }

    public TodoItem Update(TodoItem expected, string title, string? description,
        IReadOnlyList<TodoStep>? steps = null)
        => Update(expected, title, description, steps, null, null, false);

    public TodoItem Update(TodoItem expected, string title, string? description,
        IReadOnlyList<TodoStep>? steps, TodoPriority? priority, DateTimeOffset? dueAt, bool replaceDueAt)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var current = RequireUnchanged(expected);
        EnsureContentEditable(current);
        var updated = new TodoItem(current.Id, title, description, priority ?? current.Priority,
            replaceDueAt ? dueAt : current.DueAt,
            current.CreatedAt, _time.GetUtcNow(), current.Status, current.CompletedAt, steps ?? current.Steps);
        ApplyLocal(current, updated);
        return updated;
    }

    public TodoItem UpdateSteps(string id, IReadOnlyList<TodoStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var current = RequireEditable(id);
        return UpdateSteps(current, steps);
    }

    public TodoItem UpdateSteps(TodoItem expected, IReadOnlyList<TodoStep> steps)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(steps);
        var current = RequireEditable(expected.Id);
        EnsureContentEditable(current);
        if (!TodoItemValueComparer.Equals(current, expected))
            throw new InvalidOperationException("任务已变化，请刷新后核对；步骤草稿已保留。");

        var updated = current.WithSteps(steps) with { UpdatedAt = _time.GetUtcNow() };
        ApplyLocal(current, updated);
        return updated;
    }

    public TodoItem Complete(string id, bool confirmIncompleteSteps = false)
    {
        return Complete(RequireEditable(id), confirmIncompleteSteps);
    }

    public TodoItem Complete(TodoItem expected, bool confirmIncompleteSteps = false)
    {
        var current = RequireUnchanged(expected);
        var remaining = current.Steps.Count(step => !step.IsCompleted);
        if (remaining > 0 && !confirmIncompleteSteps)
        {
            throw new InvalidOperationException($"Completing this Todo requires confirmation with {remaining} incomplete steps.");
        }

        var completed = current.Complete(_time.GetUtcNow());
        ApplyLocal(current, completed);
        return completed;
    }

    public void UndoCompletion(TodoItem completed)
    {
        var current = RequireEditable(completed.Id);
        if (!TodoItemValueComparer.Equals(current, completed) || current.Status != TodoStatus.Completed)
            throw new InvalidOperationException("任务已发生变化，不能撤销这次完成。");
        // Only the exact local completion snapshot can be undone.
        ApplyLocal(current, current with { Status = TodoStatus.Planned, CompletedAt = null, UpdatedAt = _time.GetUtcNow() });
    }

    public TodoItem Reopen(string id)
    {
        return Reopen(RequireEditable(id));
    }

    public TodoItem Reopen(TodoItem expected)
    {
        var current = RequireUnchanged(expected);
        if (current.Status != TodoStatus.Completed)
            throw new InvalidOperationException("只有已完成的任务可以恢复。");

        var reopened = current with
        {
            Status = TodoStatus.Planned,
            CompletedAt = null,
            UpdatedAt = _time.GetUtcNow(),
        };
        ApplyLocal(current, reopened);
        return reopened;
    }

    public void Delete(string id)
    {
        Delete(RequireEditable(id));
    }

    public void Delete(TodoItem expected)
    {
        ApplyLocal(RequireUnchanged(expected), null);
    }

    private TodoItem RequireUnchanged(TodoItem expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var current = RequireEditable(expected.Id);
        if (!TodoItemValueComparer.Equals(current, expected))
            throw new InvalidOperationException("TODO_CONFLICT");
        return current;
    }

    private TodoItem RequireEditable(string id)
    {
        var todo = _repository.Get(id) ?? throw new KeyNotFoundException("待办已不存在。");
        if (IsProtected(todo))
            throw new InvalidOperationException("任务正在进行，请先核对状态。");
        return todo;
    }

    private static void EnsureContentEditable(TodoItem todo)
    {
        if (todo.Status == TodoStatus.Completed)
            throw new InvalidOperationException("已完成任务需先恢复后编辑。");
    }
    private void ApplyLocal(TodoItem expected, TodoItem? replacement)
    {
        if (!_repository.TryUpdateLocal(expected, replacement))
            throw new InvalidOperationException("任务已变化或仍有活动执行，请刷新后核对。");
        NotifyChanged();
    }
    private void NotifyChanged()
    {
        // Persistence is already committed; a stale UI observer must not make callers retry the write.
        foreach (Action observer in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try { observer(); } catch (Exception) { }
        }
    }

    private void Persist(TodoItem todo)
    {
        _repository.Save(todo);
        NotifyChanged();
    }
}
