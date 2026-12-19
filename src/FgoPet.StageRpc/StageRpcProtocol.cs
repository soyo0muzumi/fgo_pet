using System.Text.Json;
using System.Text.Json.Serialization;

namespace FgoPet.StageRpc;

public enum StageAdapterTier { L1 = 1, L2 = 2, L3 = 3 }

public sealed record StageLetterHistoryCapabilities(bool Search, bool Continue);
public sealed record StageVoiceCapabilities(bool Tts, bool Stt, bool RealtimeDuplex, bool BargeIn);

public sealed record StageAdapterCapabilities(
    bool StageControl,
    bool StreamingChat,
    bool Attachments,
    bool TearCompaction,
    StageLetterHistoryCapabilities? LetterHistory,
    bool RelationshipProfileSync,
    bool MemoCorrection,
    bool ProactiveSchedule,
    bool ApprovalBridge,
    StageVoiceCapabilities? Voice,
    bool OrderedAttachments = false,
    bool ManagedAttachments = false);

public sealed record StageAdapterConnection(
    string AdapterId,
    string AdapterName,
    string AdapterVersion,
    string HarnessKind,
    StageAdapterTier Tier,
    StageAdapterCapabilities Capabilities,
    Uri? SettingsUrl,
    Uri? WorkbenchUrl);

public sealed record StageActiveSnapshot(object Persona, object? RelationshipProfile,
    string MainChannelId, string ActiveLetterId, string PresentationMode, string ProactiveRemind = "bubble");

public sealed record StageRpcRequest(string Action, JsonElement Payload,
    StageAdapterConnection Adapter, string? ResourceId = null,
    IReadOnlyDictionary<string, string>? Query = null,
    IStageRpcAdapterChannel? Channel = null);

public sealed record StageRpcError(string Code, string Message, bool Retryable);

public sealed record StageRpcResult(bool Ok, object? Data, StageRpcError? Error,
    [property: JsonIgnore] int StatusCode)
{
    public static StageRpcResult Success(object? data = null) => new(true, data, null, 200);

    public static StageRpcResult Failure(int statusCode, string code, string message, bool retryable = false,
        object? data = null) => new(false, data, new(code, message, retryable), statusCode);

    internal static StageRpcResult Offline() =>
        Failure(503, "STAGE_OFFLINE", "The adapter event stream is disconnected.", retryable: true);

    internal static StageRpcResult Unsupported() =>
        Failure(403, "CAPABILITY_NOT_SUPPORTED", "The negotiated adapter does not support this operation.");

    internal static StageRpcResult Invalid() =>
        Failure(400, "INVALID_REQUEST", "The request does not match the protocol.");

    internal static StageRpcResult Oversized() =>
        Failure(413, "PAYLOAD_TOO_LARGE", "A message can contain at most 1 MiB.");
}

public interface IStageRpcApplication
{
    StageActiveSnapshot GetSnapshot();
    StageActiveSnapshot GetSnapshot(StageAdapterConnection adapter) => GetSnapshot();
    ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken cancellationToken);
    Task OnConnectedAsync(IStageRpcAdapterChannel channel, CancellationToken cancellationToken) => Task.CompletedTask;
}

public interface IStageRpcAdapterChannel
{
    StageAdapterConnection Adapter { get; }
    bool IsConnected { get; }
    bool TryPublish(string action, object payload);
    Task<StageRpcResult> RequestAsync(string action, object payload, CancellationToken cancellationToken = default);
}

internal sealed record StageHello(string AdapterId, string AdapterName, string AdapterVersion,
    string HarnessKind, string[] SupportedProtocolVersions, string AdapterTier,
    string? SettingsUrl, string? WorkbenchUrl, StageAdapterCapabilities Capabilities)
{
    internal StageAdapterConnection? Negotiate()
    {
        int requested = AdapterTier switch { "L1" => 1, "L2" => 2, "L3" => 3, _ => 0 };
        if (requested == 0 || Capabilities?.StageControl != true ||
            !StageProtocol.ValidId(AdapterId) || !StageProtocol.ValidId(HarnessKind) ||
            !ValidLabel(AdapterName) || !ValidLabel(AdapterVersion) ||
            !TryReadUrl(SettingsUrl, out var settings) || !TryReadUrl(WorkbenchUrl, out var workbench))
            return null;
        var tier = StageAdapterTier.L1;
        if (requested >= 2 && Capabilities.StreamingChat && Capabilities.Attachments && Capabilities.ApprovalBridge)
            tier = StageAdapterTier.L2;
        if (tier == StageAdapterTier.L2 && requested == 3 && Capabilities.TearCompaction &&
            Capabilities.LetterHistory is { Search: true, Continue: true } &&
            Capabilities.RelationshipProfileSync && Capabilities.MemoCorrection && Capabilities.ProactiveSchedule)
            tier = StageAdapterTier.L3;
        bool chat = tier >= StageAdapterTier.L2;
        bool companion = tier == StageAdapterTier.L3;
        var effective = new StageAdapterCapabilities(true, chat, chat, companion,
            new(companion, companion), companion, companion, companion, chat,
            new(chat && Capabilities.Voice?.Tts == true, false, false, false),
            companion && HarnessKind == "hermes" && Capabilities.OrderedAttachments,
            companion && HarnessKind == "hermes" && Capabilities.OrderedAttachments && Capabilities.ManagedAttachments);
        return new(AdapterId, AdapterName, AdapterVersion, HarnessKind, tier, effective, settings, workbench);
    }

    private static bool ValidLabel(string? value) =>
        value is { Length: > 0 and <= 128 } && !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    private static bool TryReadUrl(string? raw, out Uri? url)
    {
        url = null;
        if (raw is null) return true;
        if (raw.Length > 2048 || !Uri.TryCreate(raw, UriKind.Absolute, out var parsed) ||
            parsed.Scheme is not ("http" or "https") || !parsed.IsLoopback || parsed.UserInfo.Length != 0)
            return false;
        url = parsed;
        return true;
    }
}

internal sealed record StageEnvelope(string Id, string ProtocolVersion, string Type,
    DateTimeOffset TimestampUtc, long Seq, JsonElement Payload);

internal static class StageProtocol
{
    internal const string Version = "1.0";
    internal const int MaxMessageBytes = 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 32,
    };

    internal static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':');

    internal static StageAdapterTier? RequiredTier(string action) => action switch
    {
        "stage.perform" or "stage.propose_proactive" or "ambient.pulse" or "ambient.proactive_ack"
            or "focus.state" or "focus.command" or "todo.list" or "todo.create" or "todo.update" or "todo.completion"
            => StageAdapterTier.L1,
        "letter.send" or "letter.stop" or "turn.started" or "turn.delta" or "turn.tool"
            or "turn.ask" or "turn.approval" or "turn.completed" or "turn.failed"
            or "interaction.answer_ask" or "interaction.decide_approval" or "speech.interrupted"
            => StageAdapterTier.L2,
        "letter.attachment.resolve" or "persona.sync" or "profile.sync" or "letter.tear" or "letter.history.list" or "letter.history.get"
            or "letter.history.continue" or "letter.history.delete" or "journal.list" or "journal.upsert"
            or "journal.remove" or "journal.sync-snapshot" or "journal.memo.corrected" or "journal.memo.deleted" or "journal.topic.feedback"
            => StageAdapterTier.L3,
        _ => null,
    };

    internal static bool IsInboundEvent(string action) => action is "turn.started" or "turn.delta" or "turn.tool"
        or "turn.ask" or "turn.approval" or "turn.completed" or "turn.failed";

    internal static bool IsOutboundEvent(string action) => action is "letter.attachment.resolve" or "letter.send" or "letter.stop" or "letter.tear"
        or "letter.history.list" or "letter.history.get" or "letter.history.continue" or "letter.history.delete"
        or "persona.sync" or "profile.sync" or "ambient.pulse" or "ambient.proactive_ack"
        or "interaction.answer_ask" or "interaction.decide_approval" or "speech.interrupted"
        or "journal.memo.corrected" or "journal.memo.deleted" or "journal.topic.feedback";
}
