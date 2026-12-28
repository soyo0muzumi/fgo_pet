using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.StageRpc;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class PersonalDialogueVoiceTests
{
    private static readonly string[] All = Enumerable.Range(1, 20).Select(i => $"D{i:00}").ToArray();

    [Fact]
    public void ASelectionNeedsTheExactDispatchAndCanNeverMoveToAnotherRun()
    {
        var role = new ActiveRoleState("official.mash.paladin", "paladin", "1.0.26", "mash_kyrielight");
        var session = new StageAdapterConnection("hermes-mash", "Mash", "1", "hermes", StageAdapterTier.L3,
            new(true, true, true, true, null, true, true, true, true, null), null, null);
        var offer = new PersonalDialogueOffer(new(role, session), "letter", ["D04", "D07"], 8);
        Assert.False(offer.Allows(role, session, "letter", "one", "D04"));
        offer.Bind("one");
        Assert.True(offer.Allows(role, session, "letter", "one", "D04"));
        Assert.False(offer.Allows(role, session, "other", "one", "D04"));
        Assert.False(offer.Allows(role, session with { }, "letter", "one", "D04"));
        Assert.False(offer.Allows(role with { PackageVersion = "1.0.16" }, session, "letter", "one", "D07"));
        Assert.False(offer.Allows(role, session, "letter", "one", "D13"));
        offer.Bind("two");
        Assert.False(offer.Allows(role, session, "letter", "two", "D07"));
    }

    [Theory]
    [InlineData(true, true, "D05")]
    [InlineData(true, false, null)]
    [InlineData(false, false, "M37")]
    public void TopicArrivalOnlyReplacesTheOneMatchingBeat(bool topic, bool requested, string? expected)
    {
        var cue = new StageReactionCues();
        cue.Arm("invitation", TimeSpan.Zero);
        var ticket = cue.Id!;
        Assert.Null(cue.Consume("stale", "invitation", TimeSpan.Zero));
        var clip = cue.Consume(ticket, "invitation", TimeSpan.FromSeconds(1));
        Assert.Equal(expected, PersonalDialogueVoice.InvitationClip(clip, topic, requested));
        Assert.Null(PersonalDialogueVoice.InvitationClip(cue.Consume(ticket, "invitation", TimeSpan.FromSeconds(2)), topic, requested));
    }

    [Fact]
    public async Task DialogueAndInteractionBanksFailIndependentlyAndKeepTheLongLine()
    {
        var root = Directory.CreateTempSubdirectory("stage-dialogue-");
        try
        {
            var library = new StageInteractionVoiceLibrary(root.FullName);
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "Voice", "Interactions"));
            void Seed(string name, string[] ids, int frames)
            {
                var folder = dir.CreateSubdirectory(name);
                var wav = new byte[44 + frames * 2];
                Convert.FromHexString("524946462800000057415645666D7420100000000100010044AC000088580100020010006461746104000000")
                    .CopyTo(wav, 0);
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), frames * 2);
                var sha256 = Convert.ToHexString(SHA256.HashData(wav));
                foreach (var id in ids) File.WriteAllBytes(Path.Combine(folder.FullName, id + ".wav"), wav);
                var clips = ids.Select(id => new { id, frames, bytes = wav.Length, sha256 });
                File.WriteAllText(Path.Combine(folder.FullName, "index.json"), JsonSerializer.Serialize(new { version = 1, clips }));
            }

            Seed("mash-v1", ["M01"], 2);
            Assert.Empty(await library.LoadDialogueAsync(default));
            Seed("mash-dialogue-v1", All, 167900);
            var lines = await library.LoadDialogueAsync(default);
            Assert.Equal(All, lines.Keys.Order().ToArray());
            Assert.Equal(335844, lines["D09"].WavBytes.Length);
            File.WriteAllBytes(Path.Combine(dir.FullName, "mash-dialogue-v1", "D09.wav"), new byte[335844]);
            Assert.Equal(19, (await library.LoadDialogueAsync(default)).Count);
            foreach (var bad in new[] { "D00", "D21", "D1", "D01.wav", "M22", "d01", "D０１", "D01" })
            {
                Seed("mash-dialogue-v1", ["D01", bad], 2);
                Assert.Empty(await library.LoadDialogueAsync(default));
                Assert.True((await library.LoadAsync(default)).ContainsKey("M01"));
            }
            Seed("mash-dialogue-v1", ["D09"], 176401);
            Assert.Empty(await library.LoadDialogueAsync(default));
            Seed("mash-v1", ["M01"], 167900);
            Assert.Empty(await library.LoadAsync(default));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void OnlyVerifiedReplyLinesAreOfferedAndCooldownNeverQueuesAnything()
    {
        var cadence = new PersonalDialogueVoice();
        Assert.Equal(19, cadence.Offer([..All, "M01", "D21"], TimeSpan.Zero).Length);
        Assert.Equal(new[] { "D02", "D20" }, cadence.Offer(["D02", "D05", "D20"], TimeSpan.Zero));
        Assert.False(PersonalDialogueVoice.IsReply("D05"));
        Assert.True(PersonalDialogueVoice.IsClip("D05"));
        cadence.Started("D02", TimeSpan.Zero);
        Assert.Empty(cadence.Offer(All, TimeSpan.FromMilliseconds(44999)));
        Assert.False(cadence.Available("D05", TimeSpan.FromSeconds(44)));
        Assert.Equal(new[] { "D03" }, cadence.Offer(["D02", "D03"], TimeSpan.FromSeconds(45)));
        cadence.Started("D05", TimeSpan.FromSeconds(70));
        Assert.Empty(cadence.Offer(All, TimeSpan.FromSeconds(90)));
        Assert.DoesNotContain("D02", cadence.Offer(All, TimeSpan.FromSeconds(299)));
        Assert.Contains("D02", cadence.Offer(All, TimeSpan.FromSeconds(300)));
        Assert.False(cadence.Available("D05", TimeSpan.FromSeconds(300)));
        Assert.True(cadence.Available("D05", TimeSpan.FromSeconds(370)));
    }

    [Theory]
    [InlineData("{}", true, true)]
    [InlineData("{\"dialogueVoice\":\"D02\"}", true, false)]
    [InlineData("{\"dialogueVoice\":\"D05\"}", false, true)]
    [InlineData("{\"dialogueVoice\":\"D20\"}", true, false)]
    [InlineData("{\"dialogueVoice\":\"D01\",\"dialogueVoice\":\"D02\"}", false, false)]
    [InlineData("{\"dialogueVoice\":\"../D01\"}", false, false)]
    [InlineData("{\"dialogueVoice\":\"M01\"}", false, false)]
    [InlineData("{\"dialogueVoice\":42}", false, false)]
    [InlineData("{\"dialogueVoice\":null}", false, false)]
    [InlineData("{\"dialogueVoice\":\"D08\",\"speech\":{}}", false, false)]
    public void RejectsAmbiguousOrWrongChannelSelections(string json, bool letter, bool arrival)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(letter, PersonalDialogueVoice.ValidRequest(doc.RootElement, invitation:false));
        Assert.Equal(arrival, PersonalDialogueVoice.ValidRequest(doc.RootElement, invitation:true));
    }
}
