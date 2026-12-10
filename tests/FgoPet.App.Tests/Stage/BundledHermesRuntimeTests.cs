using System.IO;
using FgoPet.App.Stage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class BundledHermesRuntimeTests
{
    [Fact]
    public void StartInfo_sets_pycache_prefix_and_isolated_gateway_lock_environment()
    {
        var runtime = new BundledHermesRuntime(NullLogger<BundledHermesRuntime>.Instance);
        var home = Path.Combine(Path.GetTempPath(), "fgopet-hermes-test-home");

        var startInfo = runtime.StartInfo(home, ["-m", "hermes_cli.main", "gateway", "run"]);

        Assert.Equal(home, startInfo.Environment["HERMES_HOME"]);
        Assert.Equal(Path.Combine(home, "gateway-locks"), startInfo.Environment["HERMES_GATEWAY_LOCK_DIR"]);
        Assert.Equal("false", startInfo.Environment["GATEWAY_MULTIPLEX_PROFILES"]);
        Assert.Equal("1", startInfo.Environment["PYTHONNOUSERSITE"]);
        Assert.Equal(Path.Combine(home, ".pycache"), startInfo.Environment["PYTHONPYCACHEPREFIX"]);
        Assert.Equal("1", startInfo.Environment["HERMES_NO_TELEMETRY"]);
        Assert.False(startInfo.Environment.ContainsKey("PYTHONDONTWRITEBYTECODE"));
    }
}
