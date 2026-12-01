using FgoPet.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FgoPet.Infrastructure.Tests.Persistence;

public sealed class RuntimeDatabaseTests : IDisposable
{
    private readonly string _path;

    public RuntimeDatabaseTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"fgo-runtime-{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = _path + suffix;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void Migrate_creates_schema_version_one_and_is_repeatable()
    {
        var database = new RuntimeDatabase(_path);
        new RuntimeDatabaseMigrator(database).Migrate();
        new RuntimeDatabaseMigrator(database).Migrate();

        using var connection = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, Scalar<long>(connection,
            "SELECT version FROM schema_migrations ORDER BY version DESC LIMIT 1"));
        foreach (var table in new[]
                 {
                     "focus_presets", "focus_sessions", "runtime_events",
                     "timeline_entries", "servant_bonds", "bond_ledger",
                     "conversations", "chat_messages", "conversation_summaries",
                     "memory_candidates", "memories", "memory_search", "content_bindings",
                     "todo_items", "agent_executions", "agent_event_receipts",
                     "todo_steps",
                     "agent_connections", "agent_project_targets", "work_archives", "work_archive_items",
                     "long_work_archives", "agent_archive_batches", "agent_archive_items", "agent_project_snapshots",
                 })
        {
            Assert.Equal(1L, Scalar<long>(connection,
                $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{table}'"));
        }
    }

    [Fact]
    public void Memory_search_migration_rolls_back_and_indexes_enabled_legacy_rows_on_retry()
    {
        var database = new RuntimeDatabase(_path);
        CreateLegacy(database, 16);
        using (var connection = database.Open())
        {
            Execute(connection, """
                INSERT INTO memories(memory_id,servant_id,memory_text,is_enabled,created_at_utc,updated_at_utc)
                VALUES('legacy-enabled','fixture','校准模组',1,'2026-01-01T00:00:00Z','2026-01-01T00:00:00Z'),
                      ('legacy-disabled','fixture','校准模组',0,'2026-01-01T00:00:00Z','2026-01-01T00:00:00Z');
                CREATE TRIGGER fail_memory_search_migration BEFORE INSERT ON schema_migrations
                WHEN new.version=17 BEGIN SELECT RAISE(ABORT,'fixture'); END;
                """);
        }

        var migrator = new RuntimeDatabaseMigrator(database);
        Assert.Throws<SqliteException>(migrator.Migrate);
        using (var connection = database.Open())
        {
            Assert.Equal(16L, RuntimeDatabaseMigrator.ReadVersion(connection));
            Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM sqlite_schema WHERE name LIKE 'memory_search%'"));
            Execute(connection, "DROP TRIGGER fail_memory_search_migration");
        }
        migrator.Migrate();
        migrator.Migrate();

        using var verify = database.Open();
        Assert.Equal(2L, Scalar<long>(verify, "SELECT COUNT(*) FROM memories WHERE memory_text='校准模组'"));
        Assert.Equal("legacy-enabled", Scalar<string>(verify, """
            SELECT memory_id FROM memory_search JOIN memory_search_keys ON search_id=memory_search.rowid
            WHERE memory_search MATCH '校准模组';
            """));
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM memory_search WHERE memory_search MATCH '校准模组'"));
    }

    [Fact]
    public void Two_layer_migration_preserves_legacy_confirmation_version_and_enabled_state()
    {
        var database = new RuntimeDatabase(_path);
        CreateLegacy(database, 17);
        using (var connection = database.Open())
        {
            Execute(connection, """
                INSERT INTO memories(memory_id,servant_id,memory_text,is_enabled,version,created_at_utc,updated_at_utc)
                VALUES('legacy','fixture','fixture memory',0,3,'2026-01-01T00:00:00Z','2026-01-01T00:00:00Z');
                """);
        }
        new RuntimeDatabaseMigrator(database).Migrate();
        using var migrated = database.Open();
        Assert.Equal("Confirmed:Semantic:3:0", Scalar<string>(migrated, """
            SELECT verification || ':' || content_type || ':' || version || ':' || is_enabled
            FROM memories WHERE memory_id='legacy';
            """));
    }

    [Fact]
    public void Migration_11_adds_empty_steps_without_rewriting_legacy_description()
    {
        var database = new RuntimeDatabase(_path);
        CreateLegacy(database, 10);

        using (var connection = database.Open())
        {
            Execute(connection, "INSERT INTO todo_items(todo_id, title, description, priority, due_at_utc, status, created_at_utc, updated_at_utc, completed_at_utc) VALUES('legacy', 'Legacy', '1. Keep this text\n2. Do not convert', 'normal', NULL, 'planned', '2026-09-13T00:00:00Z', '2026-09-13T00:00:00Z', NULL)");


        }

        new RuntimeDatabaseMigrator(database).Migrate();

        using var verify = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, Scalar<long>(verify, "SELECT MAX(version) FROM schema_migrations"));
        Assert.Equal(0L, Scalar<long>(verify, "SELECT COUNT(*) FROM todo_steps"));
        Assert.Equal("1. Keep this text\n2. Do not convert", Scalar<string>(verify, "SELECT description FROM todo_items WHERE todo_id='legacy'"));
    }

    [Fact]
    public void Migrate_archives_a_corrupt_database_before_recreating_it()
    {
        File.WriteAllText(_path, "not a sqlite database");
        var database = new RuntimeDatabase(_path);

        new RuntimeDatabaseMigrator(database).Migrate();

        Assert.True(File.Exists(_path));
        Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(_path)!, Path.GetFileName(_path) + ".corrupt-*"));
        using var connection = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, Scalar<long>(connection,
            "SELECT version FROM schema_migrations ORDER BY version DESC LIMIT 1"));
    }

    [Fact]
    public void Migrate_upgrades_the_prior_agent_schema_with_reconciliation_and_archive_tables()
    {
        var database = new RuntimeDatabase(_path);
        CreateLegacy(database, 6);
        using (var connection = database.Open())
        {
            Execute(connection, """
                INSERT INTO agent_executions(
                  execution_id, todo_id, source_type, source_instance, task_id, dispatch_request_id,
                  status, started_at_utc, updated_at_utc, ended_at_utc)
                VALUES(
                  'legacy-execution', 'legacy-todo', 'codex', 'legacy-instance', 'legacy-task', 'legacy-dispatch',
                  'failed', '2026-08-30T08:01:00.0000000+00:00', '2026-08-30T08:03:00.0000000+00:00', '2026-08-30T08:03:00.0000000+00:00');
                INSERT INTO agent_event_receipts(
                  source_type, source_instance, task_id, sequence, event_type, occurred_at_utc, is_private)
                VALUES('codex', 'legacy-instance', 'legacy-task', 2, 'task_failed', '2026-08-30T08:03:00.0000000+00:00', 0);
                """);
        }

        new RuntimeDatabaseMigrator(database).Migrate();

        using var verify = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, Scalar<long>(verify, "SELECT MAX(version) FROM schema_migrations"));
        Assert.Equal(1L, Scalar<long>(verify,
            "SELECT COUNT(*) FROM pragma_table_info('agent_executions') WHERE name='previous_execution_id'"));
        Assert.Equal(1L, Scalar<long>(verify,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='agent_archive_batches'"));
        Assert.Equal(1L, Scalar<long>(verify,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='agent_archive_items'"));
        using (var execution = verify.CreateCommand())
        {
            execution.CommandText = """
                SELECT execution_id, todo_id, source_type, source_instance, task_id, dispatch_request_id,
                       status, started_at_utc, updated_at_utc, ended_at_utc, previous_execution_id
                FROM agent_executions
                WHERE execution_id='legacy-execution'
                """;
            using var reader = execution.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("legacy-execution", reader.GetString(0));
            Assert.Equal("legacy-todo", reader.GetString(1));
            Assert.Equal("codex", reader.GetString(2));
            Assert.Equal("legacy-instance", reader.GetString(3));
            Assert.Equal("legacy-task", reader.GetString(4));
            Assert.Equal("legacy-dispatch", reader.GetString(5));
            Assert.Equal("failed", reader.GetString(6));
            Assert.Equal("2026-08-30T08:01:00.0000000+00:00", reader.GetString(7));
            Assert.Equal("2026-08-30T08:03:00.0000000+00:00", reader.GetString(8));
            Assert.Equal("2026-08-30T08:03:00.0000000+00:00", reader.GetString(9));
            Assert.True(reader.IsDBNull(10));
        }
        using (var receipt = verify.CreateCommand())
        {
            receipt.CommandText = """
                SELECT source_type, source_instance, task_id, sequence, event_type, occurred_at_utc, is_private
                FROM agent_event_receipts
                WHERE source_type='codex' AND source_instance='legacy-instance' AND task_id='legacy-task' AND sequence=2
                """;
            using var reader = receipt.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("codex", reader.GetString(0));
            Assert.Equal("legacy-instance", reader.GetString(1));
            Assert.Equal("legacy-task", reader.GetString(2));
            Assert.Equal(2L, reader.GetInt64(3));
            Assert.Equal("task_failed", reader.GetString(4));
            Assert.Equal("2026-08-30T08:03:00.0000000+00:00", reader.GetString(5));
            Assert.Equal(0, reader.GetInt32(6));
        }
        foreach (var column in new[] { "batch_id", "created_at_utc", "state", "batch_sha256", "safe_error", "completed_at_utc" })
        {
            Assert.Equal(1L, Scalar<long>(verify,
                $"SELECT COUNT(*) FROM pragma_table_info('agent_archive_batches') WHERE name='{column}'"));
        }
        foreach (var column in new[] { "batch_id", "execution_id", "source_type", "source_instance", "task_id", "dispatch_request_id", "final_sequence", "final_status", "ended_at_utc", "summary_sha256" })
        {
            Assert.Equal(1L, Scalar<long>(verify,
                $"SELECT COUNT(*) FROM pragma_table_info('agent_archive_items') WHERE name='{column}'"));
        }
    }

    [Fact]
    public void Open_enables_foreign_keys_wal_and_busy_timeout()
    {
        var database = new RuntimeDatabase(_path);
        using var connection = database.Open();

        Assert.Equal(1L, Scalar<long>(connection, "PRAGMA foreign_keys"));
        Assert.Equal("wal", Scalar<string>(connection, "PRAGMA journal_mode"));
        Assert.Equal(5000L, Scalar<long>(connection, "PRAGMA busy_timeout"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_during_uncommitted_schema_change_keeps_connections_isolated(bool pooling)
    {
        var database = new RuntimeDatabase(_path, pooling);
        using var owner = database.Open();
        using var transaction = owner.BeginTransaction();
        using (var create = owner.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText = "CREATE TABLE pending_schema(value INTEGER)";
            create.ExecuteNonQuery();
        }

        // Keep the schema write transaction open: shared-cache preparation fails here.
        // A separate WAL reader must open successfully without seeing uncommitted DDL.
        using var reader = database.Open();
        Assert.Equal(0L, Scalar<long>(reader,
            "SELECT COUNT(*) FROM sqlite_master WHERE name='pending_schema'"));
        Assert.Equal(1L, Scalar<long>(reader, "PRAGMA foreign_keys"));
        Assert.Equal("wal", Scalar<string>(reader, "PRAGMA journal_mode"));

        transaction.Commit();
        Assert.Equal(1L, Scalar<long>(reader,
            "SELECT COUNT(*) FROM sqlite_master WHERE name='pending_schema'"));
    }

    [Fact]
    public void Open_initialization_failure_releases_nonpooled_file_handle_without_changing_data()
    {
        var invalidDatabase = System.Text.Encoding.UTF8.GetBytes("synthetic invalid sqlite database");
        File.WriteAllBytes(_path, invalidDatabase);
        var database = new RuntimeDatabase(_path, pooling: false);

        var error = Assert.Throws<SqliteException>(() => database.Open());

        Assert.Equal(26, error.SqliteErrorCode); // SQLITE_NOTADB, not a lock or constraint error.
        // No GC or pool clearing: Open must release its own failed connection before throwing.
        using var exclusive = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
        var preserved = new byte[invalidDatabase.Length];
        exclusive.ReadExactly(preserved);
        Assert.Equal(invalidDatabase, preserved);
        Assert.Equal(invalidDatabase.Length, exclusive.Length);
    }

    [Fact]
    public void Enforces_partial_unique_index_on_the_current_session()
    {
        var database = new RuntimeDatabase(_path);
        new RuntimeDatabaseMigrator(database).Migrate();
        using var connection = database.Open();

        Execute(connection, "INSERT INTO focus_sessions VALUES('s1','focusing',1500,300,4,1,'focus',1500,0,'mash','2026-08-27T09:00:00Z','2026-08-27T09:00:00Z',1)");

        Assert.Throws<SqliteException>(() => Execute(connection,
            "INSERT INTO focus_sessions VALUES('s2','paused_focus',1500,300,4,1,'focus',1400,100,'mash','2026-08-27T09:00:00Z','2026-08-27T09:05:00Z',1)"));
        // Multiple non-current rows are allowed.
        Execute(connection, "INSERT INTO focus_sessions VALUES('s3','idle',1500,300,4,1,'focus',0,0,'mash','2026-08-26T09:00:00Z','2026-08-26T09:25:00Z',0)");
        Execute(connection, "INSERT INTO focus_sessions VALUES('s4','idle',1500,300,4,1,'focus',0,0,'mash','2026-08-25T09:00:00Z','2026-08-25T09:25:00Z',0)");
        Assert.Equal(3L, Scalar<long>(connection, "SELECT COUNT(*) FROM focus_sessions"));
    }

    [Fact]
    public void Foreign_keys_cascade_checks_apply_to_timeline_and_ledger()
    {
        var database = new RuntimeDatabase(_path);
        new RuntimeDatabaseMigrator(database).Migrate();
        using var connection = database.Open();

        Execute(connection, "INSERT INTO runtime_events(event_id, session_id, type, occurred_at_utc, cycle_number, phase, servant_id, elapsed_seconds, effective_seconds, priority, schema_version, payload_json) VALUES('e1','s1','focus_completed','2026-08-27T09:25:00Z',1,'focus','mash',1500,1500,2,1,NULL)");
        Assert.Throws<SqliteException>(() => Execute(connection,
            "INSERT INTO timeline_entries VALUES('t1','missing-event','2026-08-27T09:25:00Z','focus_completed','mash',1500,1500,NULL)"));
        Assert.Throws<SqliteException>(() => Execute(connection,
            "INSERT INTO bond_ledger VALUES('l1','missing-event','mash',1500,'2026-08-27T09:25:00Z')"));
    }

    [Fact]
    public void A_failed_migration_leaves_no_migration_row()
    {
        var database = new RuntimeDatabase(_path);
        new RuntimeDatabaseMigrator(database).Migrate();
        using var connection = database.Open();
        var before = Scalar<long>(connection, "SELECT MAX(version) FROM schema_migrations");

        var badScript = new Migration(before + 1, "CREATE TABLE doomed(id INTEGER); SELECT * FROM no_such_table;");
        // Replays the migrator logic against a deliberately failing script.
        using var transaction = connection.BeginTransaction();
        try
        {
            using var command = new SqliteCommand(badScript.Sql, connection, transaction);
            command.ExecuteNonQuery();
            transaction.Commit();
        }
        catch (SqliteException)
        {
            transaction.Rollback();
        }

        Assert.Equal(before, Scalar<long>(connection, "SELECT MAX(version) FROM schema_migrations"));
        Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='doomed'"));
    }

    [Fact]
    public void An_unsupported_future_version_throws_without_modifying_the_file()
    {
        var database = new RuntimeDatabase(_path);
        new RuntimeDatabaseMigrator(database).Migrate();

        using (var connection = database.Open())
        {
            using var bump = connection.CreateCommand();
            bump.CommandText = "INSERT INTO schema_migrations(version, applied_at_utc) VALUES(99, '2026-08-27T00:00:00Z')";
            bump.ExecuteNonQuery();
        }

        Assert.Throws<RuntimeDatabaseVersionException>(() => new RuntimeDatabaseMigrator(database).Migrate());

        using var verify = database.Open();
        Assert.Equal(99L, Scalar<long>(verify, "SELECT MAX(version) FROM schema_migrations"));
        Assert.Equal(0L, Scalar<long>(verify,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='future_table'"));
    }

    internal static void CreateLegacy(RuntimeDatabase database, int version)
    {
        // Construct the complete historical schema, not a partial table fixture that
        // incorrectly claims a newer schema version.
        var migrations = (IReadOnlyList<Migration>)typeof(RuntimeDatabaseMigrator).GetField("Migrations",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        using var connection = database.Open();
        RuntimeDatabaseMigrator.ReadVersion(connection);
        foreach (var migration in migrations.Where(item => item.Version <= version))
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = migration.Sql;
            command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO schema_migrations VALUES($version,'2026-09-23T00:00:00Z')";
            command.Parameters.AddWithValue("$version", migration.Version);
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Older_schemas_preserve_memories_as_legacy_general_and_never_activate_old_concatenated_summaries(int schema)
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        CreateLegacy(database, schema);
        using (var connection = database.Open())
        {
            Execute(connection, "INSERT INTO conversations(conversation_id,servant_id,created_at_utc,updated_at_utc,status) VALUES('old','mash','2026-09-23','2026-09-23','active')");
            Execute(connection, "INSERT INTO memories VALUES('memory','mash','已确认的旧偏好',1,NULL,'2026-09-23','2026-09-23')");
            Execute(connection, "INSERT INTO conversation_summaries(summary_id,conversation_id,servant_id,summary_text,covered_through_sequence,created_at_utc,updated_at_utc,covered_through_message_id) VALUES('summary','old','mash','旧拼接摘要',1,'2026-09-23','2026-09-23','old-message')");
        }
        new RuntimeDatabaseMigrator(database).Migrate();
        using var verify = database.Open();
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM memories WHERE memory_id='memory' AND project_id IS NULL AND origin_message_id IS NULL AND version=1 AND is_enabled=1"));
        Assert.Equal("已确认的旧偏好", Scalar<string>(verify, "SELECT memory_text FROM memories WHERE memory_id='memory'"));
        Assert.Equal(0L, Scalar<long>(verify, "SELECT COUNT(*) FROM conversation_contexts"));
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM conversation_summaries"));
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM memory_write_state WHERE length(generation)>0"));
    }

    [Fact]
    public void Migration_12_indexes_legacy_messages_without_assigning_a_project()
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        CreateLegacy(database, 11);
        using (var connection = database.Open())
        {
            Execute(connection, "INSERT INTO conversations VALUES('old','mash','2026-09-23','2026-09-23','active',NULL)");
            Execute(connection, "INSERT INTO chat_messages VALUES('m1','old','mash',1,'user','旧的导师面谈','completed','2026-09-23',NULL)");
        }
        new RuntimeDatabaseMigrator(database).Migrate();
        using var verify = database.Open();
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM conversations WHERE project_id IS NULL AND project_label IS NULL"));
        Assert.Equal(1L, Scalar<long>(verify, "SELECT COUNT(*) FROM chat_message_search WHERE chat_message_search MATCH '导师面谈'"));
    }

    [Fact]
    public void Migration_12_failure_rolls_back_columns_and_version_then_can_retry()
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        CreateLegacy(database, 11);
        using (var connection = database.Open()) Execute(connection, "CREATE TABLE chat_message_search(conflict INTEGER)");
        Assert.Throws<SqliteException>(() => new RuntimeDatabaseMigrator(database).Migrate());
        using (var verify = database.Open())
        {
            Assert.Equal(11L, Scalar<long>(verify, "SELECT MAX(version) FROM schema_migrations"));
            Assert.Equal(0L, Scalar<long>(verify, "SELECT COUNT(*) FROM pragma_table_info('conversations') WHERE name='project_id'"));
            Execute(verify, "DROP TABLE chat_message_search");
        }
        new RuntimeDatabaseMigrator(database).Migrate();
        using var final = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, RuntimeDatabaseMigrator.ReadVersion(final));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(15)]
    public void Larger_summary_migration_preserves_active_projection_and_foreign_keys(int schema)
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        if (schema > 0) CreateLegacy(database, schema);
        else new RuntimeDatabaseMigrator(database).Migrate();
        SeedActiveSummary(database);
        new RuntimeDatabaseMigrator(database).Migrate();
        new RuntimeDatabaseMigrator(database).Migrate();
        using var connection = database.Open();
        Assert.Equal("original summary", Scalar<string>(connection, "SELECT summary_text FROM conversation_summaries"));
        Assert.Equal("fingerprint", Scalar<string>(connection, "SELECT prefix_fingerprint FROM conversation_contexts"));
        Assert.Equal(3L, Scalar<long>(connection, "SELECT projection_revision FROM conversation_contexts"));
        Assert.Equal("original message", Scalar<string>(connection, "SELECT text FROM chat_messages"));
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE conversation_summaries SET summary_text=$text";
        update.Parameters.AddWithValue("$text", new string('x', 65536));
        Assert.Equal(1, update.ExecuteNonQuery());
        update.Parameters["$text"].Value = new string('x', 65537);
        Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());
        Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Contains("old.text IS NOT new.text", Scalar<string>(connection, "SELECT sql FROM sqlite_schema WHERE type='trigger' AND name='chat_message_search_update'"));
        Execute(connection, "DELETE FROM conversations WHERE conversation_id='compact-old'");
        Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM conversation_summaries"));
        Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM conversation_contexts"));
    }

    [Fact]
    public void Larger_summary_migration_failure_restores_old_tables_and_can_retry()
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        CreateLegacy(database, 15);
        SeedActiveSummary(database);
        using (var connection = database.Open())
            Execute(connection, "CREATE TRIGGER fail_summary_migration BEFORE INSERT ON schema_migrations WHEN new.version=16 BEGIN SELECT RAISE(ABORT,'fixture'); END");
        Assert.Throws<SqliteException>(() => new RuntimeDatabaseMigrator(database).Migrate());
        using (var connection = database.Open())
        {
            Assert.Equal(15L, RuntimeDatabaseMigrator.ReadVersion(connection));
            Assert.Equal("original summary", Scalar<string>(connection, "SELECT summary_text FROM conversation_summaries"));
            Assert.Equal("fingerprint", Scalar<string>(connection, "SELECT prefix_fingerprint FROM conversation_contexts"));
            Assert.Equal(0L, Scalar<long>(connection, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
            Execute(connection, "DROP TRIGGER fail_summary_migration");
        }
        new RuntimeDatabaseMigrator(database).Migrate();
        using var final = database.Open();
        Assert.Equal(RuntimeDatabaseMigrator.CurrentSchemaVersion, RuntimeDatabaseMigrator.ReadVersion(final));
        Assert.Equal(1L, Scalar<long>(final, "SELECT COUNT(*) FROM conversation_contexts"));
    }

    private static void SeedActiveSummary(RuntimeDatabase database)
    {
        using var connection = database.Open();
        Execute(connection, """
            INSERT INTO conversations(conversation_id,servant_id,created_at_utc,updated_at_utc,status)
              VALUES('compact-old','mash','2026-09-23','2026-09-23','active');
            INSERT INTO chat_messages(message_id,conversation_id,servant_id,sequence,role,text,status,created_at_utc)
              VALUES('original','compact-old','mash',1,'user','original message','completed','2026-09-23');
            INSERT INTO conversation_summaries(summary_id,conversation_id,servant_id,summary_text,covered_through_sequence,created_at_utc,updated_at_utc,covered_through_message_id)
              VALUES('summary','compact-old','mash','original summary',1,'2026-09-23','2026-09-23','original');
            INSERT INTO conversation_contexts VALUES('compact-old','summary',3,1,1,'original','fingerprint','route',1000,100,'2026-09-23');
            """);
    }

    private static T Scalar<T>(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
