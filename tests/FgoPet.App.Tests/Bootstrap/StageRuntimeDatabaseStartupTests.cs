using System.IO;
using FgoPet.App.Bootstrap;
using FgoPet.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageRuntimeDatabaseStartupTests
{
    [Fact]
    public void Stage_startup_preserves_legacy_memory_rows_and_write_state()
    {
        var root = Directory.CreateTempSubdirectory("stage-startup-");
        try
        {
            var database = new RuntimeDatabase(Path.Combine(root.FullName, "runtime.db"), pooling: false);
            new RuntimeDatabaseMigrator(database).Migrate();
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO memories(memory_id, servant_id, memory_text, is_enabled, created_at_utc, updated_at_utc)
                VALUES('fixture', 'mash', 'fixture memory', 1, '2026-01-01', '2026-01-01');
                UPDATE memory_write_state SET generation = 'fixture-session', revision = 17;
                """;
            command.ExecuteNonQuery();

            var services = new ServiceCollection().AddFgoPet([], useStageDesktop: true);
            services.AddSingleton(database);
            using var provider = services.BuildServiceProvider();
            var startup = provider.GetRequiredService<IRuntimeDatabaseMigrator>();
            startup.Migrate();
            startup.Migrate();

            command.CommandText = "SELECT memory_text FROM memories WHERE memory_id = 'fixture'";
            Assert.Equal("fixture memory", command.ExecuteScalar());
            command.CommandText = "SELECT generation || ':' || revision FROM memory_write_state WHERE singleton_id = 1";
            Assert.Equal("fixture-session:17", command.ExecuteScalar());
            command.CommandText = "SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name IN ('focus_sessions', 'todo_items')";
            Assert.Equal(2L, command.ExecuteScalar());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
