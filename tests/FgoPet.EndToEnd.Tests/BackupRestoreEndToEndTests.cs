using System.IO;
using FgoPet.App.Privacy;
using FgoPet.Character.Settings;
using FgoPet.Core.Backup;
using FgoPet.Core.Settings;
using FgoPet.Infrastructure.Backup;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Settings;
using FgoPet.SettingsHost;
using Xunit;

namespace FgoPet.EndToEnd.Tests;

public sealed class BackupRestoreEndToEndTests
{
    [Fact]
    public async Task A_clean_Stage_install_restores_the_validated_backup_on_restart()
    {
        var root = Directory.CreateTempSubdirectory("wp5-stage-backup-");
        try
        {
            var source = new LocalStage(root.CreateSubdirectory("source").FullName);
            new RuntimeDatabaseMigrator(source.Database).Migrate();
            ((ICharacterSettingsStore)source.Settings).Save(CharacterSettings.Defaults with
            {
                UserProfile = new UserProfile("Stage backup fixture"),
            });
            using (var db = source.Database.Open())
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO focus_presets VALUES('fixture','builtin',300,60,1,'2026-01-01')";
                cmd.ExecuteNonQuery();
            }
            var token = CancellationToken.None;
            var archive = Path.Combine(root.FullName, "stage" + BackupFormat.Extension);
            await source.Backup.CreateAsync(archive, token);
            var clean = new LocalStage(root.CreateSubdirectory("clean").FullName);
            var reader = new PrivateBackupReader();
            var pending = new PendingBackupRestoreService(clean.Root, clean.Settings, reader);
            await pending.PrepareAsync(archive, token);
            Assert.False(File.Exists(clean.Database.DatabasePath));

            var restore = new PrivateBackupRestoreService(clean.Database, clean.Settings, clean.Packages,
                clean.Backup, reader, new AppMaintenanceCoordinator(), clean.Root, TimeProvider.System);
            var outcome = await pending.ApplyBeforeStartupAsync(restore, token);
            Assert.Equal(BackupRestoreStatus.Restored, outcome?.Status);
            Assert.Equal("Stage backup fixture", ((ICharacterSettingsStore)clean.Settings).Load().UserProfile?.DisplayName);
            using var target = clean.Database.Open();
            using var query = target.CreateCommand();
            query.CommandText = "SELECT count(*) FROM focus_presets WHERE preset_id='fixture'";
            Assert.Equal(1L, query.ExecuteScalar());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class LocalStage(string root)
    {
        public string Root { get; } = root;
        public RuntimeDatabase Database { get; } = new(Path.Combine(root, "runtime.db"), pooling: false);
        public ApplicationSettingsCoordinator Settings { get; } = new(new JsonSettingsDocumentStore(root));
        public JsonPackIndexStore Packages { get; } = new(root);
        public PrivateBackupService Backup => new(Database, Settings, Packages,
            new RuntimeDatabaseSnapshotService(Database), TimeProvider.System, "1.0.0");
    }
}
