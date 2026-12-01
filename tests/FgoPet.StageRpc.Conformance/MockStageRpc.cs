using System.Text.Json;
using FgoPet.StageRpc;

namespace FgoPet.StageRpc.Conformance;

internal sealed class MockStageRpc : IStageRpcApplication
{
    internal const string Role = "official.mash";
    internal const string Channel = "main:official.mash";
    internal const string InitialLetter = "letter_fixture";
    private readonly object gate = new();
    private string? run;
    private bool receivedText;

    internal TaskCompletionSource<IStageRpcAdapterChannel> Connected { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Performed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public StageActiveSnapshot GetSnapshot() => new(
        new
        {
            roleId = Role, roleName = "Synthetic role", appearanceId = "fixture", userNickname = "Fixture",
            personaPrompt = "Synthetic Stage RPC fixture.", knowledgeBlocks = Array.Empty<object>(),
            actions = new[] { new { id = "nod", description = "Acknowledge." } },
            emotions = new[] { "neutral" }, stickers = Array.Empty<object>(),
        },
        new
        {
            schemaVersion = "1.0", roleId = Role, revision = 1, updatedAtUtc = DateTimeOffset.UtcNow,
            identityOverlay = new { userNickname = "Fixture" },
            relationshipState = new { companionDays = 1, sharedFocusMinutes = 25, milestones = Array.Empty<string>() },
            confirmedPreferences = Array.Empty<object>(), memoryCorrections = Array.Empty<object>(),
            proactivePreferences = new { mode = "gentle", quietHoursLocal = Array.Empty<string>() },
        },
        Channel, InitialLetter, "envelope");

    public Task OnConnectedAsync(IStageRpcAdapterChannel channel, CancellationToken cancellationToken)
    {
        var snapshot = GetSnapshot();
        if (channel.Adapter.Tier == StageAdapterTier.L3)
        {
            channel.TryPublish("persona.sync", snapshot.Persona);
            channel.TryPublish("profile.sync", snapshot.RelationshipProfile!);
        }
        Connected.TrySetResult(channel);
        return Task.CompletedTask;
    }

    public ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (request.Action == "stage.perform" && Field(request.Payload, "roleId") == Role &&
                Field(request.Payload, "actionId") == "nod")
            {
                Performed.TrySetResult();
                return ValueTask.FromResult(StageRpcResult.Success());
            }
            if (request.Action == "journal.sync-snapshot" || request.Action == "journal.upsert")
                return ValueTask.FromResult(StageRpcResult.Success());
            if (request.Action.StartsWith("turn.", StringComparison.Ordinal) &&
                Field(request.Payload, "roleId") == Role && Field(request.Payload, "letterId") == InitialLetter)
            {
                if (request.Action == "turn.started") run = Field(request.Payload, "runId");
                if (run is not null && Field(request.Payload, "runId") == run)
                {
                    if (request.Action == "turn.delta" && Field(request.Payload, "channel") == "text" &&
                        !string.IsNullOrWhiteSpace(Field(request.Payload, "delta"))) receivedText = true;
                    if (request.Action == "turn.completed" && receivedText &&
                        !string.IsNullOrWhiteSpace(Field(request.Payload, "finalText"))) Completed.TrySetResult();
                    if (request.Action == "turn.tool" &&
                        (Field(request.Payload, "visibility") is not ("companion_receipt" or "collapsed_summary") ||
                         request.Payload.TryGetProperty("stdout", out _)))
                        return ValueTask.FromResult(StageRpcResult.Failure(400, "INVALID_TOOL_RECEIPT", "Expected a concise receipt."));
                    return ValueTask.FromResult(StageRpcResult.Success());
                }
            }
            return ValueTask.FromResult(StageRpcResult.Failure(400, "INVALID_FIXTURE_COMMAND", "Command did not match the fixture."));
        }
    }

    private static string? Field(JsonElement payload, string key) =>
        payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
