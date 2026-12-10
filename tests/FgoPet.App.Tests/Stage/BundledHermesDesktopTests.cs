using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class BundledHermesDesktopTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\Hermes\\Hermes.exe\" \"%1\"")]
    [InlineData("\"C:\\Program Files\\Hermes\\Hermes.exe\" %1")]
    public void Desktop_registration_resolves_only_the_executable(string command)
    {
        Assert.Equal(@"C:\Program Files\Hermes\Hermes.exe", BundledHermesRuntime.GetDesktopExecutable(command));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("\"Hermes.exe\" \"%1\"")]
    [InlineData("\"C:\\Tools\\browser.exe\" \"%1\"")]
    [InlineData("\"C:\\Tools\\Hermes.exe\" --other-profile \"%1\"")]
    [InlineData("\"\\\\share\\apps\\Hermes.exe\" \"%1\"")]
    public void Desktop_registration_rejects_indirect_handlers_and_extra_arguments(string? command)
    {
        Assert.Null(BundledHermesRuntime.GetDesktopExecutable(command));
    }

    [Fact]
    public void Desktop_settings_launch_targets_the_bundle_home_and_loopback_session()
    {
        const string executable = @"C:\Program Files\Hermes\Hermes.exe";
        const string session = "synthetic-session-token";
        var home = Path.Combine(Path.GetTempPath(), "fgo-hermes-test", "hermes");
        var endpoint = new Uri("http://127.0.0.1:43210/");

        var options = BundledHermesRuntime.CreateDesktopStartInfo(executable, home, endpoint, session);

        Assert.Equal(executable, options.FileName);
        Assert.False(options.UseShellExecute);
        Assert.Equal("hermes://open/settings?tab=providers&pview=accounts", Assert.Single(options.ArgumentList));
        Assert.Equal(home, options.Environment["HERMES_HOME"]);
        Assert.Equal(Path.Combine(home, "desktop-settings"), options.Environment["HERMES_DESKTOP_USER_DATA_DIR"]);
        Assert.Equal("1", options.Environment["HERMES_DESKTOP_SKIP_PROTOCOL_REGISTRATION"]);
        Assert.Equal("1", options.Environment["HERMES_DESKTOP_IGNORE_EXISTING"]);
        Assert.Equal(endpoint.AbsoluteUri, options.Environment["HERMES_DESKTOP_REMOTE_URL"]);
        Assert.Equal(session, options.Environment["HERMES_DESKTOP_REMOTE_TOKEN"]);
        Assert.False(options.Environment.ContainsKey("HERMES_DASHBOARD_SESSION_TOKEN"));
    }

    [Theory]
    [InlineData("https://example.org/")]
    [InlineData("http://127.0.0.1.example.org:43210/")]
    [InlineData("http://127.0.0.1:43210/redirect")]
    public void Desktop_session_token_cannot_be_forwarded_to_another_base_uri(string address)
    {
        Assert.Throws<ArgumentException>(() => BundledHermesRuntime.CreateDesktopStartInfo(
            @"C:\Program Files\Hermes\Hermes.exe", Path.GetTempPath(), new Uri(address), "synthetic-session"));
    }
}
