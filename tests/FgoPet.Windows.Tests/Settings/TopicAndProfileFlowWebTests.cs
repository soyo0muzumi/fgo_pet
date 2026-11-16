using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Providers;
using FgoPet.App.Settings;
using FgoPet.App.Theming;
using FgoPet.Character.Settings;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.Dialogue.Settings;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using FgoPet.Understanding;
using FgoPet.Understanding.Desktop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 2: Topic management, Dialogue landing + shortcuts, and UserProfile.</summary>
public sealed class TopicAndProfileFlowWebTests
{
    [Fact]
    public async Task Topic_management_inline_editor_group_filters_restore_dark_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch2-topic-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var db = new RuntimeDatabase(Path.Combine(root, "runtime.db"), pooling: false);
            new RuntimeDatabaseMigrator(db).Migrate();
            var timeline = new FixtureTimeline();
            var owner = new UnderstandingService(db, timeline);
            var scope = new ConversationScope("mash", "moon-cell");
            var materials = new PreparedMaterialLibrary(Path.Combine(root, "prepared-material-settings.json"), TimeProvider.System);
            var page = new UnderstandingWebPage(owner, () => scope, new FixtureLifetime(), timeline,
                _ => new UnderstandingPagePresentation("玛修", "FGO Pet", "Synthetic Chat Model"),
                prepared: materials);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory("Understanding", _ => throw new InvalidOperationException(), "关系与成长", group: "knowledge", order: 1),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [page], Path.Combine(root, "webview"));
            using var host = factory.CreateView("Understanding");
            var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => IsTrue(web, "document.querySelector('[data-relationship-item=\"topic-materials\"]') !== null"));

                // Switch to 话题与素材 tab and confirm root loading banner is cleared and hidden.
                await Js(web, "document.querySelector('[data-relationship-item=\"topic-materials\"]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-materials]').hidden && document.querySelectorAll('[data-topic-edit]').length === 6"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-status]').hidden && document.querySelector('[data-status]').textContent === ''"));
                Assert.Equal("0", await Text(web, "String(document.querySelectorAll('.understanding-topic-columns').length)"));
                await Capture(web, "topic-01-overview-wide");

                // Expand 2nd topic inline, verify single-open accordion inside the topic row + live matching preview.
                await Js(web, "document.querySelectorAll('[data-topic-edit]')[1].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.understanding-topic.is-expanded').length === 1 && document.querySelectorAll('[data-topic-name]').length === 1"));
                Assert.Equal("true", await Js(web, "document.querySelectorAll('.understanding-topic')[1].contains(document.querySelector('[data-topic-name]'))"));
                await Js(web, "document.querySelector('.understanding-topic.is-expanded')?.scrollIntoView({block:'center'})");
                await Capture(web, "topic-02-inline-expanded");

                // Switch to 1st topic (AI group) and filter for ReAct -> verify live match preview narrows cleanly.
                await Js(web, "document.querySelectorAll('[data-topic-edit]')[0].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.understanding-topic')[0].classList.contains('is-expanded') && document.querySelectorAll('[data-topic-name]').length === 1"));
                await SetInput(web, ".understanding-topic-editor input:not([data-topic-name])", "ReAct");
                await Wait(() => IsTrue(web, "document.querySelector('.understanding-topic-preview-head')?.textContent.includes('1 条') && document.querySelector('.understanding-topic-preview-list')?.textContent.includes('ReAct')"));

                // Add a new topic and save topics -> bottom footer appears when dirty, confirms saved in place without un-hiding root [data-status].
                await Js(web, "[...document.querySelectorAll('[data-materials] button')].find(b => b.textContent === '添加主题').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-topic-edit]').length === 7 && document.querySelectorAll('.understanding-topic')[6].classList.contains('is-expanded')"));
                await SetInput(web, "[data-topic-name]", "合成测试主题");
                await SetInput(web, ".understanding-topic-editor input:not([data-topic-name])", "CERN");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-topic-save]').disabled && !document.querySelector('[data-topic-footer]').hidden && document.querySelector('[data-topic-footer]').dataset.state === 'dirty'"));
                Assert.Equal("true", await Js(web, "Boolean(document.querySelector('[data-topic-footer] [data-topic-save]')) && document.querySelector('.understanding-topic-table').getBoundingClientRect().bottom <= document.querySelector('[data-topic-footer]').getBoundingClientRect().top"));
                await Js(web, "document.querySelector('[data-topic-footer]').scrollIntoView({block:'end'})");
                Assert.Equal("true", await Js(web, "document.querySelector('[data-topic-save]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('[data-topic-name]').getBoundingClientRect().bottom <= document.querySelector('[data-topic-footer]').getBoundingClientRect().top"));
                await Capture(web, "topic-02b-dirty-bottom-save");
                await Js(web, "document.querySelector('[data-topic-save]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-material-status]')?.textContent.includes('素材设置已保存') && document.querySelector('[data-topic-footer]').dataset.state === 'saved' && document.querySelectorAll('[data-topic-edit]').length === 7"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-status]').hidden"));
                await Capture(web, "topic-02c-saved-bottom-confirm");

                // Open sources disclosure, test group filter pills, remove 1 material, verify restore-all banner & restore it.
                await Js(web, "document.querySelector('[data-material-sources] summary').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-material-sources]').open && document.querySelectorAll('.understanding-mat-filter-pill').length >= 2"));
                var totalMaterials = int.Parse(await Text(web, "String(document.querySelectorAll('[data-material-sources] article').length)"));
                await Js(web, "document.querySelectorAll('.understanding-mat-filter-pill')[1].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-material-sources] article:not([hidden])').length < " + totalMaterials));
                await Js(web, "document.querySelector('[data-material-sources]')?.scrollIntoView({block:'start'})");
                await Capture(web, "topic-03-sources-filtered");

                // Restore '全部' filter, remove one item, verify restore banner appears and works.
                await Js(web, "document.querySelector('[data-group-filter=\"all\"]').click()");
                await Js(web, "document.querySelector('[data-material-sources] article > button').click()");
                await Wait(() => IsTrue(web, "![...document.querySelectorAll('[data-material-sources] article button')].find(b => b.textContent === '确认移除').hidden"));
                await Js(web, "[...document.querySelectorAll('[data-material-sources] article button')].find(b => b.textContent === '确认移除').click()");
                await Wait(() => IsTrue(web, "document.querySelector('.understanding-mat-restore') !== null"));
                await Js(web, "document.querySelector('.understanding-mat-restore button').click()");
                await Wait(() => IsTrue(web, "document.querySelector('.understanding-mat-restore') === null"));

                // Dark mode check with expanded topic inline detail visible.
                await Js(web, "document.querySelectorAll('[data-topic-edit]')[0].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.understanding-topic.is-expanded').length === 1"));
                using var darkTheme = new ThemeService(new FixtureThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('.understanding-mat-hero')).backgroundColor === 'rgb(41, 38, 41)'"));
                await Js(web, "document.querySelector('.understanding-topic.is-expanded')?.scrollIntoView({block:'center'})");
                await Capture(web, "topic-04-dark-expanded");

                // Narrow 360px and 320px check: no horizontal overflow even with inline detail + sources expanded.
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 360;
                await Wait(() => IsTrue(web, "innerWidth <= 360 && document.documentElement.scrollWidth <= innerWidth"));
                await Capture(web, "topic-05-narrow-360");

                window.Width = 320;
                await Wait(() => IsTrue(web, "innerWidth <= 320 && document.documentElement.scrollWidth <= innerWidth"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Dialogue_default_model_landing_shortcuts_and_user_profile_flow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch2-profile-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            var dialogueSettings = new OfflineDialogueStore(DialogueSettings.Defaults with
            {
                ModelConnection = new ModelConnectionSettings("deepseek", "https://example.test/v1", "deepseek-chat"),
            });
            var catalogProviders = new ProviderCatalog();
            using var http = new HttpClient(new OfflineModelsHandler());
            var credentials = new OfflineCredentials();
            var mcVm = new ModelConnectionViewModel(dialogueSettings, credentials, catalogProviders,
                new ChatProviderFactory(catalogProviders, credentials, http));
            var mcPage = new ModelConnectionWebPage(mcVm);

            var characterStore = new CharacterStore(CharacterSettings.Defaults);
            var profileFactory = new UserProfileWebFactory(characterStore, new UserProfileViewModel(characterStore),
                Path.Combine(root, "profile-root"));
            var profileOwner = profileFactory.CreateSession();

            var db = new RuntimeDatabase(Path.Combine(root, "runtime.db"), pooling: false);
            new RuntimeDatabaseMigrator(db).Migrate();
            var timeline = new FixtureTimeline();
            var understandingPage = new UnderstandingWebPage(new UnderstandingService(db, timeline),
                () => new ConversationScope("mash", "moon-cell"),
                new FixtureLifetime(), timeline,
                prepared: new PreparedMaterialLibrary(Path.Combine(root, "prepared-material-settings.json"), TimeProvider.System));

            var speechPage = new StubSettingsPage("Speech", "pages/speech.js", ["speech.get"], "{}");
            var rolePackagesPage = new StubSettingsPage("RolePackages", "pages/role-packages.js", ["rolePackages.get"], "{}");

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory("ModelConnection", _ => throw new InvalidOperationException(), "对话模型", group: "dialogue", order: 1),
                new SettingsPageViewFactory("Speech", _ => throw new InvalidOperationException(), "语音", group: "dialogue", order: 2),
                new SettingsPageViewFactory("UserProfile", _ => throw new InvalidOperationException(), "日常称呼", group: "dialogue", order: 3),
                new SettingsPageViewFactory("Understanding", _ => throw new InvalidOperationException(), "关系与成长", group: "knowledge", order: 4),
                new SettingsPageViewFactory("RolePackages", _ => throw new InvalidOperationException(), "角色包", group: "companion", order: 5),
            ]);

            using var host = new SettingsWebRootFactory(catalog,
                [mcPage, speechPage, profileOwner, understandingPage, rolePackagesPage],
                Path.Combine(root, "webview")).CreateView();
            var window = new Window { Content = host, Width = 1050, Height = 800, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => IsTrue(web, "document.querySelector('[data-settings-section=\"dialogue\"]') !== null"));

                // Clicking "对话" lands on ModelConnection, shows collapsed "日常称呼" inline card + "相关对话设置" shortcuts below.
                await Js(web, "document.querySelector('[data-settings-section=\"dialogue\"]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'ModelConnection' && document.querySelector('#page-title')?.textContent === '对话模型'"));
                await Wait(() => IsTrue(web, "!document.querySelector('#shortcuts-heading').hidden && document.querySelector('#shortcuts-heading').textContent === '相关对话设置'"));
                await Wait(() => IsTrue(web, "document.querySelector('#daily-name[data-settings-inline=\"UserProfile\"]') !== null"));
                Assert.Equal("true", await Js(web, "document.querySelector('#settings-shortcuts [data-settings-page=\"UserProfile\"]') === null && document.querySelector('#settings-shortcuts [data-settings-page=\"Understanding\"]') !== null"));
                await Wait(() => IsTrue(web, "document.querySelector('#settings-shortcuts').textContent.includes('话题与素材')"));
                Assert.Equal("false", await Text(web, "document.querySelector('#daily-name').dataset.expanded"));
                Assert.Equal("默认称呼", await Text(web, "document.querySelector('[data-up-current-pill]').textContent"));
                Assert.Equal("编辑", await Text(web, "document.querySelector('[data-action=\"toggle-inline\"]').textContent"));
                Assert.Equal("true", await Js(web, "document.querySelector('#inline-profile-body').hidden === true && document.querySelector('.mc-page').getBoundingClientRect().top < document.querySelector('#daily-name').getBoundingClientRect().top"));
                await Capture(web, "dialogue-01-model-landing");

                // Click "编辑" on "日常称呼" -> expands inline below shortcuts without leaving ModelConnection (no back button).
                await Js(web, "document.querySelector('[data-action=\"toggle-inline\"]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'ModelConnection' && document.querySelector('#daily-name')?.dataset.expanded === 'true' && !document.querySelector('#profile-display-name')?.disabled"));
                Assert.Equal("收起", await Text(web, "document.querySelector('[data-action=\"toggle-inline\"]').textContent"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-up-back]') === null && document.querySelector('[data-up-model-connection]') === null && document.querySelector('.mc-page')?.dataset.state === 'ready'"));
                await Wait(() => IsTrue(web, "getComputedStyle(document.querySelector('#save')).backgroundColor === 'rgb(249, 238, 244)'"));
                await Js(web, "document.querySelector('#daily-name')?.scrollIntoView({block:'center'})");
                await Capture(web, "profile-01-inline-expanded-light");

                // Edit name inline -> live preview updates, header pill & sidebar dirty badge activate, #save activates.
                await SetInput(web, "#profile-display-name", "Master");
                await Wait(() => IsTrue(web, "!document.querySelector('#save').disabled && document.querySelector('[data-up-preview]').textContent.includes('Master')"));
                await Wait(() => IsTrue(web, "document.querySelector('[data-settings-section=\"dialogue\"] [aria-label=\"有未保存草稿\"]') !== null"));
                Assert.Equal("未保存更改", await Text(web, "document.querySelector('[data-up-current-pill]').textContent"));
                await Js(web, "document.querySelector('#daily-name')?.scrollIntoView({block:'center'})");
                await Capture(web, "profile-02-inline-dirty");

                // Save inline -> pill updates to 当前：Master, stays on ModelConnection, dirty flag clears.
                await Js(web, "document.querySelector('#save').click()");
                await Wait(() => IsTrue(web, "document.querySelector('.profile-status').textContent === '已保存。' && document.querySelector('#save').disabled"));
                Assert.Equal("ModelConnection", await Text(web, "document.body.dataset.pageId"));
                Assert.Equal("当前：Master", await Text(web, "document.querySelector('[data-up-current-pill]').textContent"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-settings-section=\"dialogue\"] [aria-label=\"有未保存草稿\"]') === null"));
                await Capture(web, "profile-03-inline-saved");

                // Dark mode check on inline UserProfile inside ModelConnection.
                using var darkTheme = new ThemeService(new FixtureThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('.up-inline-card')).backgroundColor === 'rgb(41, 38, 41)'"));
                await Js(web, "document.querySelector('#daily-name')?.scrollIntoView({block:'center'})");
                await Capture(web, "profile-04-inline-dark");

                // Light mode restored + 360px and 320px narrow check with inline editor expanded.
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 360;
                await Wait(() => IsTrue(web, "innerWidth <= 360 && document.documentElement.scrollWidth <= innerWidth"));
                await Js(web, "document.querySelector('#daily-name')?.scrollIntoView({block:'center'})");
                await Capture(web, "profile-05-inline-narrow-360");

                window.Width = 320;
                await Wait(() => IsTrue(web, "innerWidth <= 320 && document.documentElement.scrollWidth <= innerWidth"));
                window.Width = 1050;
                await Wait(() => IsTrue(web, "innerWidth > 900"));

                // Cross-navigation from inline RolePackages link -> RolePackages, Speech -> Search "日常称呼" opens ModelConnection with inline editor expanded & Escape collapses.
                await Js(web, "document.querySelector('[data-up-role-packages]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'RolePackages'"));

                await Js(web, "document.querySelector('[data-settings-section=\"dialogue\"]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'ModelConnection'"));
                await Js(web, "document.querySelector('#settings-shortcuts [data-settings-page=\"Speech\"]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'Speech'"));
                await SettingsSearch.Open(web, "日常称呼", "daily-name");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'ModelConnection' && document.querySelector('#daily-name')?.dataset.expanded === 'true'"));
                await Js(web, "document.querySelector('#profile-display-name').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
                await Wait(() => IsTrue(web, "document.querySelector('#daily-name')?.dataset.expanded === 'false'"));

                // Click 话题与素材 shortcut directly from 对话's ModelConnection page!
                await Js(web, "document.querySelector('#settings-shortcuts [data-settings-page=\"Understanding\"]').click()");
                await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'Understanding' && !document.querySelector('[data-materials]').hidden"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-relationship-item=\"topic-materials\"]').getAttribute('aria-selected') === 'true'"));
                await Capture(web, "dialogue-02-via-shortcut-to-topics");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Task<string> Js(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<bool> IsTrue(WebView2 web, string expr) => await Js(web, $"Boolean({expr})") == "true";
    private static async Task<string> Text(WebView2 web, string expr) => JsonSerializer.Deserialize<string>(await Js(web, expr)) ?? "";

    private static Task SetInput(WebView2 web, string selector, string value) => Js(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,{JsonSerializer.Serialize(value)});e.dispatchEvent(new Event('input',{{bubbles:true}}));}})()");

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "Batch 2 flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH2_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(60);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class FixtureThemeStore : IThemeSettingsStore
    {
        private ThemeSettings _settings = new(AppTheme.FgoDark);
        public ThemeSettings Load() => _settings;
        public void Save(ThemeSettings settings) => _settings = settings;
    }

    private sealed class CharacterStore(CharacterSettings initial) : ICharacterSettingsStore
    {
        public CharacterSettings Value { get; private set; } = initial;
        public CharacterSettings Load() => Value;
        public void Save(CharacterSettings settings) => Value = settings;
    }

    private sealed class OfflineDialogueStore(DialogueSettings initial) : IDialogueSettingsStore
    {
        private DialogueSettings _current = initial;
        public DialogueSettings Load() => _current;
        public void Save(DialogueSettings settings) => _current = settings;
    }

    private sealed class OfflineCredentials : ICredentialStore, ICredentialReader
    {
        public Task SaveAsync(string target, string secret, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> ExistsAsync(string target, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task DeleteAsync(string target, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> ReadAsync(string target, CancellationToken cancellationToken) => Task.FromResult<string?>("synthetic-offline-key");
    }

    private sealed class OfflineModelsHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent("{\"data\":[{\"id\":\"deepseek-chat\"}]}", System.Text.Encoding.UTF8, "application/json") });
    }

    private sealed class FixtureLifetime : IDialogueContextLifetime
    {
        public long Generation => 0;
        public Task InvalidateAsync(CancellationToken token) => Task.CompletedTask;
        public Task<IDisposable> SuspendAsync(CancellationToken token) => Task.FromResult<IDisposable>(new Lease());
        private sealed class Lease : IDisposable { public void Dispose() { } }
    }

    private sealed class FixtureTimeline : IExperienceTimeline
    {
        public ConversationSourceSnapshot Read(ToolScope scope, string messageId, ConversationSourceKind kind) => throw new NotSupportedException();
        public bool IsCurrent(ConversationSourceSnapshot source) => true;
        public long Boundary(ConversationScope scope) => 1;
        public ExperienceWindowPage ReadPage(ConversationScope scope, string conversationId, int startSequence = 1, ExperienceWindowCursor? cursor = null,
            int maxItems = 8, int maxScalars = 6000, CancellationToken token = default) => throw new NotSupportedException();
        public ExperienceWindowPage ReadAdjacent(ConversationScope scope, HistoryAnchor anchor, CancellationToken token = default) => throw new NotSupportedException();
    }

    private sealed class StubSettingsPage(string pageId, string modulePath, IReadOnlyList<string> commands, string responseJson) : ISettingsWebPage
    {
        public string SettingsPageId => pageId;
        public string ModulePath => modulePath;
        public IReadOnlyList<string> Commands => commands;
        public ISettingsWebPage CreateSession() => new StubSettingsPage(pageId, modulePath, commands, responseJson);
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken token)
            => ValueTask.FromResult(new WebSurfaceCommandResult(true, JsonDocument.Parse(responseJson).RootElement.Clone()));
    }
}
