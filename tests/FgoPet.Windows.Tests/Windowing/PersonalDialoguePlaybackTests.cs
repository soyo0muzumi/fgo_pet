using System.Windows.Media;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FgoPet.Windows.Tests.Windowing;

public sealed partial class StageR4DesktopWebTests
{
    private const string DialogueRoot = "FGO_PET_TEST_DIALOGUE_ROOT";

    private sealed class DialogueBankFactAttribute : FactAttribute
    {
        public DialogueBankFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DialogueRoot)))
                Skip = "Requires a prepared personal dialogue bank in " + DialogueRoot;
        }
    }

    [DialogueBankFact]
    public Task PersonalDialoguePlayback_MutedBankAndNarrationInterruption() => StaRunner.RunAsync(async () =>
    {
        var library = new StageInteractionVoiceLibrary(Environment.GetEnvironmentVariable(DialogueRoot)!);
        using var gate = new StageVoiceGate();
        using var voice = new StageInteractionVoice(library, null, gate, NullLogger<StageInteractionVoice>.Instance);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        voice.LibraryChanged += () => loaded.TrySetResult();
        var role = new ActiveRoleState("official.mash.paladin", "paladin", "1.0.26", "mash_kyrielight");
        voice.Select(role, true);
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var clips = PilotField<Dictionary<string, StageVoiceClip>>(voice, "clips");
        Assert.Equal(19, voice.ReplyVoices().Length);
        Assert.DoesNotContain(PersonalDialogueVoice.Arrival, voice.ReplyVoices());
        var lines = clips.Where(pair => PersonalDialogueVoice.IsClip(pair.Key)).ToArray();
        Assert.Equal(20, lines.Length);

        foreach (var (_, clip) in lines)
        {
            PilotField<MediaPlayer>(clip, "player").IsMuted = true;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var samples = new List<double>();
            await clip.PlayAsync(0, samples.Add, deadline.Token);
            Assert.Contains(samples, level => level > 0);
            Assert.All(samples, level => Assert.InRange(level, 0, 1));
        }

        var generation = voice.Generation;
        Assert.False(voice.TryReact("D02", role, 65, generation, automatic: false));
        Assert.True(voice.TryReact("D02", role, 65, generation, automatic: true));
        Assert.True(voice.Speaking);
        Assert.Empty(voice.ReplyVoices());
        using (gate.BeginSpeech())
        {
            Assert.False(voice.Speaking);
            Assert.False(voice.Playing);
            Assert.Equal(0, voice.Mouth);
        }
        await Task.Delay(700);
        Assert.True(voice.CanStartAutomatic);
        Assert.Empty(voice.ReplyVoices());
        Assert.False(voice.TryReact("D05", role, 65, voice.Generation, automatic: true));
        voice.Select(role with { PackageVersion = "1.0.16" }, true);
        Assert.Equal(0, voice.Count);
    }, TimeSpan.FromMinutes(3));
}
