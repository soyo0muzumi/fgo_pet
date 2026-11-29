using System.IO.Compression;
using System.IO;
using System.Text;
using System.Text.Json;
using FgoPet.App.Stage;
using FgoPet.App.Privacy;
using FgoPet.Character.Settings;
using FgoPet.Core.Agents;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Memory;
using FgoPet.Core.Portraits;
using FgoPet.Core.Settings;
using FgoPet.Core.Speech;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Secrets;
using FgoPet.Memory.Settings;
using FgoPet.Platform.Settings;
using FgoPet.SettingsHost;
using FgoPet.Speech.Settings;
using FgoPet.UiFoundation.Theming;
using FgoPet.Work.Execution.Settings;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;
using Xunit;

namespace FgoPet.App.Tests.Privacy;

public sealed class UserDataControlTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fgo-phase3-privacy-{Guid.NewGuid():N}.db");
    private readonly string _exportPath = Path.Combine(Path.GetTempPath(), $"fgo-phase3-export-{Guid.NewGuid():N}.zip");

    [Fact]
    public async Task Export_excludes_secrets_prompts_raw_story_and_absolute_paths()
    {
        var database = CreateDatabase();
        var conversations = new SqliteConversationRepository(database);
        var memories = new SqliteMemoryRepository(database);
        var context = new ContentContextKey("800100", "test", "1.0.0", "casual", "p1", "k1");
        conversations.CreateConversation("conversation-1", "800100", context, DateTimeOffset.UtcNow);
        conversations.Append(new ChatMessage("message-1", "conversation-1", "800100", ChatMessageRole.User, "你好", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 1));
        memories.AddCandidate(new MemoryCandidate("candidate-1", "800100", "conversation-1", "可导出的候选", DateTimeOffset.UtcNow));

        await new UserDataExportService(database).ExportAsync(_exportPath, CancellationToken.None);

        using var archive = ZipFile.OpenRead(_exportPath);
        var text = string.Join('\n', archive.Entries.Select(entry =>
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }));
        Assert.Contains("export_version", text);
        Assert.Contains("可导出的候选", text);
        Assert.DoesNotContain("api-key", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prompt", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetFullPath(_path), text, StringComparison.OrdinalIgnoreCase);
    }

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
        var exporter = new UserDataExportService(CreateDatabase(), stageData: new StagePortableData(() => sandbox.Path));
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
    public async Task Deleting_conversation_keeps_approved_memory_but_all_data_deletion_removes_both()
    {
        var database = CreateDatabase();
        var conversations = new SqliteConversationRepository(database);
        var memories = new SqliteMemoryRepository(database);
        var context = new ContentContextKey("800100", "test", "1.0.0", "casual", "p1", "k1");
        conversations.CreateConversation("conversation-1", "800100", context, DateTimeOffset.UtcNow);
        memories.AddCandidate(new MemoryCandidate("candidate-1", "800100", "conversation-1", "已确认记忆", DateTimeOffset.UtcNow));
        memories.ReviewCandidate("candidate-1", "800100", MemoryReviewAction.Approve, null, DateTimeOffset.UtcNow);
        var deletion = new UserDataDeletionService(database, conversations, memories);

        await deletion.DeleteConversationAsync("conversation-1", "800100", CancellationToken.None);

        Assert.Single(memories.ListEnabledMemories("800100"));
        await deletion.DeleteAllAsync(CancellationToken.None);
        Assert.Empty(memories.ListEnabledMemories("800100"));
    }

    [Fact]
    public async Task All_data_deletion_clears_only_dialogue_and_character_user_data()
    {
        var database = CreateDatabase();
        var conversations = new SqliteConversationRepository(database);
        var memories = new SqliteMemoryRepository(database);
        var settings = new ApplicationSettingsCoordinator(new MemoryDocumentStore());
        var character = (ICharacterSettingsStore)settings;
        var dialogue = (IDialogueSettingsStore)settings;
        var memory = (IMemorySettingsStore)settings;
        var speech = (ISpeechSettingsStore)settings;
        var theme = (IThemeSettingsStore)settings;
        var work = (IWorkExecutionSettingsStore)settings;
        character.Save(CharacterSettings.Defaults with
        {
            Selection = new PortraitSelection("official.mash", "casual", "1.0.0"),
            Scale = 0.75,
            Topmost = false,
            AutoCollapseExpandedPanel = false,
            UserProfile = new UserProfile("xqj"),
            PackageSettings = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["mash_kyrielight"] = new Dictionary<string, string> { ["show_status"] = "true" },
            },
            ServantPreferences = new Dictionary<string, ServantPreference>
            {
                ["mash_kyrielight"] = new ServantPreference(AddressMode.UserDefined, "御主"),
            },
        });
        dialogue.Save(new DialogueSettings(
            new ModelConnectionSettings("openai", "https://api.openai.com/v1", "gpt-4o-mini"),
            ShowReasoning: false));
        memory.Save(new MemorySettings(false));
        speech.Save(new SpeechSettings(SpeechConnectionSettings.Defaults with
        {
            Enabled = true,
            AutoReadEnabled = true,
            DoNotDisturb = true,
            Rate = 1.25,
        }));
        theme.Save(new ThemeSettings(AppTheme.ModernGray));
        work.Save(new WorkExecutionSettings(new AgentConnectionSettings(
            Enabled: true,
            SourceEnabled: new Dictionary<string, bool> { ["codex"] = true },
            ProjectAllowlist: new Dictionary<string, IReadOnlyList<AgentProjectTarget>>
            {
                ["codex"] = new[] { new AgentProjectTarget("project-1", "Project") },
            })));
        var credentials = new FakeCredentialStore();
        InsertPhase2Bond(database);
        var deletion = new UserDataDeletionService(database, conversations, memories, credentials, dialogue, character);

        await deletion.DeleteAllAsync(CancellationToken.None);

        var characterAfter = character.Load();
        Assert.Null(characterAfter.UserProfile);
        Assert.Empty(characterAfter.PackageSettings);
        Assert.Empty(characterAfter.ServantPreferences);
        Assert.Equal(new PortraitSelection("official.mash", "casual", "1.0.0"), characterAfter.Selection);
        Assert.Equal(0.75, characterAfter.Scale);
        Assert.False(characterAfter.Topmost);
        Assert.False(characterAfter.AutoCollapseExpandedPanel);

        var dialogueAfter = dialogue.Load();
        Assert.Null(dialogueAfter.ModelConnection);
        Assert.Empty(dialogueAfter.ModelLibrary.Profiles);
        Assert.Null(dialogueAfter.ModelLibrary.Active);
        Assert.False(dialogueAfter.ShowReasoning);
        Assert.False(memory.Load().Enabled);
        Assert.Equal(AppTheme.ModernGray, theme.Load().Theme);
        var speechAfter = speech.Load().Connection;
        Assert.True(speechAfter.Enabled);
        Assert.True(speechAfter.AutoReadEnabled);
        Assert.True(speechAfter.DoNotDisturb);
        Assert.Equal(1.25, speechAfter.Rate);
        var workAfter = work.Load().AgentConnection;
        Assert.True(workAfter.Enabled);
        Assert.True(workAfter.SourceEnabled["codex"]);
        Assert.Equal("project-1", Assert.Single(workAfter.ProjectAllowlist["codex"]).TargetId);
        Assert.Equal(["fgo-pet/provider/openai"], credentials.DeletedTargets);
        Assert.Equal(1L, CountPhase2Bonds(database));
    }

    [Fact]
    public async Task All_data_deletion_removes_credentials_for_every_saved_profile_and_legacy_provider()
    {
        var database = CreateDatabase();
        var conversations = new SqliteConversationRepository(database);
        var memories = new SqliteMemoryRepository(database);
        var settings = new ApplicationSettingsCoordinator(new MemoryDocumentStore());
        var dialogue = (IDialogueSettingsStore)settings;
        var library = new ModelLibrary(
            [
                new ModelProfile("deepseek", "deepseek", "https://api.deepseek.com/v1", [new ModelEntry("deepseek-chat")]),
                new ModelProfile("p-silicon1", "custom-openai-compatible", "https://api.siliconflow.cn/v1", [new ModelEntry("Qwen/Qwen3-32B")]),
                new ModelProfile("p-openrout", "custom-openai-compatible", "https://openrouter.ai/api/v1", [new ModelEntry("openai/gpt-4o-mini")]),
            ],
            new ActiveModelRef("p-silicon1", "Qwen/Qwen3-32B"));
        dialogue.Save(DialogueSettings.FromLibrary(library));
        var credentials = new FakeCredentialStore();
        var deletion = new UserDataDeletionService(
            database,
            conversations,
            memories,
            credentials,
            dialogue,
            providerIds: new FgoPet.Infrastructure.Providers.ProviderCatalog().Providers.Select(item => item.ProviderId));

        await deletion.DeleteAllAsync(CancellationToken.None);

        Assert.Contains("fgo-pet/provider/openai", credentials.DeletedTargets);
        Assert.Contains("fgo-pet/provider/deepseek", credentials.DeletedTargets);
        Assert.Contains("fgo-pet/provider/custom-openai-compatible", credentials.DeletedTargets);
        Assert.Contains("fgo-pet/provider/p-silicon1", credentials.DeletedTargets);
        Assert.Contains("fgo-pet/provider/p-openrout", credentials.DeletedTargets);
        Assert.Empty(dialogue.Load().ModelLibrary.Profiles);
        Assert.Null(dialogue.Load().ModelConnection);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _path, _path + "-wal", _path + "-shm", _exportPath })
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private RuntimeDatabase CreateDatabase()
    {
        var database = TestRuntimeDatabase.Create(_path);
        new RuntimeDatabaseMigrator(database).Migrate();
        return database;
    }

    private static void InsertPhase2Bond(RuntimeDatabase database)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO servant_bonds(servant_id, lifetime_focus_seconds, achieved_level, policy_version, updated_at_utc)
            VALUES('mash_kyrielight', 1500, 1, 'bond-v1', '2026-08-29T00:00:00Z');
            """;
        command.ExecuteNonQuery();
    }

    private static long CountPhase2Bonds(RuntimeDatabase database)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM servant_bonds";
        return (long)command.ExecuteScalar()!;
    }

    private sealed class MemoryDocumentStore : ISettingsDocumentStore
    {
        private string? _document;
        public string Location => "memory://settings.json";
        public string? Read() => _document;
        public void Write(string document) => _document = document;
        public void Quarantine() => _document = null;
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public List<string> DeletedTargets { get; } = new();

        public Task SaveAsync(string target, string secret, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string target, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task DeleteAsync(string target, CancellationToken cancellationToken)
        {
            DeletedTargets.Add(target);
            return Task.CompletedTask;
        }
    }
}
