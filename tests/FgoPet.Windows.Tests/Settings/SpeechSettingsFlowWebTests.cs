using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Providers;
using FgoPet.App.Settings;
using FgoPet.App.Speech;
using FgoPet.App.Theming;
using FgoPet.Core.Secrets;
using FgoPet.Core.Settings;
using FgoPet.Core.Speech;
using FgoPet.Speech.Settings;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 3 Page 1: Speech (语音).</summary>
public sealed class SpeechSettingsFlowWebTests
{
    private static readonly byte[] MinimalWaveHeader = "RIFFxxxxWAVE"u8.ToArray();

    [Fact]
    public async Task Speech_redesign_covers_openai_presets_indextts_library_limit_bugfix_dark_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-speech-" + Guid.NewGuid().ToString("N"));
            var voiceDir = Path.Combine(root, "voices");
            var sampleDir = Path.Combine(root, "samples");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(sampleDir);

            var wav1 = Path.Combine(sampleDir, "mash-daily.wav");
            var wav2 = Path.Combine(sampleDir, "mash-battle.wav");
            File.WriteAllBytes(wav1, MinimalWaveHeader);
            File.WriteAllBytes(wav2, MinimalWaveHeader);

            var settings = new MemorySpeechSettingsStore();
            var credentials = new MemoryCredentials();
            var picker = new QueueVoicePicker(wav1, wav2);
            var coordinator = new SpeechPlaybackCoordinator(
                new SpeechSynthesisCoordinator(new SyntheticOkSynthesizer()),
                new SyntheticNoopAudioPlayer(),
                settings);
            var viewModel = new SpeechConnectionViewModel(settings, credentials, coordinator, voiceDir);
            var speechPage = new SpeechWebPage(viewModel, picker);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory("Speech", _ => throw new InvalidOperationException(), "语音", group: "dialogue", order: 1),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [speechPage], Path.Combine(root, "webview"));
            using var host = factory.CreateView("Speech");
            var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => IsTrue(web, "document.querySelector('.sc-page')?.dataset.state === 'ready'"));

                // 1. Verify title/chrome Chinese localization, honest service copy, hero audition placement, & initial OpenAI view.
                Assert.Equal("语音", await Text(web, "document.querySelector('#page-title').textContent"));
                Assert.Equal("朗读已关闭 · 可先试听", await Text(web, "document.querySelector('[data-speech-pill-text]').textContent"));
                Assert.Equal("neutral", await Text(web, "document.querySelector('[data-speech-pill]').dataset.tone"));
                Assert.Equal("配置语音服务", await Text(web, "document.getElementById('sc-provider-heading').textContent"));
                Assert.Equal("false", await Js(web, "document.body.innerText.includes('音频仅在本机合成播放')"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-hero-transfer]').textContent.includes('本机播放') && document.querySelector('[data-hero-transfer]').textContent.includes('OpenAI')"));
                Assert.Equal("true", await Js(web, "Boolean(document.querySelector('.sc-hero [data-preview]')) && document.querySelector('[data-preview]').getBoundingClientRect().bottom <= innerHeight"));
                Assert.Equal("true", await Js(web, "document.querySelector('.sc-dirty').hidden"));
                Assert.Equal("false", await Js(web, "document.querySelector('[data-card=\"openai\"]').hidden"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-card=\"indextts\"]').hidden"));
                Assert.Equal("true", await Js(web, "!document.querySelector('.sc-advanced').open"));
                await Capture(web, "speech-01-default-light");

                // 2. Enable speech (green semantic state), pick voice & model preset chips, enter write-only API key -> verify dirty & save.
                await Js(web, "document.querySelector('[data-field=\"enabled\"]').click()");
                await Js(web, "document.querySelector('[data-voice-preset=\"nova\"]').click()");
                await Js(web, "document.querySelector('[data-model-preset=\"tts-1\"]').click()");
                const string fakeSecret = "sk-fixture-speech-never-echo";
                await SetInput(web, "[data-field=\"apiKey\"]", fakeSecret);
                await Wait(() => IsTrue(web, "!document.querySelector('[data-dirty]').hidden && document.querySelector('[data-speech-pill-text]').textContent === '朗读已开启 · 手动触发'"));
                Assert.Equal("ok", await Text(web, "document.querySelector('[data-speech-pill]').dataset.tone"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-hero-voice]').textContent.includes('nova') && document.querySelector('[data-hero-voice]').textContent.includes('tts-1')"));
                Assert.Equal("false", await Js(web, $"document.body.innerText.includes({JsonSerializer.Serialize(fakeSecret)})"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-settings-section=\"dialogue\"] [aria-label=\"有未保存草稿\"]') !== null"));

                await Js(web, "document.querySelector('[data-save]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-dirty]').hidden && document.querySelector('[data-status]').textContent.includes('朗读设置已保存')"));
                Assert.True(credentials.Values.ContainsKey("fgo-pet/speech/openai"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-key-state]').textContent.includes('Windows 凭据管理器')"));
                Assert.True(settings.Current.Connection.Enabled);
                Assert.Equal("nova", settings.Current.Connection.OpenAiVoice);
                Assert.Equal("tts-1", settings.Current.Connection.OpenAiModel);

                await Js(web, "document.querySelector('[data-preview]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-status]').textContent === '试听完成。' && document.querySelector('[data-hero-feedback]')?.textContent === '试听完成。'"));
                await Capture(web, "speech-02-openai-configured-saved");

                // 3. Switch to IndexTTS -> confirm OpenAI card hides, honest local transfer copy appears, and empty voice state appears.
                await Js(web, "document.getElementById('sc-provider').nextElementSibling.click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.margin-select-menu:not([hidden]) .margin-select-option').length === 2"));
                await Js(web, "[...document.querySelectorAll('.margin-select-menu .margin-select-option')].find(o => o.textContent.includes('IndexTTS')).click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-card=\"indextts\"]').hidden && document.querySelector('[data-card=\"openai\"]').hidden"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-hero-transfer]').textContent.includes('参考 WAV') && document.querySelector('[data-hero-transfer]').textContent.includes('本机')"));
                Assert.Equal("false", await Js(web, "document.querySelector('[data-voice-empty]').hidden"));
                Assert.Equal("0 / 32", await Text(web, "document.querySelector('[data-voice-count]').textContent"));
                await Capture(web, "speech-03-indextts-empty");

                // 4. Import two reference voices without blurring input first -> select visually -> verify delete confirm -> cancel -> delete 2nd.
                await SetInputOnlyValue(web, "#sc-voice-name", "玛修·日常");
                await Js(web, "document.querySelector('[data-import-voice]').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item').length === 1 && document.querySelector('[data-voice-count]').textContent === '1 / 32'"));
                await SetInputOnlyValue(web, "#sc-voice-name", "玛修·战斗");
                await Js(web, "document.querySelector('[data-import-voice]').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item').length === 2 && document.querySelector('[data-voice-count]').textContent === '2 / 32'"));

                await Js(web, "document.querySelectorAll('.sc-voice-item')[0].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item')[0].getAttribute('aria-selected') === 'true'"));
                await Js(web, "document.querySelector('[data-delete-voice]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-delete-confirm]').hidden"));
                Assert.Contains("玛修·日常", await Text(web, "document.querySelector('[data-delete-text]').textContent"));
                await Capture(web, "speech-04-indextts-voices-delete-confirm");

                await Js(web, "document.querySelector('[data-delete-cancel]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-delete-confirm]').hidden"));
                Assert.Equal(2, settings.Current.Connection.IndexTtsVoices.Count);

                await Js(web, "document.querySelectorAll('.sc-voice-item')[1].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item')[1].getAttribute('aria-selected') === 'true'"));
                await Js(web, "document.querySelector('[data-delete-voice]').click()");
                await Js(web, "document.querySelector('[data-delete-confirm-btn]').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item').length === 1 && document.querySelector('[data-voice-count]').textContent === '1 / 32'"));

                // 5. Open Playback & AutoRead disclosure, test integer validation + valid 120 submission + Save.
                await Js(web, "document.querySelector('.sc-advanced > summary').click()");
                await Wait(() => IsTrue(web, "document.querySelector('.sc-advanced').open"));
                await Js(web, "document.querySelector('[data-field=\"autoReadEnabled\"]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-speech-pill-text]').textContent === '朗读已开启 · 自动朗读'"));

                await SetInputAndChange(web, "#sc-limit", "450");
                await Wait(() => IsTrue(web, "document.querySelector('#sc-limit').getAttribute('aria-invalid') === 'true' && document.querySelector('[data-limit-error]').textContent.includes('1 到 300')"));

                await SetInputAndChange(web, "#sc-limit", "120");
                await Wait(() => IsTrue(web, "!document.querySelector('#sc-limit').hasAttribute('aria-invalid') && document.querySelector('[data-advanced-summary]').textContent.includes('120')"));
                await Js(web, "document.querySelector('.sc-advanced').scrollIntoView({block:'center'})");
                await Capture(web, "speech-05-advanced-playback-open");

                await Js(web, "document.querySelector('[data-save]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-dirty]').hidden"));
                Assert.Equal(120, settings.Current.Connection.AutoReadLimit);

                await Js(web, "document.querySelectorAll('.sc-voice-item')[0].click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('.sc-voice-item')[0].getAttribute('aria-selected') === 'true'"));

                // 6. Dark mode parity check.
                using var darkTheme = new ThemeService(new DarkThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('.sc-panel')).backgroundColor === 'rgb(41, 38, 41)'"));
                await Js(web, "document.getElementById('settings-scroll').scrollTop = 0");
                await Capture(web, "speech-06-dark");

                // 7. Light restored + 360px & 280px narrow layout zero-overflow checks.
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 360;
                await Wait(() => IsTrue(web, "innerWidth <= 360 && document.documentElement.scrollWidth <= innerWidth"));
                await Capture(web, "speech-07-narrow-360");

                window.Width = 280;
                await Wait(() => IsTrue(web, "innerWidth <= 280 && document.documentElement.scrollWidth <= innerWidth"));
                await Capture(web, "speech-08-narrow-280");
            }
            finally
            {
                window.Close();
                try { Directory.Delete(root, recursive: true); } catch { /* ignore temp cleanup races */ }
            }
        });
    }

    private static Task<string> Js(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<bool> IsTrue(WebView2 web, string expr) => await Js(web, $"Boolean({expr})") == "true";
    private static async Task<string> Text(WebView2 web, string expr) => JsonSerializer.Deserialize<string>(await Js(web, expr)) ?? "";

    private static Task SetInput(WebView2 web, string selector, string value) => Js(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,{JsonSerializer.Serialize(value)});e.dispatchEvent(new Event('input',{{bubbles:true}}));}})()");

    private static Task SetInputOnlyValue(WebView2 web, string selector, string value) => Js(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});e.value={JsonSerializer.Serialize(value)};}})()");

    private static Task SetInputAndChange(WebView2 web, string selector, string value) => Js(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,{JsonSerializer.Serialize(value)});e.dispatchEvent(new Event('input',{{bubbles:true}}));e.dispatchEvent(new Event('change',{{bubbles:true}}));}})()");

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "Batch 3 Speech flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH3_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(60);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class DarkThemeStore : IThemeSettingsStore
    {
        private ThemeSettings _settings = new(AppTheme.FgoDark);
        public ThemeSettings Load() => _settings;
        public void Save(ThemeSettings settings) => _settings = settings;
    }

    private sealed class MemorySpeechSettingsStore : ISpeechSettingsStore
    {
        public SpeechSettings Current { get; private set; } = SpeechSettings.Defaults;
        public SpeechSettings Load() => Current;
        public void Save(SpeechSettings settings) => Current = settings;
    }

    private sealed class MemoryCredentials : ICredentialStore
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public Task SaveAsync(string target, string secret, CancellationToken cancellationToken) { Values[target] = secret; return Task.CompletedTask; }
        public Task<bool> ExistsAsync(string target, CancellationToken cancellationToken) => Task.FromResult(Values.ContainsKey(target));
        public Task DeleteAsync(string target, CancellationToken cancellationToken) { Values.Remove(target); return Task.CompletedTask; }
    }

    private sealed class QueueVoicePicker(params string[] paths) : ISpeechVoiceFilePicker
    {
        private readonly Queue<string> _queue = new(paths);
        public ValueTask<string?> PickWavFileAsync(CancellationToken cancellationToken)
            => new(_queue.Count > 0 ? _queue.Dequeue() : null);
    }

    private sealed class SyntheticOkSynthesizer : ISpeechSynthesizer
    {
        public SpeechProviderKind Provider => SpeechProviderKind.OpenAiCompatible;
        public Task<SpeechSynthesisResult> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new SpeechSynthesisResult(MinimalWaveHeader));
    }

    private sealed class SyntheticNoopAudioPlayer : ISpeechAudioPlayer
    {
        public Task PlayAsync(SpeechSynthesisResult audio, SpeechPlaybackOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Stop() { }
        public void Dispose() { }
    }
}
