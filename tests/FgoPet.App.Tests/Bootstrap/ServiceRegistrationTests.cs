using FgoPet.App.Bootstrap;
using FgoPet.App.Focus;
using FgoPet.App.Privacy;
using FgoPet.App.Stage;
using FgoPet.Core.Todo;
using FgoPet.Extensibility;
using FgoPet.StageRpc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class ServiceRegistrationTests
{
    [Fact]
    public async Task Composition_resolves_the_Stage_desktop_and_local_services()
    {
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        // The desktop owner has WPF dispatcher affinity. Resolve it on the
        // persistent STA used by the other application tests and release it there,
        // before async DI disposal can resume on a different thread.
        StaTest.Run(() =>
        {
            var desktop = provider.GetRequiredService<StageR4Desktop>();
            try
            {
                Assert.Same(desktop, provider.GetRequiredService<IDesktopAppUi>());
                Assert.NotNull(provider.GetRequiredService<IAppShell>());
                Assert.NotNull(provider.GetRequiredService<CompanionStageBridge>());
                Assert.NotNull(provider.GetRequiredService<IFocusSessionService>());
                Assert.NotNull(provider.GetRequiredService<ITodoRepository>());
                Assert.NotNull(provider.GetRequiredService<UserDataExportService>());
                Assert.Equal(new[] { "firstparty.content", "firstparty.focus", "firstparty.portrait-live2d", "firstparty.portrait-static" },
                    provider.GetRequiredService<PluginCatalog>().Plugins.Select(plugin => plugin.Manifest.Id));
            }
            finally { desktop.Dispose(); }
        });
    }
}
