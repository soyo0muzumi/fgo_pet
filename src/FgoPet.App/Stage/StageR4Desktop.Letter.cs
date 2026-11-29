using System.Text.Json;
using System.Windows;
using FgoPet.App.Dialogue;
using FgoPet.App.Windowing;
using FgoPet.Dialogue.Contracts;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private StagePendingInteraction? pending;
    private NativeApprovalDialog? approval;
    private string? run;

    private async ValueTask<WebSurfaceCommandResult> LetterCommand(Window window, CompanionStageViewState state,
        string action, JsonElement data, string? id, CancellationToken token)
    {
        var letter = state.ActiveLetterId;
        switch (action)
        {
            case "letter.draft":
                if (Field(data, "text") is not { Length: <= 16000 } draft || Field(data, "letterId") != letter) return Fail();
                bridge.SaveDraft(state.RoleId, letter, draft);
                return Ok();
            case "letter.send":
                if (Field(data, "text") is not { Length: > 0 and <= 16000 } text || string.IsNullOrWhiteSpace(text) ||
                    Field(data, "letterId") != letter || !state.CanSendLetter) return Fail("LETTER_UNAVAILABLE");
                if (!bridge.TrySendLetter(new
                    {
                        state.RoleId, state.MainChannelId, letterId = letter, clientMessageId = $"msg_{Guid.NewGuid():N}",
                        modality = "text", text, topicRefId = topicId,
                    })) return Fail("STAGE_OFFLINE");
                performance.StopSpeech(FgoPet.Core.Speech.StageSpeechInterruption.NewTurn);
                bridge.SaveDraft(state.RoleId, letter, "");
                topicId = topicTitle = proactiveLetter = null;
                return Ok();
            case "letter.topic.clear":
                topicId = topicTitle = null;
                return Ok();
            case "letter.stop":
                performance.StopSpeech();
                return bridge.TryStopLetter(new { state.RoleId, state.MainChannelId, letterId = letter, runId = run })
                    ? Ok() : Fail("STAGE_OFFLINE");
            case "letter.approval":
            case "letter.answer":
                return HandleInteraction(window, action, state, data);
            case "letter.tear":
            case "letter.history.list":
            case "letter.history.get":
            case "letter.history.delete":
            case "letter.history.continue":
                var result = await bridge.RequestLetterAsync(action, JsonSerializer.SerializeToElement(new
                {
                    state.RoleId, state.MainChannelId, letterId = action == "letter.tear" ? letter : id,
                    query = Field(data, "query"), cursor = Field(data, "cursor"), limit = 50,
                    expectedRevision = Number(data, "expectedRevision"), reason = action == "letter.tear" ? "user_tear" : null,
                    mode = action == "letter.history.continue" ? "branch_new" : null,
                }, Json), token);
                return new(result.Ok, result.Data, result.ErrorCode);
            default: return Fail();
        }
    }

    private WebSurfaceCommandResult HandleInteraction(Window owner, string action, CompanionStageViewState state, JsonElement data)
    {
        if (pending is not { } request || request.RoleId != state.RoleId || request.LetterId != state.ActiveLetterId ||
            request.RequestId != Field(data, "id") || request.Revision != Number(data, "revision")) return Fail("STALE_REQUEST");
        if (action == "letter.approval" && request.Approval is { } frozen && approval is null)
        {
            var dialog = new NativeApprovalDialog(frozen) { Owner = owner };
            approval = dialog;
            try { dialog.ShowDialog(); }
            finally { approval = null; }
            if (pending != request) return Fail("STALE_REQUEST");
            pending = null;
            var decision = dialog.Decision switch
            {
                ChatApprovalDecision.Allow => "allow_once", ChatApprovalDecision.Deny => "deny", _ => "cancel",
            };
            return Decide(state, request, decision) ? Ok() : Fail("STAGE_OFFLINE");
        }
        if (action == "letter.answer" && request.Questions is { } && request.Expires > DateTimeOffset.UtcNow &&
            data.TryGetProperty("answers", out var answers) && answers.ValueKind == JsonValueKind.Array &&
            answers.GetArrayLength() is > 0 and <= 20 && bridge.TryPublishInteraction("interaction.answer_ask", new
            {
                state.RoleId, state.MainChannelId, request.LetterId, request.RunId, request.RequestId, request.Revision, answers,
            }))
        {
            pending = null;
            return Ok();
        }
        return Fail();
    }

    private bool Decide(CompanionStageViewState state, StagePendingInteraction request, string decision) =>
        bridge.TryPublishInteraction("interaction.decide_approval", new
        {
            request.RoleId, state.MainChannelId, request.LetterId, request.RunId, request.RequestId, request.Revision, decision,
        });

    private void OnTurn(string type, JsonElement data) => dispatcher.InvokeAsync(() =>
    {
        if (disposed) return;
        var state = bridge.GetViewState();
        if (Field(data, "roleId") != state.RoleId || Field(data, "letterId") != state.ActiveLetterId) return;
        if (type == "turn.started") run = Field(data, "runId");
        if (type is "turn.approval" or "turn.ask")
        {
            if (Field(data, "runId") is not { } runId || Field(data, "requestId") is not { } id ||
                Number(data, "revision") is not { } revision || !DateTimeOffset.TryParse(Field(data, "expiresAtUtc"), out var expires))
                return;
            var title = Field(data, "title");
            ChatWebApproval? frozen = null;
            JsonElement? questions = null;
            if (type == "turn.approval")
            {
                if (!data.TryGetProperty("frozenCommandOrArgs", out var details)) return;
                frozen = new ChatWebApproval(runId, id, revision, expires, title ?? "", details.ValueKind == JsonValueKind.String
                    ? details.GetString()! : details.GetRawText(), false, "")
                    { ActionTitle = title, PlainTextSummary = Field(data, "description") };
            }
            else if (data.TryGetProperty("questions", out var items) && items.ValueKind == JsonValueKind.Array &&
                items.GetArrayLength() is > 0 and <= 20) questions = items;
            else return;
            if (pending is { } existing && existing.RequestId == id && existing.Revision >= revision) return;
            approval?.Close();
            pending = new(state.RoleId, state.ActiveLetterId, runId, id, revision, expires, title, frozen, questions);
            PublishPending();
            return;
        }
        if (type is "turn.completed" or "turn.failed")
        {
            if (run == Field(data, "runId")) run = null;
            if (pending?.RunId == Field(data, "runId"))
            {
                pending = null;
                approval?.Close();
            }
        }
        if (type == "turn.delta" && Field(data, "channel") != "text") return;
        Host(DeskPropKind.Letter)?.PostEvent(new { type, data });
    });

    private void PublishPending()
    {
        if (pending is { } request)
            Host(DeskPropKind.Letter)?.PostEvent(new
            {
                type = request.Approval is null ? "turn.ask" : "turn.approval",
                data = new { request.RoleId, request.LetterId, request.RunId, request.RequestId, request.Revision,
                    expiresAtUtc = request.Expires, request.Title, request.Questions },
            });
    }

    private void TickInteraction()
    {
        var show = open.GetValueOrDefault(DeskPropKind.Letter)?.IsVisible == true;
        performance.SetHoldingLetter(pending is not null && !show);
        if (pending is not { } request) return;
        var state = bridge.GetViewState();
        var same = bridge.IsConnected && state.RoleId == request.RoleId && state.ActiveLetterId == request.LetterId;
        if (same && request.Expires > DateTimeOffset.UtcNow) return;
        if (approval is not null && same) return;
        pending = null;
        approval?.Close();
        if (same && request.Approval is not null) Decide(state, request, "cancel");
        Host(DeskPropKind.Letter)?.PostEvent(new { type = "interaction.expired" });
    }

    private sealed record StagePendingInteraction(string RoleId, string LetterId, string RunId, string RequestId,
        long Revision, DateTimeOffset Expires, string? Title, ChatWebApproval? Approval, JsonElement? Questions);
}
