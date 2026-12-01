using System.IO.Compression;
using System.IO;
using System.Text.Json;
using System.Text.Encodings.Web;
using FgoPet.Infrastructure.Persistence;
using FgoPet.SettingsHost;
using Microsoft.Data.Sqlite;

namespace FgoPet.App.Privacy;

/// <summary>Supplies the stage-owned records allowed in the portable export.</summary>
public interface IStageDataExportSource
{
    JsonElement Read(CancellationToken cancellationToken);
}

/// <summary>Exports Stage settings, local tasks, focus and the portable role view.</summary>
public sealed class UserDataExportService : IUserDataExporter
{
    private readonly RuntimeDatabase _database;
    private readonly IApplicationSettingsDocument _settings;
    private readonly IStageDataExportSource? _stageData;

    public UserDataExportService(RuntimeDatabase database, IApplicationSettingsDocument settings,
        IStageDataExportSource? stageData = null)
    {
        _database = database;
        _settings = settings;
        _stageData = stageData;
    }

    public async Task ExportAsync(string destinationPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();
        var export = ReadSafeExport(cancellationToken);
        var document = export.ToJsonObject();
        document["settings"] = JsonSerializer.Deserialize<JsonElement>(_settings.Export());
        if (_stageData is not null) document["stage_data"] = _stageData.Read(cancellationToken);
        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var archive = ZipFile.Open(fullPath, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("data.json", CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await JsonSerializer.SerializeAsync(
            stream,
            document,
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping },
            cancellationToken);
    }

    private ExportDocument ReadSafeExport(CancellationToken cancellationToken)
    {
        using var connection = _database.Open();
        return new ExportDocument(
            3,
            ReadRows(connection, """
                SELECT todo_id, title, description, priority, due_at_utc, status,
                       created_at_utc, updated_at_utc, completed_at_utc
                FROM todo_items ORDER BY created_at_utc, todo_id
                """, cancellationToken),
            ReadRows(connection, """
                SELECT step_id, todo_id, title, is_completed, sort_order
                FROM todo_steps ORDER BY todo_id, sort_order, step_id
                """, cancellationToken),
            ReadRows(connection, """
                SELECT preset_id, kind, focus_seconds, break_seconds, cycles, updated_at_utc
                FROM focus_presets ORDER BY preset_id
                """, cancellationToken),
            ReadRows(connection, """
                SELECT session_id, status, focus_seconds, break_seconds, total_cycles, current_cycle,
                       phase, remaining_seconds, phase_elapsed_seconds, servant_id, started_at_utc, updated_at_utc
                FROM focus_sessions ORDER BY started_at_utc, session_id
                """, cancellationToken));
    }

    private static List<IReadOnlyDictionary<string, object?>> ReadRows(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = reader.IsDBNull(index) ? null : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    private sealed record ExportDocument(
        int ExportVersion,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> Todos,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> TodoSteps,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> FocusPresets,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> FocusSessions)
    {
        public IDictionary<string, object?> ToJsonObject() => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["export_version"] = ExportVersion,
            ["todos"] = Todos,
            ["todo_steps"] = TodoSteps,
            ["focus_presets"] = FocusPresets,
            ["focus_sessions"] = FocusSessions,
        };
    }
}
