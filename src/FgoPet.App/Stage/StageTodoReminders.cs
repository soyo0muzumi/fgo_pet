using System.IO;
using System.Text.Json;

namespace FgoPet.App.Stage;

/// <summary>Schedules explicitly requested task reminders in local Stage state.</summary>
internal sealed class StageTodoReminders
{
    private const int Capacity = 500;
    private readonly string path;
    private readonly Dictionary<string, DateTimeOffset> due;

    internal StageTodoReminders(string stageRoot)
    {
        path = Path.Combine(stageRoot, "runtime", "todo-reminders.json");
        try
        {
            due = new FileInfo(path).Length <= 65536
                ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllBytes(path)) ?? []
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { due = []; }
    }

    internal DateTimeOffset? Read(string id) => due.TryGetValue(id, out var value) ? value : null;

    // The dispatcher owns this state. A repeated request may have lost its acknowledgement.
    internal bool SetIfUnchanged(string id, DateTimeOffset? expected, DateTimeOffset? value,
        DateTimeOffset now, out bool conflict)
    {
        var current = Read(id);
        conflict = current != expected && current != value;
        return !conflict && (current == value || Set(id, value, now));
    }

    internal bool Set(string id, DateTimeOffset? value, DateTimeOffset now)
    {
        if (value <= now || value > now.AddYears(2) ||
            value is not null && due.Count >= Capacity && !due.ContainsKey(id)) return false;
        return Save(id, value);
    }

    internal void Dispatch(DateTimeOffset now, Func<string, string?> readTitle, Func<string, bool> notify) =>
        Dispatch(now, readTitle, (_, title) => notify(title));

    internal void Dispatch(DateTimeOffset now, Func<string, string?> readTitle, Func<string, string, bool> notify)
    {
        foreach (var (id, when) in due.Where(item => item.Value <= now).OrderBy(item => item.Value).Take(1).ToArray())
        {
            var title = readTitle(id);
            if (title is null || notify(id, title)) Save(id, null);
        }
    }

    private bool Save(string id, DateTimeOffset? value)
    {
        var next = new Dictionary<string, DateTimeOffset>(due);
        if (value is { } scheduled) next[id] = scheduled;
        else if (!next.Remove(id)) return true;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        due.Clear();
        foreach (var (task, when) in next) due.Add(task, when);
        return true;
    }
}
