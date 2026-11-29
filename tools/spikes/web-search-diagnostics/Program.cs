using System.Diagnostics;
using System.IO;
using System.Text.Json;
using FgoPet.Extensibility;
using FgoPet.Platform.Windows.Processes;
using FgoPet.Plugin.WebSearch;

if (args.Length != 1 || !Path.IsPathFullyQualified(args[0])) throw new ArgumentException("Supply an absolute helper path.");
var scope = new ToolScope("synthetic-search-diagnostic", "synthetic-role", null);
var grant = new WebSearchSettings(true, Guid.NewGuid().ToString("N"), 1);
await using var plugin = new WebSearchPlugin(() => grant, s => s == scope,
    new WindowsBoundedProcessRunner(), args[0], diagnostic =>
        Console.WriteLine(JsonSerializer.Serialize(new { diagnostic.Timestamp, diagnostic.Correlation, diagnostic.Stage, diagnostic.ErrorCode })));
await plugin.StartAsync(default);
var timer = Stopwatch.StartNew();
var result = await plugin.Contributions.Tools.Single().InvokeAsync(
    new ToolInvocation(scope, JsonSerializer.SerializeToElement(new { query = "DuckDuckGo", maxResults = 1 })), default);
Console.WriteLine(JsonSerializer.Serialize(new {
    stage = "diagnostic_result", result.Success, result.ErrorCode, elapsedMs = timer.ElapsedMilliseconds,
    resultCount = result.Success && result.Payload.TryGetProperty("returnedResults", out var count) ? count.GetInt32() : 0
}));
return result.Success ? 0 : 1;
