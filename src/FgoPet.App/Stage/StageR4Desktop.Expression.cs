using System.Security.Cryptography;
using System.Text;
using FgoPet.Kernel.Presentation;
using FgoPet.StageRpc;
using FgoPet.UiSdk;
using Microsoft.Extensions.Logging;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private string? lastExpressionFrame;
    private PersonalExpressionFrame? lastTracking;
    private PersonalExpressionNote? expressionNote;
    // Null until the renderer confirms it can provide first-draw receipts.
    private bool? hasThinkingClip;

    private void InvalidateExpression(string reason)
    {
        dialogueOffer = null;
        StopDialogue();
        turnOwner = default;
        performance.Expressions.Stop(reason);
        expressionNote = null;
    }

    private async Task<PersonalExpressionResult> ExpressAsync(StageRpcRequest request,
        StagePerformanceIntent intent, CancellationToken token)
    {
        var adapter = request.Adapter;
        var requestRun = Field(request.Payload, "expressionRun");
        var letter = Field(request.Payload, "expressionLetter");
        var sample = observationSample;
        if (requestRun is null || letter is null || runtime.ActiveRole is not { } role ||
            role != sample.Role || role.PackageId != Field(request.Payload, "roleId") ||
            !PersonalStageObservation.CanSend(adapter, sample.Adapter, role.PackageId, sample.Role?.PackageId,
                elapsed.Elapsed - sample.At))
            return PersonalExpressionResult.Reject("unavailable");
        // The mirror and profile are read once at admission. Turn / letter changes invalidate
        // the connection binding on the dispatcher, so animation ticks never read the archive.
        if (requestRun != run || !turnOwner.Matches(role, adapter) ||
            bridge.GetViewState().ActiveLetterId != letter)
            return PersonalExpressionResult.Reject("stale_turn");
        var clip = Field(request.Payload, "dialogueVoice");
        var offer = dialogueOffer;
        if (clip is not null && (!ContactSounds || offer?.Allows(role, adapter, letter, requestRun, clip) != true))
            return PersonalExpressionResult.Reject("unsupported");

        string? Blocked(bool drawn)
        {
            if (disposed || role != runtime.ActiveRole || !ReferenceEquals(adapter, bridge.ConnectedAdapter) ||
                !turnOwner.Matches(role, adapter) || (run != requestRun && (!drawn || run is not null)))
                return "stale_turn";
            if (hasThinkingClip is null || rendererPaused || petStage?.IsVisible != true || PetHost?.State != WebSurfaceState.Ready ||
                routes.FocusInProgress || proactive.QuietForMotion || preferences.Current.ReduceMotion)
                return "unavailable";
            if (petDragging || handoffActive || HasReport || pending is not null || fetchAction is not null ||
                elapsed.Elapsed < attachmentCatchUntil || activeReminder is not null || proactive.Bubble is not null)
                return "busy";
            return null;
        }

        var actions = pack.LoadedActions(role, hasThinkingClip == true);
        if ((intent.ActionId is { } action && !PersonalStageObservation.MappedActions(actions.Declared, actions.Clips).Contains(action)) ||
            (intent.Emotion is { } emotion && !actions.Emotions.Contains(emotion)))
            return PersonalExpressionResult.Reject("unsupported");

        var requestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestRun)))[..16].ToLowerInvariant();
        void Trace(string phase, string outcome, string? reason = null) =>
            log.LogInformation("Stage expression {TimeUtc} {RequestHash} {Phase} {Outcome} {Code}",
                DateTimeOffset.UtcNow, requestHash, phase, outcome, reason);
        var owner = turnOwner;
        void Rendered()
        {
            if (clip is null || offer is null) return;
            var started = ReferenceEquals(offer, dialogueOffer) && Blocked(false) is null &&
                PlayReaction(clip, expectedGeneration: offer.Generation, correlation: requestHash);
            Trace("voice", started ? "accepted" : "suppressed");
        }
        void Ended(PersonalExpressionEnd result)
        {
            if (clip is not null && result.Reason != "settled" && voice.CurrentClip == clip) StopDialogue();
            Trace("playback", result.Outcome, result.Reason);
            if (owner.Matches(runtime.ActiveRole, bridge.ConnectedAdapter) &&
                turnOwner.Matches(role, adapter) && (run is null || run == requestRun))
                expressionNote = new(owner, letter, result, elapsed.Elapsed);
        }
        Trace("dispatch", "requested");
        try
        {
            var result = await performance.Expressions.StartAsync(requestRun, intent, Blocked, token,
                Ended, () => run == requestRun, Rendered);
            Trace("result", result.Outcome, result.Reason);
            return result;
        }
        catch (OperationCanceledException)
        {
            Trace("result", "interrupted", "cancelled");
            throw;
        }
    }
}
