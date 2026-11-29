using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace FgoPet.UiSdk;

/// <summary>Reuses one environment for each profile on the owning WPF dispatcher.</summary>
public sealed class WebView2EnvironmentPool(Dispatcher dispatcher)
{
    private readonly Dictionary<string, Task<CoreWebView2Environment>> environments =
        new(StringComparer.OrdinalIgnoreCase);

    internal async Task<CoreWebView2Environment> GetAsync(string profileDirectory)
    {
        dispatcher.VerifyAccess();
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDirectory));
        if (!environments.TryGetValue(key, out var pending))
        {
            pending = CoreWebView2Environment.CreateAsync(userDataFolder: key);
            environments.Add(key, pending);
        }
        try { return await pending; }
        catch
        {
            if (environments.TryGetValue(key, out var latest) && ReferenceEquals(pending, latest))
                environments.Remove(key);
            throw;
        }
    }
}
