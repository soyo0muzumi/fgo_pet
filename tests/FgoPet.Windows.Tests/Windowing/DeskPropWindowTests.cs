using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FgoPet.App.Windowing;
using Xunit;

namespace FgoPet.Windows.Tests.Windowing;

public sealed class DeskPropWindowTests
{
    [Fact]
    public void Manager_owns_one_window_for_each_prop_and_reopens_only_the_closed_prop()
    {
        StaRunner.Run(() =>
        {
            using var manager = new DeskPropWindowManager(Dispatcher.CurrentDispatcher);
            var kinds = Enum.GetValues<DeskPropKind>();
            var windows = kinds.Select(kind => manager.GetOrCreate(kind, CreateProp)).ToArray();
            Assert.Equal(5, windows.Distinct().Count());
            Assert.Same(windows[0], manager.GetOrCreate(kinds[0], CreateProp));
            windows[0].Close();
            Assert.NotSame(windows[0], manager.GetOrCreate(kinds[0], CreateProp));
            Assert.All(windows.Skip(1), window => Assert.False(window.IsClosed));
        });
    }

    [Fact]
    public void Drawer_docks_at_zero_dips_and_avoids_a_left_edge_prop_at_two_hundred_percent_dpi()
    {
        StaRunner.Run(() =>
        {
            var drawer = new DeskDrawerWindow(new Grid());
            try
            {
                Assert.True(drawer.TryDock(new(0, 0, 1920, 1080), new(2, 2), 60, 75, 0,
                    alignRight: false, occupied: [new(0, 0, 340, 270)]));
                Assert.Equal(0d, drawer.Left);
                Assert.Equal(135d, drawer.Top);
                Assert.Equal(60d, drawer.Width);
                Assert.Equal(75d, drawer.Height);
                Assert.False(drawer.TryDock(new(0, 0, 1920, 1080), new(2, 2), 60, 75, 0,
                    alignRight: false, occupied: [new(0, 0, 340, 1080)]));
            }
            finally { drawer.Close(); }
        });
    }

    [Fact]
    public void Prop_accepts_input_only_inside_a_current_hot_region()
    {
        StaRunner.Run(() =>
        {
            var prop = CreateProp();
            prop.Width = 200;
            prop.Height = 150;
            prop.ShowActivated = false;
            try
            {
                prop.Show();
                prop.UpdateLayout();
                Assert.False(prop.HitTestLocal(new(20, 20)));
                prop.UpdateHitRegions([new(10, 10, 30, 30)]);
                Assert.True(prop.HitTestLocal(new(20, 20)));
                Assert.False(prop.HitTestLocal(new(70, 70)));
                prop.UpdateHitRegions([]);
                Assert.False(prop.HitTestLocal(new(20, 20)));
            }
            finally { prop.Close(); }
        });
    }

    private static TransparentPropWindow CreateProp() => new(new Grid());
}
