using System.IO;
using System.IO.Compression;
using System.Text.Json;
using FgoPet.App.Privacy;
using FgoPet.App.Stage;
using FgoPet.Character.Settings;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Settings;
using FgoPet.Kernel.Companion;
using FgoPet.SettingsHost;
using FgoPet.StageRpc;
using Xunit;

namespace FgoPet.App.Tests.Privacy;

public sealed class UserDataControlTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fgo-stage-privacy-{Guid.NewGuid():N}.db");
    private readonly string _exportPath = Path.Combine(Path.GetTempPath(), $"fgo-stage-export-{Guid.NewGuid():N}.zip");

    [Fact]
    public async Task Export_includes_stage_profile_and_mirrors_without_transport_or_audio_paths()
    {
        using var sandbox = new StageExportSandbox();
        const string roleId = "official.mash";
        var profiles = new JsonCompanionProfileStore(sandbox.Path);
        var profile = profiles.Read(roleId);
        Assert.True(profiles.TrySave(profile with { IdentityOverlay = new("前辈", null) }, profile.Revision));
        var mirrors = new StageOfflineMirrors(sandbox.Path);
        var created = DateTimeOffset.UtcNow;
        mirrors.ReplaceJournal(roleId, [JsonSerializer.SerializeToElement(new
        {
            id = "memo_01", roleId, chapter = "memo", title = "备忘", bodyMarkdown = "记得喝水",
            updatedAtUtc = created, adapterPrivate = "journal-secret-fixture",
        })]);
        mirrors.ReplaceLetters(roleId, new("adapter", "main:" + roleId, 1,
            [new("letter_01", "近况", "一条信笺", "sealed", created, 1, Turns: [JsonSerializer.SerializeToElement(new
            {
                turnId = "turn_01", role = "assistant", modality = "text", text = "请休息一会儿",
                audioRef = new { filePath = "local-audio-path-fixture" }, createdAtUtc = created,
            })])]));
        var runtime = Directory.CreateDirectory(Path.Combine(sandbox.Path, "runtime"));
        File.WriteAllText(Path.Combine(runtime.FullName, "stage-endpoint.json"), "bearer-token-fixture");
        var exporter = new UserDataExportService(CreateDatabase(), new ApplicationSettingsCoordinator(new JsonSettingsDocumentStore(sandbox.Path)), stageData: new StagePortableData(() => sandbox.Path));
        await exporter.ExportAsync(_exportPath, CancellationToken.None);

        using var zip = ZipFile.OpenRead(_exportPath);
        using var input = zip.GetEntry("data.json")!.Open();
        using var reader = new StreamReader(input);
        var exported = await reader.ReadToEndAsync();
        Assert.Contains("前辈", exported);
        Assert.Contains("记得喝水", exported);
        Assert.Contains("请休息一会儿", exported);
        Assert.Contains("\"focus_sessions\"", exported);
        Assert.Contains("\"relationshipProfile\"", exported);
        Assert.DoesNotContain("journal-secret-fixture", exported);
        Assert.DoesNotContain("local-audio-path-fixture", exported);
        Assert.DoesNotContain("bearer-token-fixture", exported);
    }

    private sealed class StageExportSandbox : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("fgo-stage-export-");
        public string Path => folder.FullName;
        public void Dispose() => folder.Delete(recursive: true);
    }

    [Fact]
    public async Task Deleting_stage_data_preserves_legacy_memories()
    {
        using var sandbox = new StageExportSandbox();
        var database = CreateDatabase();
        var settings = new ApplicationSettingsCoordinator(new JsonSettingsDocumentStore(sandbox.Path));
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO focus_presets VALUES('fixture','builtin',300,60,1,'2026-01-01');
            INSERT INTO memories(memory_id,servant_id,memory_text,is_enabled,created_at_utc,updated_at_utc)
            VALUES('legacy','mash','synthetic legacy memory',1,'2026-01-01','2026-01-01');
            """;
        command.ExecuteNonQuery();

        await new UserDataDeletionService(database, settings, new AppMaintenanceCoordinator()).DeleteAllAsync(CancellationToken.None);

        command.CommandText = "SELECT count(*) FROM focus_presets";
        Assert.Equal(0L, command.ExecuteScalar());
        command.CommandText = "SELECT memory_text FROM memories WHERE memory_id='legacy'";
        Assert.Equal("synthetic legacy memory", command.ExecuteScalar());
    }

    private RuntimeDatabase CreateDatabase()
    {
        var database = new RuntimeDatabase(_path, pooling: false);
        new RuntimeDatabaseMigrator(database).Migrate();
        return database;
    }

    public void Dispose()
    {
        foreach (var path in new[] { _path, _path + "-wal", _path + "-shm", _exportPath })
            File.Delete(path);
    }
}
