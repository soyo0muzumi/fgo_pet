using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageR4ProjectionTests
{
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
