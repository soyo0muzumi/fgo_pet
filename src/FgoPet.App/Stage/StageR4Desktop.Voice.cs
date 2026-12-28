using FgoPet.App.Runtime;
using FgoPet.App.Windowing;
using FgoPet.Extensibility;
using FgoPet.Kernel.Presentation;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private readonly StageReactionCues reaction = new();
    private readonly StageLetterOffer letterOffer = new();
    private StagePerformanceIntent? observedIntent;
    private object? reactionItem;
    private object? speakingInvitation;

    private void StopDialogue()
    {
        speakingInvitation = null;
        if (PersonalDialogueVoice.IsClip(voice.CurrentClip)) voice.Stop();
    }

    private void CheckDialogue(object? invitation, string? foreground)
    {
        var arrival = voice.CurrentClip == PersonalDialogueVoice.Arrival;
        if (!arrival) speakingInvitation = null;
        if (!PersonalDialogueVoice.IsClip(voice.CurrentClip)) return;
        if (activeReminder is not null || pending is not null || foreground is not null || handoffActive ||
            !VoiceAllowed || (arrival
                ? invitation is null || !ReferenceEquals(speakingInvitation, invitation) || !proactive.CanCall
                : invitation is not null))
            StopDialogue();
    }

    private void SocialReaction(StagePerformanceIntent? intent, string action, string emotion, bool startingLetter)
    {
        var fresh = intent is not null && !ReferenceEquals(observedIntent, intent);
        observedIntent = intent;
        if (startingLetter)
        {
            if (proactive.Bubble is { } invitation && !proactive.HasNarration)
                ArmReaction("invitation", invitation);
            else if (proactive.Bubble is null && pending is { Questions: not null } question)
                ArmReaction("question", question);
            return;
        }
        if (!fresh || performance.HasNarration(intent) || HasReport || handoffActive) return;
        if (action == "greet_proactive" && intent?.ActionId == action)
            ArmReaction(action);
        else if (intent?.ActionId is null && action is "idle" or "sit" or "sleep" &&
            emotion is "happy" or "shy" or "surprised" && (reactionRandom ?? Random.Shared).NextDouble() < .1)
            ArmReaction(emotion);
    }
    private ActiveRoleState? reactionRole;
    private long reactionGeneration;
    private string? lastReactionId;
    private bool lastSpeaking;
    private bool lastWorking;
    private (string Session, ActiveRoleState? Role)? localFocus;
    private bool draggedWhileSpeaking;
    private string? grabbedZone;
    private bool FullInteractions => runtime.ActiveRole is { PackageId: "official.mash.paladin", PackageVersion: "1.0.25" or "1.0.26" };
    private bool ContactSounds => FullInteractions && runtime.ActiveRole?.PackageVersion == "1.0.26";
    private void BindLocalFocus(string session)
    {
        localFocus = (session, runtime.ActiveRole);
        if (FullInteractions && !handoffActive && !petDragging) ArmReaction("focus_enter");
    }

    // The owner must explicitly accept a delegated task. Opening a document,
    // receiving an attachment or creating an ordinary Todo does not qualify.
    internal void AcknowledgeTask()
    {
        if (FullInteractions && !handoffActive && !petDragging && Rest.Goal == RestGoal.Stand &&
            !HasReport && !ActivePersonalTurn) PlayReaction("M24");
    }

    private void CelebrateLocalTodo()
    {
        if (!dispatcher.CheckAccess())
        {
            _ = dispatcher.InvokeAsync(CelebrateLocalTodo);
            return;
        }
        // A just-finished focus session owns its greeting even before the
        // corresponding exit frame arrives.
        if (FullInteractions && reaction.Action != "focus_exit" && !handoffActive && !petDragging &&
            Rest.Goal == RestGoal.Stand && !HasReport && !ActivePersonalTurn)
            PlayReaction("M35");
    }

    private void FocusTransition(CompanionSignal signal)
    {
        if (!dispatcher.CheckAccess())
        {
            _ = dispatcher.InvokeAsync(() => FocusTransition(signal));
            return;
        }
        if (disposed || localFocus is not { } active || active.Session != signal.ActivityId ||
            signal.Kind is not (CompanionSignalKind.ActivityCompleted or CompanionSignalKind.ActivityStopped)) return;
        localFocus = null;
        if (signal is { Kind: CompanionSignalKind.ActivityCompleted, Phase: CompanionActivityPhase.Work } &&
            active.Role is not null && active.Role == runtime.ActiveRole && signal.RoleId == active.Role.ServantId &&
            lastWorking && !handoffActive && !petDragging)
            ArmReaction("focus_exit");
    }
    private bool VoiceAllowed => VoiceAllowedFor(false);
    private bool VoiceAllowedFor(bool enteringFocus) => !disposed && petStage?.IsVisible == true && !rendererPaused &&
        !proactive.FullScreen && !proactive.QuietForVoice && routes.FocusInProgress == enteringFocus &&
        preferences.Current is { InteractionVoiceEnabled: true, InteractionVoiceVolume: > 0, ReduceMotion: false };

    private void VoiceLibraryChanged() =>
        Host(DeskPropKind.Settings)?.PostEvent(new { type = "stage.changed" });

    private void SilenceReactions(bool mute = false)
    {
        reaction.Reset();
        reactionRole = null;
        handoffReceipt = null;
        voice.Stop(mute);
    }

    private void ArmReaction(string action, object? item = null)
    {
        reaction.Reset();
        reactionItem = item;
        reactionGeneration = voice.Generation;
        var finishingLift = action is "land" or "land_dizzy" or "land_quick" &&
            voice.CurrentClip is "M15" or "M16" && !voice.Reading;
        var available = StageReactionCues.IsAutomatic(action) ? voice.CanStartAutomatic : voice.CanStart;
        if (!VoiceAllowedFor(action == "focus_enter") || !available && !finishingLift) return;
        reactionRole = runtime.ActiveRole;
        reaction.Arm(action, elapsed.Elapsed, pack.FrontTurnDurationMs(reactionRole),
            performance.Expressions.Tracking?.ActionId == action ? performance.Expressions.FrameId : null);
        LogStage("voice.arm", "STAGE_REACTION_ARMED");
    }

    private bool ReactionDrawn(string id, string phase)
    {
        if (phase == "invitation" && (!proactive.CanCall || !ReferenceEquals(proactive.Bubble, reactionItem)) ||
            phase == "question" && (!HasPendingReport || !ReferenceEquals(pending, reactionItem))) return false;
        if (reactionRole != runtime.ActiveRole || reactionGeneration != voice.Generation ||
            reaction.Consume(id, phase, elapsed.Elapsed) is not { } clip)
            return false;
        reactionItem = null;
        if (phase == "invitation" && PersonalDesktop.Enabled && ContactSounds)
        {
            var invitation = proactive.Bubble;
            var choice = PersonalDialogueVoice.InvitationClip(clip, invitation?.TopicRefId is not null,
                proactive.RequestArrivalVoice);
            if (choice is not null && PlayReaction(choice, expectedGeneration: reactionGeneration,
                    correlation: proactive.BubbleTicket?[..12]) && choice == PersonalDialogueVoice.Arrival)
                speakingInvitation = invitation;
        }
        else PlayReaction(clip, phase is "happy" or "shy" or "surprised", reactionGeneration,
                StageReactionCues.IsAutomatic(phase));
        return true;
    }

    private bool PlayReaction(string clip, bool emotional = false, long? expectedGeneration = null, bool automatic = true,
        string? correlation = null)
    {
        var generation = expectedGeneration ?? voice.Generation;
        if (!VoiceAllowedFor(clip == "M29") || speech.Load().Connection.DoNotDisturb) return false;
        if (clip == "M21" && voice.CurrentClip is "M15" or "M16" && voice.Playing && !voice.Reading)
        {
            voice.Stop();
            generation++; // Only our own lift interruption can advance this cue.
        }
        if (!voice.TryReact(clip, runtime.ActiveRole, preferences.Current.InteractionVoiceVolume, generation,
                automatic && clip != "M23", emotional, correlation)) return false;
        SyncTimerCadence();
        return true;
    }
}
