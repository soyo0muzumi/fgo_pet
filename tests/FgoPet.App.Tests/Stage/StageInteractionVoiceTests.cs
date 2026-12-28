using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using FgoPet.App.Stage;
using FgoPet.Core.Speech;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class StageInteractionVoiceTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("stage-pilot-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    private void WriteLibrary(params string[] ids)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "Voice", "Interactions", "mash-v1")).FullName;
        byte[] data = Convert.FromHexString("524946462800000057415645666D7420100000000100010044AC00008858010002001000646174610400000000000000");
        foreach (var id in ids) File.WriteAllBytes(Path.Combine(dir, id+".wav"), data);
        var clips = ids.Select(id => new { id, frames = 2, bytes = 48, sha256 = Convert.ToHexString(SHA256.HashData(data)) });
        File.WriteAllText(Path.Combine(dir,"index.json"), JsonSerializer.Serialize(new { version = 1, clips }));
    }

    [Fact]
    public async Task VerifiesAllAudioAndRejectsDuplicatesOrDamagedFiles()
    {
        WriteLibrary("M01","M08","M18","M23","M32");
        var library = new StageInteractionVoiceLibrary(root);
        Assert.Equal(5, (await library.LoadAsync(default)).Count);
        File.WriteAllBytes(Path.Combine(root,"Voice","Interactions","mash-v1","M32.wav"), new byte[48]);
        Assert.Equal(4, (await library.LoadAsync(default)).Count);
        WriteLibrary("M08","M08");
        Assert.Empty(await library.LoadAsync(default));
        WriteLibrary("M06");
        Assert.Empty(await library.LoadAsync(default));
    }

    [Fact]
    public async Task FullSelectionIncludesTheOriginalTwentyAndThreeSocialLines()
    {
        WriteLibrary("M01","M02","M03","M04","M07","M08","M09","M10","M13","M15","M16","M18",
            "M19","M21","M22","M23","M24","M29","M32","M35","M36","M37","M40");
        Assert.Equal(23,(await new StageInteractionVoiceLibrary(root).LoadAsync(default)).Count);
    }

    [Theory]
    [InlineData("lift_head","M15")]
    [InlineData("lift_limb","M16")]
    [InlineData("land_quick","M19")]
    [InlineData("land_dizzy","M21")]
    [InlineData("focus_enter","M29")]
    [InlineData("caught","M13")]
    public void InteractionRequiresItsOwnPaintAndOnlyFiresOnce(string phase,string clip)
    {
        var cues = new StageReactionCues();
        cues.Arm(phase,TimeSpan.Zero);
        var id=cues.Id!;
        Assert.Null(cues.Consume(id,"land",TimeSpan.Zero));
        Assert.Equal(clip,cues.Consume(id,phase,TimeSpan.FromMilliseconds(900)));
        Assert.Null(cues.Consume(id,phase,TimeSpan.FromMilliseconds(901)));
        cues.Arm(phase,TimeSpan.Zero);
        Assert.Null(cues.Consume(cues.Id!,phase,TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task DailyLibraryAcceptsOnlyTheTenApprovedTakes()
    {
        WriteLibrary("M01","M08","M18","M23","M32","M02","M03","M04","M09","M22");
        var library = new StageInteractionVoiceLibrary(root);
        Assert.Equal(10, (await library.LoadAsync(default)).Count);
        WriteLibrary("M22", "M27");
        Assert.Empty(await library.LoadAsync(default));
    }

    [Fact]
    public async Task SocialLibraryAddsOnlyGreetingInvitationAndQuestion()
    {
        WriteLibrary("M01","M02","M03","M04","M08","M09","M18","M22","M23","M32","M36","M37","M40");
        var library = new StageInteractionVoiceLibrary(root);
        Assert.Equal(13, (await library.LoadAsync(default)).Count);
        WriteLibrary("M36","M37","M40","M42");
        Assert.Empty(await library.LoadAsync(default));
    }

    [Fact]
    public void ACallRequiresItsOwnReceiptWithinThePickupAndIsNeverReplayed()
    {
        var cues = new StageReactionCues();
        cues.Arm("invitation", TimeSpan.Zero);
        var id = cues.Id!;
        Assert.Null(cues.Consume(id,"question",TimeSpan.FromSeconds(3.7)));
        Assert.Equal("M37",cues.Consume(id,"invitation",TimeSpan.FromSeconds(3.8)));
        Assert.Null(cues.Consume(id,"invitation",TimeSpan.FromSeconds(4)));
        cues.Arm("question",TimeSpan.Zero);
        Assert.Equal("M40",cues.Consume(cues.Id!,"question",TimeSpan.FromSeconds(3.8)));
        cues.Arm("invitation",TimeSpan.Zero);
        Assert.Null(cues.Consume(cues.Id!,"invitation",TimeSpan.FromSeconds(6)));
        cues.Arm("greet_proactive",TimeSpan.Zero,625);
        Assert.Equal("M36",cues.Consume(cues.Id!,"greet_proactive",TimeSpan.FromMilliseconds(1120)));
        cues.Arm("rest_wake",TimeSpan.Zero);
        var peek = cues.Id!;
        Assert.Equal("M03",cues.Consume(peek,"rest_wake",TimeSpan.FromMilliseconds(1800)));
        Assert.Null(cues.Consume(peek,"rest_wake",TimeSpan.FromMilliseconds(1900)));
        cues.Arm("rest_stand",TimeSpan.Zero);
        Assert.Equal("M36",cues.Consume(cues.Id!,"rest_stand",TimeSpan.FromSeconds(8)));
        cues.Arm("rest_stand",TimeSpan.Zero);
        Assert.Null(cues.Consume(cues.Id!,"rest_stand",TimeSpan.FromSeconds(14)));
    }

    [Fact]
    public void NewCheekAndTeasingCuesKeepTheSharedLimitAndOlderSequences()
    {
        var series=new StageTouchSequence();
        string? Pick(int second,string take="M08")=>series.Pick(take,TimeSpan.FromSeconds(second),true);
        Assert.Equal("M08",Pick(0));
        Assert.Equal("M09",Pick(4));
        Assert.Equal("M10",Pick(8));
        Assert.Null(Pick(11,"M01"));
        Assert.Equal("M08",Pick(22));
        Assert.Equal("M09",Pick(26));
        Assert.Equal("M07",Pick(30,"M01"));
        Assert.Null(Pick(33));
        Assert.Equal("M08",Pick(44));
        Assert.Equal("M09",Pick(48));
        Assert.Equal("M01",Pick(52,"M01"));
    }

    [Fact]
    public void TouchVariationsShareTheWindowAndResetAfterQuiet()
    {
        var sequence = new StageTouchSequence();
        Assert.Equal("M01", sequence.Pick("M01", TimeSpan.Zero));
        Assert.Equal("M02", sequence.Pick("M01", TimeSpan.FromSeconds(4)));
        Assert.Equal("M08", sequence.Pick("M08", TimeSpan.FromSeconds(7)));
        Assert.Null(sequence.Pick("M01", TimeSpan.FromSeconds(10)));
        Assert.Equal("M01", sequence.Pick("M01", TimeSpan.FromSeconds(23)));
        Assert.Equal("M02", sequence.Pick("M01", TimeSpan.FromSeconds(30)));
        Assert.Equal("M04", sequence.Pick("M01", TimeSpan.FromSeconds(37)));
        sequence.Reset();
        Assert.Equal("M08", sequence.Pick("M08", TimeSpan.FromSeconds(40)));
        Assert.Equal("M09", sequence.Pick("M08", TimeSpan.FromSeconds(44)));
    }

    [Fact]
    public void FullBowsDoNotUseUpBothCheekVoices()
    {
        var sequence = new StageTouchSequence();
        Assert.Equal("M01", sequence.Pick("M01", TimeSpan.Zero));
        Assert.Equal("M02", sequence.Pick("M01", TimeSpan.FromSeconds(7)));
        Assert.Equal("M04", sequence.Pick("M01", TimeSpan.FromSeconds(14)));
        Assert.Equal("M08", sequence.Pick("M08", TimeSpan.FromSeconds(20)));
        Assert.Equal("M09", sequence.Pick("M08", TimeSpan.FromSeconds(24.25)));
        Assert.Equal("M01", sequence.Pick("M01", TimeSpan.FromSeconds(28)));
    }

    [Fact]
    public void SilentTouchesDoNotKeepEitherWindowClosed()
    {
        var sequence = new StageTouchSequence();
        Assert.Equal("M08", sequence.Pick("M08", TimeSpan.Zero));
        Assert.Equal("M09", sequence.Pick("M08", TimeSpan.FromSeconds(4.25)));
        Assert.Equal("M09", sequence.Pick("M08", TimeSpan.FromSeconds(8.5)));
        Assert.Null(sequence.Pick("M08", TimeSpan.FromSeconds(12.75)));
        Assert.Equal("M01", sequence.Pick("M01", TimeSpan.FromSeconds(17)));
        Assert.Equal("M08", sequence.Pick("M08", TimeSpan.FromSeconds(23)));
    }

    [Fact]
    public void GestureVoiceBudgetStartsOnItsOwnFirstBodyFrameOnly()
    {
        foreach (var (action, clip, offset) in new[] { ("nod", "M22", 1250), ("greet_proactive", "M36", 450) })
        {
            var cues = new StageReactionCues();
            cues.Arm(action, TimeSpan.Zero, 625, "frame");
            var id = cues.Id!;
            var start = TimeSpan.FromMilliseconds(4400);
            Assert.Null(cues.Consume(id, action, TimeSpan.FromMilliseconds(100)));
            Assert.Equal(id, cues.Id);
            Assert.Null(cues.Consume("other", action, start));
            cues.BodyDrawn("wrong", start);
            Assert.Null(cues.Consume(id, action, start));
            cues.Arm(action, TimeSpan.Zero, 625, "frame");
            id = cues.Id!;
            cues.BodyDrawn("frame", start);
            var beat = start + TimeSpan.FromMilliseconds(offset);
            Assert.Equal(clip, cues.Consume(id, action, beat));
            Assert.Null(cues.Consume(id, action, beat));
            cues.Arm(action, TimeSpan.Zero, 625, "frame");
            cues.BodyDrawn("frame", start);
            cues.BodyDrawn("frame", start + TimeSpan.FromMilliseconds(900));
            Assert.Null(cues.Consume(cues.Id!, action, beat + TimeSpan.FromMilliseconds(600)));
            cues.Arm(action, TimeSpan.Zero, 625, "frame");
            cues.Reset();
            cues.BodyDrawn("frame", start);
            Assert.Null(cues.Id);
        }
    }

    [Fact]
    public void NodAndThinkingAreSingleUseAndMissedCuesExpire()
    {
        var cues = new StageReactionCues();
        cues.Arm("nod", TimeSpan.Zero, 625);
        var id = cues.Id!;
        Assert.Equal("M22", cues.Consume(id, "nod", TimeSpan.FromMilliseconds(1200)));
        Assert.Null(cues.Consume(id, "nod", TimeSpan.FromMilliseconds(1250)));
        cues.Arm("nod", TimeSpan.Zero, 625);
        Assert.Null(cues.Consume(cues.Id!, "nod", TimeSpan.FromMilliseconds(1900)));
        cues.Arm("thinking", TimeSpan.Zero);
        Assert.Equal("M03", cues.Consume(cues.Id!, "thinking", TimeSpan.FromMilliseconds(1050)));
    }

    [Fact]
    public void PreferencesAreOptInIndependentAndBounded()
    {
        var store = new StageR4PreferenceStore(root);
        Assert.False(store.Current.InteractionVoiceEnabled);
        Assert.Equal(65, store.Current.InteractionVoiceVolume);
        Assert.True(store.TryUpdate(p=>p with { InteractionVoiceEnabled=true, InteractionVoiceVolume=83, VoiceEnabled=false }));
        Assert.False(store.TryUpdate(p=>p with { InteractionVoiceVolume=101 }));
        var read = new StageR4PreferenceStore(root).Current;
        Assert.True(read.InteractionVoiceEnabled);
        Assert.Equal(83, read.InteractionVoiceVolume);
        Assert.False(read.VoiceEnabled);
    }

    [Fact]
    public void LateAndOverlappingSpeechCannotReopenTheVoiceChannel()
    {
        using var gate = new StageVoiceGate();
        Assert.True(gate.TryStart(out var first));
        Assert.False(gate.TryStart(out _));
        var stage = gate.BeginSpeech();
        Assert.True(first.IsCancellationRequested);
        gate.SetReading(true);
        stage.Dispose();
        Assert.False(gate.TryStart(out _));
        gate.SetReading(false);
        Assert.True(gate.TryStart(out var next));
        gate.End(first);
        Assert.False(gate.TryStart(out _));
        gate.Stop();
        Assert.True(next.IsCancellationRequested);
        gate.End(next);
        Assert.True(gate.TryStart(out _));
    }

    [Fact]
    public void ACompletedReadBetweenCheckingTheBeatAndClaimingTheChannelDropsTheOldReaction()
    {
        using var gate = new StageVoiceGate();
        var armed = gate.Generation;
        gate.SetReading(true);
        gate.SetReading(false);
        Assert.False(gate.TryStart(out _, expectedGeneration: armed));
        Assert.True(gate.TryStart(out var fresh, expectedGeneration: gate.Generation));
        gate.End(fresh);
        var before = gate.Generation;
        using (gate.BeginSpeech()) Assert.True(gate.Occupied);
        Assert.False(gate.TryStart(out _, expectedGeneration: before));
    }

    [Fact]
    public void AutomaticReactionsLeaveABreathAfterTheLastSpeechAndDoNotDelayACheekTouch()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var gate = new StageVoiceGate(clock);
        Assert.True(gate.AutomaticAllowed);
        using var stage = gate.BeginSpeech();
        gate.SetReading(true);
        stage.Dispose();
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(gate.AutomaticAllowed);
        gate.SetReading(false);
        Assert.False(gate.TryStart(out _, automatic: true));
        clock.Advance(TimeSpan.FromMilliseconds(599));
        Assert.False(gate.AutomaticAllowed);
        Assert.True(gate.TryStart(out var touched));
        gate.End(touched);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(gate.TryStart(out _, automatic: true));
        clock.Advance(TimeSpan.FromMilliseconds(449));
        Assert.True(gate.TryStart(out var automatic, automatic: true));
        gate.SetReading(true);
        Assert.True(automatic.IsCancellationRequested);
        gate.SetReading(false);
        clock.Advance(TimeSpan.FromMilliseconds(600));
        gate.End(automatic); // late end must not move the boundary
        Assert.True(gate.AutomaticAllowed);
    }

    [Fact]
    public void ReleasingOneOfTwoOverlappingStageReadersDoesNotReopenTheChannel()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var gate = new StageVoiceGate(clock);
        var one = gate.BeginSpeech();
        var two = gate.BeginSpeech();
        one.Dispose();
        one.Dispose();
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.False(gate.TryStart(out _));
        two.Dispose();
        Assert.False(gate.AutomaticAllowed);
        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.True(gate.TryStart(out _, automatic: true));
    }

    [Fact]
    public void ReaderPreparationInterruptsStageAudioAndCannotReviveItsPreviousLease()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var gate = new StageVoiceGate(clock);
        using var first = gate.BeginSpeech(out var speaking);
        using var second = gate.BeginSpeech(out var replacing);
        Assert.False(speaking.IsCancellationRequested);
        Assert.False(replacing.IsCancellationRequested);
        gate.SetReading(true);
        Assert.True(speaking.IsCancellationRequested);
        Assert.True(replacing.IsCancellationRequested);
        using (gate.BeginSpeech(out var blocked)) Assert.True(blocked.IsCancellationRequested);
        gate.SetReading(false);
        using var fresh = gate.BeginSpeech(out var current);
        first.Dispose();
        second.Dispose();
        Assert.False(current.IsCancellationRequested);
        Assert.False(gate.TryStart(out _));
        fresh.Dispose();
        Assert.False(gate.AutomaticAllowed);
        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.True(gate.AutomaticAllowed);
        Assert.True(speaking.IsCancellationRequested);
    }

    [Fact]
    public void AnAbortedOpenDoesNotCountAsAPlayedClipAndDisposalCancelsPendingReaders()
    {
        using var gate = new StageVoiceGate();
        Assert.True(gate.TryStart(out var attempt));
        gate.End(attempt, played: false);
        Assert.True(gate.AutomaticAllowed);
        using var read = gate.BeginSpeech(out var pending);
        gate.Dispose();
        Assert.True(pending.IsCancellationRequested);
        using (gate.BeginSpeech(out var closed)) Assert.True(closed.IsCancellationRequested);
        Assert.False(gate.TryStart(out _));
    }

    [Fact]
    public void PhysicalReactionsKeepTheirEstablishedTimingWhileSocialCuesAllowAPause()
    {
        foreach (var name in new[] { "head_pat", "poke_cheek", "caught", "land", "land_dizzy", "land_quick", "lift_head", "lift_limb" })
            Assert.False(StageReactionCues.IsAutomatic(name));
        foreach (var name in new[] { "invitation", "question", "nod", "thinking", "greet_proactive",
                     "rest_wake", "rest_stand", "happy", "surprised", "shy", "focus_enter", "focus_exit" })
            Assert.True(StageReactionCues.IsAutomatic(name));
    }

    [Fact]
    public void SpeechBetweenAnActionAndItsFirstFrameInvalidatesThePendingCue()
    {
        using var gate = new StageVoiceGate();
        var before = gate.Generation;
        using (gate.BeginSpeech()) Assert.True(gate.Occupied);
        Assert.NotEqual(before, gate.Generation);
        before = gate.Generation;
        gate.SetReading(true);
        gate.SetReading(false);
        Assert.NotEqual(before, gate.Generation);
    }

    [Fact]
    public void OnlyFrontFacingTouchesGetTheTurnAllowance()
    {
        var cues = new StageReactionCues();
        cues.Arm("poke_cheek", TimeSpan.Zero, 300);
        Assert.Equal("M08", cues.Consume(cues.Id!, "poke_cheek", TimeSpan.FromMilliseconds(410)));
        cues.Arm("poke_cheek", TimeSpan.Zero, 300);
        Assert.Null(cues.Consume(cues.Id!, "poke_cheek", TimeSpan.FromMilliseconds(651)));
        cues.Arm("head_pat", TimeSpan.Zero, 300);
        Assert.Equal("M01", cues.Consume(cues.Id!, "head_pat", TimeSpan.FromMilliseconds(1240)));
        cues.Arm("land", TimeSpan.Zero, 625);
        Assert.Null(cues.Consume(cues.Id!, "land", TimeSpan.FromMilliseconds(1310)));
    }

    [Fact]
    public void SlowerTurnAllowsFirstContactButDoesNotKeepStaleCues()
    {
        var cues = new StageReactionCues();
        cues.Arm("poke_cheek", TimeSpan.Zero, 625);
        Assert.Equal("M08", cues.Consume(cues.Id!, "poke_cheek", TimeSpan.FromMilliseconds(760)));
        cues.Arm("poke_cheek", TimeSpan.Zero, 625);
        Assert.Null(cues.Consume(cues.Id!, "poke_cheek", TimeSpan.FromMilliseconds(976)));
        cues.Arm("head_pat", TimeSpan.Zero, 625);
        Assert.Equal("M01", cues.Consume(cues.Id!, "head_pat", TimeSpan.FromMilliseconds(1580)));
        cues.Arm("head_pat", TimeSpan.Zero, 625);
        Assert.Null(cues.Consume(cues.Id!, "head_pat", TimeSpan.FromMilliseconds(1826)));
    }

    [Fact]
    public void HeadPatAcceptsTheAuthoredSmileButDropsALateReceipt()
    {
        var cues = new StageReactionCues();
        cues.Arm("head_pat", TimeSpan.Zero);
        Assert.Equal("M01", cues.Consume(cues.Id!, "head_pat", TimeSpan.FromMilliseconds(850)));
        cues.Arm("head_pat", TimeSpan.FromSeconds(6));
        Assert.Null(cues.Consume(cues.Id!, "head_pat", TimeSpan.FromMilliseconds(7201)));
        Assert.Null(cues.Id);
    }

    [Fact]
    public void DrawReceiptBoundToActionTimeAndGeneration()
    {
        var cues = new StageReactionCues();
        cues.Arm("head_pat", TimeSpan.Zero);
        var id = cues.Id!;
        Assert.Null(cues.Consume(id, "land", TimeSpan.Zero));
        Assert.Null(cues.Consume("wrong", "head_pat", TimeSpan.Zero));
        Assert.Equal("M01", cues.Consume(id, "head_pat", TimeSpan.FromMilliseconds(90)));
        Assert.Null(cues.Consume(id, "head_pat", TimeSpan.FromMilliseconds(91)));
        cues.Arm("poke_cheek", TimeSpan.Zero);
        Assert.Null(cues.Consume(cues.Id!, "poke_cheek", TimeSpan.FromMilliseconds(400)));
        cues.Arm("land", TimeSpan.Zero);
        var old = cues.Id!;
        cues.Reset();
        Assert.Null(cues.Consume(old, "land", TimeSpan.Zero));
    }
}
