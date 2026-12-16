using FgoPet.App.Stage;
using FgoPet.Kernel.Presentation;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageR4ProjectionTests
{
    [Theory]
    [InlineData("nod", "nod")]
    [InlineData("thinking", "thinking")]
    [InlineData("present_prop", "present_prop")]
    [InlineData("greet_proactive", "greet_proactive")]
    [InlineData("greet_ack", "greet_ack")]
    [InlineData("greet_exit", "greet_exit")]
    [InlineData("write_journal", "write_journal")]
    [InlineData("head_pat", "head_pat")]
    [InlineData("poke_cheek", "poke_cheek")]
    [InlineData("react_hand", "react_hand")]
    [InlineData("react_leg", "react_leg")]
    [InlineData("peek_side", "peek_side")]
    [InlineData("stretch_yawn", "stretch_yawn")]
    [InlineData("idle_tidy", "idle_tidy")]
    [InlineData("land_dizzy", "land_dizzy")]
    [InlineData(null, "idle")]
    [InlineData("idle", "idle")]
    [InlineData("unrecognised", "unknown")]
    public void Action_retains_supported_semantics_and_distinguishes_unknown_from_idle(string? action, string expected) =>
        Assert.Equal(expected, StageR4Projection.Action(new(StageAnimationPriority.Semantic, action, null, 0)));

    [Theory]
    [InlineData(0.04, "closed")]
    [InlineData(0.0401, "mouth_slight")]
    [InlineData(0.28, "mouth_slight")]
    [InlineData(0.2801, "mouth_open")]
    [InlineData(0.58, "mouth_open")]
    [InlineData(0.5801, "mouth_round")]
    public void Mouth_frames_respect_the_atlas_thresholds(double rms, string expected) =>
        Assert.Equal(expected, StageR4Projection.Mouth(rms));
}
