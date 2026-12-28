using System.IO;
using FgoPet.App.Stage;
using FgoPet.App.Windowing;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class StageFoleyTests
{
    [Fact]
    public void EachSurfaceOnlyPlaysItsOwnShortEffects()
    {
        Assert.Equal("paper-turn.wav", StageFoley.Resolve(DeskPropKind.Settings,false,null));
        Assert.Equal("pencil-stroke.wav", StageFoley.Resolve(DeskPropKind.Todo,false,null));
        Assert.Equal("brass-click.wav", StageFoley.Resolve(DeskPropKind.Focus,false,null));
        Assert.Equal("shoe-land.wav", StageFoley.Resolve(null,true,"land"));
        Assert.Equal("drawer-open.wav", StageFoley.Resolve(null,false,"open"));
        Assert.Equal("paper-grip.wav", StageFoley.Resolve(null,true,"grip"));
        Assert.Null(StageFoley.Resolve(null,false,"land"));
        Assert.Null(StageFoley.Resolve(DeskPropKind.Letter,false,"land"));
        Assert.Null(StageFoley.Resolve(null,true,"open"));
        Assert.Null(StageFoley.Resolve(null,true,"../paper-turn.wav"));
        Assert.Null(StageFoley.Resolve(DeskPropKind.Todo,false,"M23"));
        Assert.Null(StageFoley.Resolve(null,true,null));
    }

    [Fact]
    public void VolumeFollowsThePreviousSettingUntilExplicitlyChanged()
    {
        var root = Directory.CreateTempSubdirectory("stage-foley-");
        try
        {
            var store = new StageR4PreferenceStore(root.FullName);
            Assert.True(store.Current.EffectsEnabled);
            Assert.Null(store.Current.EffectsVolume);
            Assert.Equal(.275, StageFoley.Level(store.Current,.5,false,false), 5);
            Assert.Equal(0, StageFoley.Level(store.Current,0,false,false));
            Assert.True(store.TryUpdate(p => p with { EffectsVolume=80, InteractionVoiceEnabled=false }));
            Assert.False(store.TryUpdate(p => p with { EffectsVolume=101 }));
            Assert.False(store.TryUpdate(p => p with { EffectsVolume=-1 }));
            var prefs = new StageR4PreferenceStore(root.FullName).Current;
            Assert.Equal(80, prefs.EffectsVolume);
            Assert.Equal(.44, StageFoley.Level(prefs,0,false,false), 5);
            Assert.InRange(StageFoley.Level(prefs,.1,false,true),.01,.21);
            Assert.Equal(0, StageFoley.Level(prefs,.6,true,false));
            Assert.Equal(0, StageFoley.Level(prefs with { EffectsEnabled=false },1,false,false));
            Assert.Equal(0, StageFoley.Level(prefs with { EffectsVolume=0 },1,false,true));
        }
        finally { root.Delete(recursive:true); }
    }

    [Fact]
    public void ContactThrottleNeverQueuesLateEffects()
    {
        var gate = new StageFoley();
        Assert.True(gate.TryStart(TimeSpan.Zero));
        Assert.False(gate.TryStart(TimeSpan.FromMilliseconds(104)));
        Assert.True(gate.TryStart(TimeSpan.FromMilliseconds(105)));
        Assert.False(gate.TryStart(TimeSpan.FromMilliseconds(106)));
    }
}
