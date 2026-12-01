using System.IO;
using FgoPet.Core.Backup;
using FgoPet.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FgoPet.Infrastructure.Backup;

/// <summary>Imports and clears only the SQLite rows owned by the Stage desk kit.</summary>
internal static class StageRuntimeData
{
    private const string FocusEvents = "type IN ('focus_started','focus_completed','focus_stopped','cycle_completed','bond_level_up')";
    private static readonly (string Name, string Filter)[] Tables =
    [
        ("focus_presets", "1"), ("focus_sessions", "1"), ("servant_bonds", "1"),
        ("runtime_events", FocusEvents),
        ("timeline_entries", $"source_event_id IN (SELECT event_id FROM {{schema}}.runtime_events WHERE {FocusEvents})"),
        ("bond_ledger", $"source_event_id IN (SELECT event_id FROM {{schema}}.runtime_events WHERE {FocusEvents})"),
        ("todo_items", "1"), ("todo_steps", "1"),
    ];

    internal static void Replace(RuntimeDatabase target, string? sourcePath, CancellationToken cancellationToken)
    {
        using var connection = target.Open();
        using var command = connection.CreateCommand();
        using var transaction = connection.BeginTransaction(deferred: true);
        command.Transaction = transaction;
        foreach (var (name, filter) in Tables.Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            command.CommandText = $"DELETE FROM main.{name} WHERE {filter.Replace("{schema}", "main")}";
            command.ExecuteNonQuery();
        }

        if (sourcePath is not null)
        {
            using var source = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.GetFullPath(sourcePath), Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            }.ToString());
            source.Open();
            using var query = source.CreateCommand();
            query.CommandText = "PRAGMA trusted_schema=OFF";
            query.ExecuteNonQuery();
            foreach (var (name, filter) in Tables)
            {
                cancellationToken.ThrowIfCancellationRequested();
                query.CommandText = "SELECT count(*) FROM sqlite_schema WHERE name=$name AND type='table' AND sql LIKE 'CREATE TABLE %'";
                query.Parameters.AddWithValue("$name", name);
                if (query.ExecuteScalar() is not 1L)
                    throw new BackupException(BackupFailureCode.DatabaseInvalid, "Backup is missing a Stage database table.");
                query.Parameters.Clear();
                command.CommandText = $"SELECT name FROM pragma_table_info('{name}', 'main') ORDER BY cid";
                var columns = new List<string>();
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) columns.Add("\"" + reader.GetString(0).Replace("\"", "\"\"") + "\"");
                var fields = string.Join(", ", columns);
                query.CommandText = $"SELECT {fields} FROM {name} WHERE {filter.Replace("{schema}", "main")}";
                using var rows = query.ExecuteReader();
                command.Parameters.Clear();
                var values = Enumerable.Range(0, columns.Count)
                    .Select(i => command.Parameters.AddWithValue($"$value{i}", DBNull.Value)).ToArray();
                command.CommandText = $"INSERT INTO main.{name} ({fields}) VALUES ({string.Join(", ", values.Select(value => value.ParameterName))})";
                while (rows.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (var i = 0; i < values.Length; i++) values[i].Value = rows.GetValue(i);
                    command.ExecuteNonQuery();
                }
                command.Parameters.Clear();
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }
}
