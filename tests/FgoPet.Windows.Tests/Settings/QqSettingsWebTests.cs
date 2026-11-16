using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Settings;
using FgoPet.Extensibility;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

public sealed class QqSettingsWebTests
{
    [Fact]
    public async Task Qq_setup_waits_for_owner_receipts_and_keeps_credentials_write_only()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-qq-settings-" + Guid.NewGuid().ToString("N"));
            var owner = new QqFixture();
            var catalog = new SettingsPageCatalog([new SettingsPageViewFactory("Qq",
                _ => throw new InvalidOperationException(), "QQ", group: "Services", order: 1)]);
            using var host = new SettingsWebRootFactory(catalog, [owner], root).CreateView();
            var window = new Window { Content = host, Width = 600, Height = 650, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                Task<string> Js(string code) => web.CoreWebView2.ExecuteScriptAsync(code);
                Task Visible(string selector) => Wait(async () => await Js(
                    $"Boolean(document.querySelector({JsonSerializer.Serialize(selector)})?.getClientRects().length)") == "true");

                await Visible("[data-have-bot]");
                Assert.Equal("true", await Js("document.querySelector('[data-credentials]').hidden"));
                await Js("document.querySelector('[data-have-bot]').click()");
                await Visible("#qq-app-id");
                Assert.Equal("true", await Js("document.querySelector('[data-save]').disabled"));
                await Js("""
                    for (const [selector, value] of [['#qq-app-id','12345'],['#qq-app-secret','synthetic-only']]) {
                        const input = document.querySelector(selector);
                        input.value = value;
                        input.dispatchEvent(new Event('input', {bubbles:true}));
                    }
                    document.querySelector('[data-save]').click();
                    """);
                await Visible("[data-pair]");
                Assert.Equal("true", await Js("document.querySelector('#qq-app-secret').value === ''"));
                await Js("document.querySelector('[data-pair]').click()");
                await Visible("[data-pairing-code]");
                Assert.Equal("true", await Js("document.querySelector('[data-pairing-code]').textContent === 'FGO-12345678'"));
                Assert.Equal("true", await Js("document.querySelector('[data-connection]').textContent === '等待 QQ 消息'"));

                owner.Paired = true;
                await Visible("[data-conversation-panel]");
                Assert.Equal("true", await Js("document.querySelector('[data-pairing]').hidden && document.querySelector('[data-connection]').textContent === '已连接'"));
                Assert.Equal(new[] { "qq.configure", "qq.beginPairing" }, owner.Writes);
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        });
    }

    private static async Task Wait(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await condition()) return;
            await Task.Delay(30);
        }
        Assert.Fail("The QQ settings view did not reach the expected state.");
    }

    private sealed class QqFixture : ISettingsWebPage
    {
        private bool _configured;
        private DateTimeOffset? _expiry;
        public bool Paired { get; set; }
        public List<string> Writes { get; } = [];
        public string SettingsPageId => "Qq";
        public string ModulePath => "pages/qq.js";
        public IReadOnlyList<string> Commands => ["qq.get", "qq.configure", "qq.beginPairing"];

        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (message.Type == "qq.configure")
            {
                Assert.Equal("12345", message.Payload.GetProperty("appId").GetString());
                Assert.Equal("synthetic-only", message.Payload.GetProperty("appSecret").GetString());
                _configured = true;
            }
            if (message.Type == "qq.beginPairing")
                _expiry = DateTimeOffset.UtcNow.AddMinutes(5);
            if (message.Type != "qq.get")
                Writes.Add(message.Type);
            var waiting = _expiry.HasValue && !Paired;
            return ValueTask.FromResult(new WebSurfaceCommandResult(true, new
            {
                appId = _configured ? "12345" : "",
                hasSecret = _configured,
                enabled = Paired,
                isPaired = Paired,
                state = Paired ? "connected" : waiting ? "pairing" : _configured ? "unpaired" : "unconfigured",
                pairingCode = waiting ? "FGO-12345678" : null,
                pairingExpiresAt = waiting ? _expiry : null,
            }));
        }
    }
}
