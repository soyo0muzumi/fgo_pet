using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

internal static class SettingsSearch
{
    internal static async Task Open(WebView2 web, string query, string? resultId = null)
    {
        var result = await web.CoreWebView2.ExecuteScriptAsync($$"""
            (() => {
                const search = document.querySelector('#settings-navigation input[type=search]');
                if (!search) return false;
                search.focus();
                Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(search, {{JsonSerializer.Serialize(query)}});
                search.dispatchEvent(new Event('input', {bubbles:true}));
                return true;
            })()
            """);
        Assert.Equal("true", result);
        var target = JsonSerializer.Serialize(resultId ?? (query == "UserProfile" ? "daily-name" : query));
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (await web.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    const id = {{target}};
                    const row = [...document.querySelectorAll('[data-settings-result]')].find(el => el.dataset.settingsResult === id);
                    const button = row?.querySelector('button');
                    if (!button) return false;
                    button.click();
                    return true;
                })()
                """) == "true") return;
            await Task.Delay(25);
        }
        Assert.Fail("The settings search result did not appear.");
    }
}
