using System.Globalization;
using System.IO;
using System.Text.Json;

namespace FgoPet.App.Stage;

internal sealed record PersonalRoutineUsage(int Tasks, int Calls, int Saved, int Failed)
{
    internal static PersonalRoutineUsage? Read(string root, string role, DateOnly today)
    {
        if (role.Length is 0 or > 128 || role.EndsWith('.') ||
            !role.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return null;
        try
        {
            var path = root;
            foreach (string part in new[] { "mash-data", role, "routine.json" })
            {
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
            }
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > 65536) return null;
            using var document = JsonDocument.Parse(input);
            int tasks = 0, calls = 0, saved = 0, failed = 0;
            foreach (var item in document.RootElement.EnumerateObject())
            {
                if (item.Name.Length < 12 || item.Name[10] != '_' ||
                    !DateOnly.TryParseExact(item.Name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day) || today.DayNumber - day.DayNumber is < 0 or >= 7 ||
                    !item.Value.TryGetProperty("attempts", out _)) continue;
                tasks++;
                if (item.Value.TryGetProperty("calls", out var count) && count.TryGetInt32(out int number)
                    && number is > 0 and <= 4) calls += number;
                if (!item.Value.TryGetProperty("status", out var status)) continue;
                if (status.GetString() == "saved") saved++;
                if (status.GetString() == "failed") failed++;
            }
            return new(tasks, calls, saved, failed);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException) { return null; }
    }
}
