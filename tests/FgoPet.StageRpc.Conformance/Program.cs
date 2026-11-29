using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FgoPet.StageRpc;

namespace FgoPet.StageRpc.Conformance;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["serve", "--stage-root", var root] && Path.IsPathFullyQualified(root))
            return await ServeAsync(root);
        if (args.Length >= 5 && args[0] == "check" && args[1] == "--tier" && args[3] == "--" &&
            args[2] is "L1" or "L2" or "L3")
            return await CheckAsync(Enum.Parse<StageAdapterTier>(args[2]), args[4], args[5..]);
        Console.Error.WriteLine("Usage: serve --stage-root <absolute sandbox>; check --tier L1|L2|L3 -- <executable> [args...]");
        return 2;
    }

    private static async Task<int> ServeAsync(string root)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            Print("failed", new { code = "SANDBOX_NOT_EMPTY" });
            return 2;
        }
        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; stopping.Cancel(); };
        await using var host = await StageRpcHost.StartAsync(root, new MockStageRpc(), stopping.Token);
        Print("listening", new { host.BaseUri, host.EventsUri });
        try { await Task.Delay(Timeout.InfiniteTimeSpan, stopping.Token); }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        return 0;
    }

    private static async Task<int> CheckAsync(StageAdapterTier tier, string executable, string[] arguments)
    {
        var sandbox = Directory.CreateTempSubdirectory("mash-stage-conformance-");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = deadline.Token;
        Process? adapter = null;
        var readers = Array.Empty<Task>();
        try
        {
            var mock = new MockStageRpc();
            await using var host = await StageRpcHost.StartAsync(sandbox.FullName, mock, token);
            await CheckAuthAsync(host, token);
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            start.Environment["FGO_PET_STAGE_ROOT"] = sandbox.FullName;
            adapter = Process.Start(start) ?? throw new CheckFailure("ADAPTER_START_FAILED");
            readers = [adapter.StandardOutput.BaseStream.CopyToAsync(Stream.Null, token),
                adapter.StandardError.BaseStream.CopyToAsync(Stream.Null, token)];
            var connected = await mock.Connected.Task.WaitAsync(token);
            Require(connected.Adapter.Tier == tier, "UNEXPECTED_TIER");
            Require(host.TryPublish("ambient.pulse", new
            {
                pulseId = "pulse_fixture", roleId = MockStageRpc.Role, trigger = "focus_done",
                dnd = new { active = false, reason = (string?)null }, context = new { focusMinutesCompleted = 25 },
            }), "PULSE_NOT_DELIVERED");
            await mock.Performed.Task.WaitAsync(token);
            Print("L1", new { ok = true });
            if (tier >= StageAdapterTier.L2)
            {
                Require(host.TryPublish("letter.send", new
                {
                    roleId = MockStageRpc.Role, mainChannelId = MockStageRpc.Channel, letterId = MockStageRpc.InitialLetter,
                    clientMessageId = "message_fixture", modality = "text", text = "Synthetic conformance message.",
                    attachments = Array.Empty<object>(),
                }), "LETTER_NOT_DELIVERED");
                await mock.Completed.Task.WaitAsync(token);
                Print("L2", new { ok = true });
            }
            else Require(!host.TryPublish("letter.send", new { }), "L1_CHAT_ENABLED");
            if (tier == StageAdapterTier.L3)
            {
                var torn = await connected.RequestAsync("letter.tear", new
                {
                    roleId = MockStageRpc.Role, mainChannelId = MockStageRpc.Channel, letterId = MockStageRpc.InitialLetter,
                    reason = "user_tear",
                }, token);
                var tear = RequireObject(torn);
                Require(tear.GetProperty("mainChannelId").GetString() == MockStageRpc.Channel &&
                    tear.GetProperty("sealedLetter").GetProperty("letterId").GetString() == MockStageRpc.InitialLetter &&
                    tear.GetProperty("activeLetter").GetProperty("letterId").GetString() != MockStageRpc.InitialLetter,
                    "TEAR_BROKE_CHANNEL");
                long revision = tear.GetProperty("indexRevision").GetInt64();
                var continued = RequireObject(await connected.RequestAsync("letter.history.continue", new
                {
                    roleId = MockStageRpc.Role, mainChannelId = MockStageRpc.Channel, letterId = MockStageRpc.InitialLetter,
                    expectedRevision = revision,
                }, token));
                Require(continued.GetProperty("mainChannelId").GetString() == MockStageRpc.Channel &&
                    continued.GetProperty("indexRevision").GetInt64() > revision &&
                    continued.GetProperty("activeLetter").GetProperty("resumedFromLetterId").GetString() == MockStageRpc.InitialLetter,
                    "CONTINUE_BROKE_LINEAGE");
                var corrected = await connected.RequestAsync("journal.memo.corrected", new
                {
                    roleId = MockStageRpc.Role, entryId = "memo_fixture", correctionId = "correction_fixture",
                    wrongClaim = "Synthetic old claim.", correctedFact = "Synthetic new fact.", updatedAtUtc = DateTimeOffset.UtcNow,
                }, token);
                Require(corrected.Ok, "CORRECTION_UNACKNOWLEDGED");
                Print("L3", new { ok = true });
            }
            return 0;
        }
        catch (Exception error)
        {
            Print("failed", new { code = error is CheckFailure ? error.Message :
                error is OperationCanceledException ? "CONFORMANCE_TIMEOUT" : "CONFORMANCE_FAILED" });
            return 1;
        }
        finally
        {
            if (adapter is not null)
            {
                if (!adapter.HasExited) adapter.Kill(entireProcessTree: true);
                await adapter.WaitForExitAsync();
                try { await Task.WhenAll(readers); }
                catch (OperationCanceledException) { }
                adapter.Dispose();
            }
            sandbox.Delete(recursive: true);
        }
    }

    private static async Task CheckAuthAsync(StageRpcHost host, CancellationToken token)
    {
        using var http = new HttpClient { BaseAddress = host.BaseUri };
        using var unauthorized = await http.PostAsJsonAsync("v1/adapter/hello", new { }, token);
        Require(unauthorized.StatusCode == HttpStatusCode.Unauthorized, "MISSING_AUTH_ACCEPTED");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "null");
        using var origin = await http.GetAsync("v1/events", token);
        Require(origin.StatusCode == HttpStatusCode.Forbidden, "ORIGIN_ACCEPTED");
        Print("transport", new { ok = true });
    }

    private static JsonElement RequireObject(StageRpcResult result) =>
        result is { Ok: true, Data: JsonElement { ValueKind: JsonValueKind.Object } element }
            ? element : throw new CheckFailure("RECEIPT_MISSING");

    private static void Require(bool condition, string code)
    {
        if (!condition) throw new CheckFailure(code);
    }

    private static void Print(string stage, object data) =>
        Console.WriteLine(JsonSerializer.Serialize(new { timestampUtc = DateTimeOffset.UtcNow, stage, data }));

    private sealed class CheckFailure(string code) : Exception(code);
}
