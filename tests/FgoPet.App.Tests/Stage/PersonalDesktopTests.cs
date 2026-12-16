using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public class PersonalDesktopTests
{
    [Fact]
    public void PersonalEditionOnlyUsesDedicatedEntryPoint()
    {
        Assert.True(PersonalDesktop.IsEntry("Mash.exe"));
        Assert.True(PersonalDesktop.IsEntry("Mash-Portable.exe"));
        Assert.False(PersonalDesktop.IsEntry("Mash-Portable-copy.exe"));
        Assert.False(PersonalDesktop.IsEntry("FgoPet.App.exe"));
        Assert.False(PersonalDesktop.IsEntry("other-mash.exe"));
    }

    [Fact]
    public void PortableRootStaysSeparateAndExplicitStateStillWins()
    {
        var app = Path.Combine(Path.GetTempPath(), "Mash Folder");
        var local = Path.GetTempPath();
        var custom = Path.Combine(local, "custom");
        Assert.Equal(Path.Combine(local, "MashDesktop"), PersonalDesktop.StateRoot("Mash.exe", app, local, null));
        Assert.Equal(Path.Combine(app, "Data"), PersonalDesktop.StateRoot("mash-portable.exe", app, local, null));
        Assert.Equal(custom, PersonalDesktop.StateRoot("Mash-Portable.exe", app, local, custom));
    }

    [Fact]
    public void PortableRejectsRelativeOrRemoteState()
    {
        foreach (var path in new[] { "relative", @"\\server\share\Mash", @"\\?\C:\test" })
            Assert.Throws<ArgumentException>(() => PersonalDesktop.StateRoot("Mash-Portable.exe", path, "local", null));
    }

    [Fact]
    public void StoredPositionSurvivesRestartAndFallsBackWhenMonitorIsRemoved()
    {
        var folder = Directory.CreateTempSubdirectory("mash-position-");
        var point = new System.Drawing.Point(-340, 480);
        var monitor = new System.Drawing.Rectangle(-1920, 0, 1920, 1080);
        Assert.Null(PersonalDesktop.RestorePoint(folder.FullName, [monitor]));
        PersonalDesktop.SavePoint(folder.FullName, point);
        Assert.Equal(point, PersonalDesktop.RestorePoint(folder.FullName, [monitor]));
        Assert.Null(PersonalDesktop.RestorePoint(folder.FullName, [new(0, 0, 1920, 1080)]));
    }

    [Fact]
    public void BridgeRunsHiddenWithOneLocalStateAndExplicitProfile()
    {
        var root = Path.Combine(Path.GetTempPath(), "state with spaces");
        var home = Path.Combine(Path.GetTempPath(), "hermes");
        var info = PersonalDesktop.AdapterStart("python.exe", home, root);
        Assert.True(info.CreateNoWindow);
        Assert.False(info.UseShellExecute);
        Assert.True(info.RedirectStandardInput);
        Assert.Equal(root, info.Environment["MASH_DESKTOP_STATE"]);
        Assert.Equal(root, info.Environment["FGO_PET_STAGE_ROOT"]);
        Assert.Equal(Path.Combine(home, "profiles", "mash"), info.Environment["HERMES_HOME"]);
        Assert.DoesNotContain("API_SERVER_KEY", info.Environment.Keys);
        Assert.Contains("-I", info.ArgumentList);
        Assert.Contains("-B", info.ArgumentList);
    }
}
