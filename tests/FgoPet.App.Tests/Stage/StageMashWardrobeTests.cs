using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.Core.Portraits;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class StageMashWardrobeTests
{
    private static ActiveRoleState Role(string appearance, string version, string family = StageMashWardrobe.PackageId,
        string servant = StageMashWardrobe.ServantId) => new(family, appearance, version, servant);

    [Theory]
    [InlineData("paladin", "1.0.17", true, false, false, false)]
    [InlineData("paladin", "1.0.22", true, false, false, true)]
    [InlineData("paladin", "1.0.25", true, true, false, true)]
    [InlineData("paladin", "1.0.26", true, true, true, true)]
    [InlineData("voyager", "1.0.27", true, true, true, true)]
    [InlineData("voyager", "1.0.26", false, false, false, false)]
    [InlineData("paladin", "1.0.27", false, false, false, false)]
    public void OutfitSharesOnlyItsApprovedVoiceContract(string appearance, string version, bool voice,
        bool full, bool contact, bool touch)
    {
        var role = Role(appearance, version);
        Assert.Equal(voice, StageMashWardrobe.HasVoice(role));
        Assert.Equal(full, StageMashWardrobe.FullInteractions(role));
        Assert.Equal(contact, StageMashWardrobe.ContactSounds(role));
        Assert.Equal(touch, StageMashWardrobe.TouchVariations(role));
    }

    [Fact]
    public void DifferentIdentityNeverBorrowsMashesVoiceOrWardrobe()
    {
        Assert.False(StageMashWardrobe.HasVoice(Role("voyager", "1.0.27", "unrelated.pack")));
        Assert.False(StageMashWardrobe.ContactSounds(Role("voyager", "1.0.27", servant: "other_servant")));
        var current = Role("paladin", "1.0.26");
        Assert.True(StageWardrobe.IsWardrobeChange(current, new(StageMashWardrobe.PackageId, "voyager", "1.0.27")));
        Assert.False(StageWardrobe.IsWardrobeChange(current, new("other.pack", "voyager", "1.0.27")));
        Assert.False(StageWardrobe.IsWardrobeChange(current, new(StageMashWardrobe.PackageId, "paladin", "1.0.26")));
    }
}
