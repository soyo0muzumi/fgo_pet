using FgoPet.App.Dialogue;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;
using Xunit;

namespace FgoPet.App.Tests.Settings;

public sealed class ModelLibraryServiceTests
{
    [Fact]
    public async Task Save_and_activate_across_multiple_profiles_preserves_each_profile_and_projects_active()
    {
        var store = new InMemoryDialogueSettingsStore();
        var credentials = new InMemoryCredentials();
        var diagnostics = new List<ModelLibraryDiagnostic>();
        var service = new ModelLibraryService(store, credentials, new ProviderCatalog(), diagnostic: diagnostics.Add);

        var openRouter = new ModelProfile(
            "p-openrout",
            ProviderCatalog.CompatibleKind,
            "https://openrouter.ai/api/v1",
            [
                new ModelEntry("openai/gpt-4o-mini", "GPT-4o mini"),
                new ModelEntry("anthropic/claude-3.5-sonnet", "Claude 3.5 Sonnet", contextWindowOverride: 200000, maxOutputTokens: 8192),
            ],
            displayName: "OpenRouter",
            presetId: "openrouter",
            selectedModelId: "openai/gpt-4o-mini");

        var active1 = await service.SaveProfileAsync(openRouter, "synthetic-or-key", activate: true);
        Assert.NotNull(active1);
        Assert.Equal("p-openrout", active1!.ProfileId);
        Assert.Equal("openai/gpt-4o-mini", active1.ModelId);
        Assert.Equal("synthetic-or-key", credentials.Values["fgo-pet/provider/p-openrout"]);

        var ollama = new ModelProfile(
            "p-ollama01",
            ProviderCatalog.CompatibleKind,
            "http://127.0.0.1:11434/v1",
            [new ModelEntry("qwen2.5:7b")],
            displayName: "本地 Ollama",
            presetId: "ollama");

        // Local loopback preset allows saving without an API key.
        var active2 = await service.SaveProfileAsync(ollama, pendingApiKey: null, activate: false);
        Assert.Equal("p-openrout", active2!.ProfileId);
        Assert.Equal(2, store.Load().ModelLibrary.Profiles.Count);

        var switched = service.Activate("p-openrout", "anthropic/claude-3.5-sonnet");
        Assert.NotNull(switched);
        Assert.Equal("anthropic/claude-3.5-sonnet", switched!.ModelId);
        Assert.Equal(200000, switched.ContextWindowOverride);
        Assert.Equal(8192, switched.MaxOutputTokens);

        var serializedDiagnostics = string.Join(";", diagnostics.Select(d => $"{d.ProfileCorrelation}:{d.Stage}:{d.Result}:{d.ErrorCode}"));
        Assert.DoesNotContain("synthetic-or-key", serializedDiagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("openrouter.ai", serializedDiagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("p-openrout", serializedDiagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_loopback_endpoint_on_local_preset_requires_api_key_when_saving()
    {
        var store = new InMemoryDialogueSettingsStore();
        var credentials = new InMemoryCredentials();
        var service = new ModelLibraryService(store, credentials, new ProviderCatalog());
        var remoteOllama = new ModelProfile(
            "p-ollama01",
            ProviderCatalog.CompatibleKind,
            "https://ollama.example.test/v1",
            [new ModelEntry("qwen2.5:7b")],
            presetId: "ollama");

        var error = await Assert.ThrowsAsync<ProviderRequestException>(() =>
            service.SaveProfileAsync(remoteOllama, pendingApiKey: null, activate: true));
        Assert.Equal(ProviderFailureCategory.Configuration, error.Category);
        Assert.Empty(store.Load().ModelLibrary.Profiles);
    }

    [Fact]
    public async Task Delete_profile_aborts_before_modifying_settings_when_credential_deletion_fails()
    {
        var profile = new ModelProfile(
            "p-silicon1",
            ProviderCatalog.CompatibleKind,
            "https://api.siliconflow.cn/v1",
            [new ModelEntry("Qwen/Qwen3-32B")],
            presetId: "siliconflow");
        var store = new InMemoryDialogueSettingsStore
        {
            Value = DialogueSettings.FromLibrary(new ModelLibrary([profile], new ActiveModelRef("p-silicon1", "Qwen/Qwen3-32B"))),
        };
        var credentials = new InMemoryCredentials { FailDelete = true };
        credentials.Values["fgo-pet/provider/p-silicon1"] = "secret";
        var service = new ModelLibraryService(store, credentials, new ProviderCatalog());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteProfileAsync("p-silicon1"));

        Assert.Single(store.Load().ModelLibrary.Profiles);
        Assert.NotNull(store.Load().ModelConnection);
    }

    private sealed class InMemoryDialogueSettingsStore : IDialogueSettingsStore
    {
        public DialogueSettings Value { get; set; } = DialogueSettings.Defaults;
        public DialogueSettings Load() => Value;
        public void Save(DialogueSettings settings) => Value = settings;
    }

    private sealed class InMemoryCredentials : ICredentialStore
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public bool FailDelete { get; set; }

        public Task SaveAsync(string target, string secret, CancellationToken cancellationToken)
        {
            Values[target] = secret;
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string target, CancellationToken cancellationToken) =>
            Task.FromResult(Values.ContainsKey(target));

        public Task DeleteAsync(string target, CancellationToken cancellationToken)
        {
            if (FailDelete) throw new InvalidOperationException("Credential store failure.");
            Values.Remove(target);
            return Task.CompletedTask;
        }
    }
}
