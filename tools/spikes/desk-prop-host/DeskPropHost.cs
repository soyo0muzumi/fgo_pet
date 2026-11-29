using System.IO;
using System.Windows;
using DeskDrawerPreview;
using FgoPet.App.Dialogue;
using FgoPet.App.Settings;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using FgoPet.Plugin.Memory.Desktop;
using FgoPet.Plugin.Todo.Desktop;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Wpf;

namespace FgoPet.App;

public partial class App
{
    private Drawer? _deskDrawer;

    partial void ShowDeskProps(IServiceProvider services, string[] args)
    {
        if (args.Contains("--smoke-test", StringComparer.Ordinal)) return;
        _deskDrawer = CreateDeskDrawer(services);
        _deskDrawer.Closed += (_, _) => { if (!Dispatcher.HasShutdownStarted) _ = RequestExitAsync(0); };
        _deskDrawer.Show();
        if (args.Contains("--open-letter", StringComparer.Ordinal))
        {
            _deskDrawer.SetOpen(true,false);
            _deskDrawer.OpenPaper("chat");
        }
    }

    internal static Drawer CreateDeskDrawer(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILogger<App>>();
        FrameworkElement CreatePage(string id, Window owner, FrameworkElement paper, Action fold)
        {
            FrameworkElement element;
            WebView2SurfaceHost host;
            switch (id)
            {
                case "chat":
                    var vm = services.GetRequiredService<DialogueWindowViewModel>();
                    element = host = services.GetRequiredService<ChatWebSurfaceFactory>().CreatePropView(owner, paper, fold, vm,
                        services.GetRequiredService<IChatWorkspaceSelection>(), services.GetRequiredService<IChatImageSelection>(),
                        services.GetRequiredService<IBrowserVisualAccess>());
                    break;
                case "todo":
                    var todo = services.GetRequiredService<TodoWorkspaceWebFactory>().CreatePropView();
                    element = todo;
                    host = todo.Children.OfType<WebView2SurfaceHost>().Single();
                    break;
                case "settings":
                case "journal":
                    services.InitializeMemoryContext();
                    element = host = services.GetRequiredService<SettingsWebRootFactory>().CreatePropView(id == "journal");
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(id));
            }
            host.Ready += (_, _) => ((ExpandableProp)owner).AttachPage(
                host.Children.OfType<WebView2CompositionControl>().Single().CoreWebView2);
            return element;
        }
        return new Drawer(new DrawerAssets(Path.Combine(AppContext.BaseDirectory, "DeskProps")),
            (stage, result) => logger.LogDebug("Desk prop {Stage} {Result}", stage, result), true, CreatePage);
    }
}
