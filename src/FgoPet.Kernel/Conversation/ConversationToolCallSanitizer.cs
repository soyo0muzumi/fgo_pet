using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using FgoPet.Core.Dialogue;
using FgoPet.Kernel.Agent;

namespace FgoPet.App.Dialogue;

/// <summary>
/// Projects native and ordinary tool calls into bounded, sanitized UI summaries
/// without leaking host paths, secrets, typed user form values, or raw exceptions.
/// </summary>
internal static class ConversationToolCallSanitizer
{
    private const int MaxTargetLength = 80;
    private const int MaxCommandLength = 48;

    internal static IEnumerable<AgentCallCheckpoint> OrderedCalls(AgentRunCheckpoint checkpoint)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var steps = checkpoint.CompletedSteps.Add(new(checkpoint.Snapshot.StepNumber, checkpoint.Calls));
        foreach (var step in steps.OrderBy(step => step.StepNumber))
        {
            foreach (var call in step.Calls)
            {
                if (seen.Add(call.Call.CallId))
                {
                    yield return call;
                }
            }
        }
    }

    internal static bool ShouldDisplay(ModelToolCall call) =>
        !(call.IsResolved && string.Equals(call.Name, NativeFinalization.Name, StringComparison.Ordinal));

    internal static IReadOnlyList<ConversationToolCallSummary> ProjectCheckpoint(
        AgentRunCheckpoint checkpoint,
        Func<string, string?>? formatDuration = null)
    {
        var list = new List<ConversationToolCallSummary>();
        foreach (var call in OrderedCalls(checkpoint))
        {
            if (!ShouldDisplay(call.Call))
            {
                continue;
            }

            list.Add(FromCheckpoint(call, formatDuration?.Invoke(call.Call.CallId)));
        }
        return list;
    }

    internal static ConversationToolCallSummary FromCheckpoint(AgentCallCheckpoint checkpoint, string? durationText = null)
    {
        var call = checkpoint.Call;
        var status = MapStatus(checkpoint.Status);
        JsonElement? args = call.TryGetArguments(out var parsed) ? parsed : null;
        var target = ExtractTarget(call.Name, args);
        var errorMessage = status == ConversationToolCallStatus.Error
            ? SafeErrorMessage(checkpoint.Status, checkpoint.Result?.ErrorCode)
            : null;
        return new ConversationToolCallSummary(
            SafeText(call.CallId, 128),
            SafeText(call.Name, 96),
            status,
            target,
            status == ConversationToolCallStatus.Completed ? durationText : null,
            errorMessage);
    }

    internal static ConversationToolCallSummary FromOrdinaryCall(
        string callId,
        string name,
        JsonElement? arguments,
        ConversationToolCallStatus status,
        string? durationText = null,
        string? errorCode = null) =>
        new(
            SafeText(callId, 128),
            SafeText(name, 96),
            status,
            ExtractTarget(name, arguments),
            status == ConversationToolCallStatus.Completed ? durationText : null,
            status == ConversationToolCallStatus.Error ? SafeErrorMessage(AgentCallStatus.Failed, errorCode) : null);

    internal static string FormatDuration(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        if (elapsed.TotalSeconds < 1.0)
        {
            var ms = Math.Max(1, (int)Math.Round(elapsed.TotalMilliseconds));
            return $"{ms}ms";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{elapsed.TotalSeconds:0.0}s");
    }

    internal static ConversationToolCallStatus MapStatus(AgentCallStatus status) => status switch
    {
        AgentCallStatus.Requested => ConversationToolCallStatus.Pending,
        AgentCallStatus.Started => ConversationToolCallStatus.Running,
        AgentCallStatus.Completed => ConversationToolCallStatus.Completed,
        _ => ConversationToolCallStatus.Error,
    };

    internal static string? ExtractTarget(string toolName, JsonElement? arguments)
    {
        if (arguments is not { ValueKind: JsonValueKind.Object } obj)
        {
            return null;
        }

        return toolName switch
        {
            "web.search" or "memory.search" or "understanding.query" or "history.search" =>
                TryString(obj, "query", MaxTargetLength) ?? TryString(obj, "topic", MaxTargetLength),

            "workspace.read" or "workspace.list" or "workspace.edit" or "workspace.write" or "document.read" or "image.read" =>
                SanitizePathTarget(TryRawString(obj, "path") ?? TryRawString(obj, "filePath")),

            "workspace.glob" or "workspace.grep" =>
                TryString(obj, "pattern", MaxTargetLength) ?? SanitizePathTarget(TryRawString(obj, "path")),

            "shell.exec" => SanitizeCommandTarget(TryRawString(obj, "command")),

            "skill.load" => TryString(obj, "name", MaxTargetLength),

            "user.ask" => ExtractQuestionTarget(obj),

            "todo.create" or "todo.update" or "reminder.create" =>
                TryString(obj, "title", MaxTargetLength) ?? TryString(obj, "id", 48),

            "todo.get" or "todo.complete" or "reminder.cancel" =>
                TryString(obj, "id", 48) ?? TryString(obj, "title", MaxTargetLength),

            "todo.list" or "reminder.list" =>
                TryString(obj, "filter", 48) ?? TryString(obj, "status", 48),

            // Never echo browser.fill `value` in case the model typed credentials or personal text.
            "browser.fill" or "browser.click" =>
                TryString(obj, "label", 48) ?? TryString(obj, "uid", 48) ?? PageTarget(obj),

            "browser.read" or "browser.tabs" or "browser.inspect_image" =>
                SanitizeUrlTarget(TryRawString(obj, "url")) ?? PageTarget(obj),

            _ => SanitizeUrlTarget(TryRawString(obj, "url"))
                ?? TryString(obj, "query", MaxTargetLength)
                ?? TryString(obj, "title", MaxTargetLength)
                ?? TryString(obj, "name", MaxTargetLength)
                ?? SanitizePathTarget(TryRawString(obj, "path"))
                ?? TryString(obj, "id", 48),
        };
    }

    private static string? PageTarget(JsonElement obj)
    {
        if (obj.TryGetProperty("pageId", out var pageId) && pageId.ValueKind == JsonValueKind.Number && pageId.TryGetInt32(out var id))
        {
            return $"page #{id}";
        }
        return null;
    }

    private static string? ExtractQuestionTarget(JsonElement obj)
    {
        if (!obj.TryGetProperty("questions", out var questions) || questions.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var count = questions.GetArrayLength();
        if (count <= 0) return null;
        if (count == 1 && questions[0].ValueKind == JsonValueKind.Object)
        {
            return TryString(questions[0], "question", MaxTargetLength);
        }

        return $"{count} 个问题";
    }

    internal static string? SanitizePathTarget(string? raw)
    {
        var cleaned = SafeRaw(raw);
        if (string.IsNullOrEmpty(cleaned)) return null;

        // Reduce rooted host paths to basename so local usernames and directory trees never reach WebView state.
        var isRooted = Path.IsPathRooted(cleaned)
            || cleaned.StartsWith('/')
            || cleaned.StartsWith('\\')
            || (cleaned.Length >= 2 && cleaned[1] == ':');
        if (isRooted)
        {
            var trimmed = cleaned.TrimEnd('/', '\\');
            var name = Path.GetFileName(trimmed);
            return Truncate(string.IsNullOrEmpty(name) ? "本地路径" : name, MaxTargetLength);
        }

        return Truncate(cleaned.Replace('\\', '/'), MaxTargetLength);
    }

    internal static string? SanitizeUrlTarget(string? raw)
    {
        var cleaned = SafeRaw(raw);
        if (string.IsNullOrEmpty(cleaned)) return null;
        if (!Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        var path = uri.AbsolutePath is "/" or "" ? string.Empty : uri.AbsolutePath;
        return Truncate(uri.Host + path, MaxTargetLength);
    }

    internal static string? SanitizeCommandTarget(string? raw)
    {
        var cleaned = SafeRaw(raw);
        if (string.IsNullOrEmpty(cleaned)) return null;

        // Extract only leading command tokens before flags/assignments/pipes to avoid displaying inline tokens or args.
        var parts = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = new List<string>(2);
        foreach (var part in parts)
        {
            if (part.Contains('=') || part.Contains(';') || part.Contains('|') || part.Contains('&')
                || part.Contains('$') || part.Contains('`') || part.StartsWith('"') || part.StartsWith('\''))
            {
                break;
            }
            if (selected.Count > 0 && part.StartsWith('-'))
            {
                break;
            }
            selected.Add(part);
            if (selected.Count >= 2)
            {
                break;
            }
        }

        if (selected.Count == 0)
        {
            return "PowerShell";
        }

        return Truncate(string.Join(' ', selected), MaxCommandLength);
    }

    internal static string SafeErrorMessage(AgentCallStatus status, string? errorCode)
    {
        if (status == AgentCallStatus.ExecutionUnknown || errorCode == "TOOL_EXECUTION_UNKNOWN")
        {
            return "执行结果待确认";
        }
        if (status == AgentCallStatus.Denied || errorCode == "TOOL_AUTHORIZATION_DENIED")
        {
            return "未获得操作授权";
        }
        return errorCode switch
        {
            "TOOL_APPROVAL_EXPIRED" => "确认已超时",
            "TOOL_USER_INPUT_EXPIRED" => "提问已超时",
            "TOOL_DEFERRED_FOR_SKILL_LOAD" => "等待加载技能后重试",
            "TOOL_UNAVAILABLE" or "TOOL_NOT_READY" => "能力暂不可用",
            "TOOL_INVALID_ARGUMENTS" => "参数无效",
            not null when errorCode.Length is > 0 and <= 48
                && errorCode.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_') => errorCode,
            _ => status == AgentCallStatus.NotExecuted ? "未执行" : "执行失败",
        };
    }

    private static string? TryRawString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string? TryString(JsonElement obj, string propertyName, int maxLength)
    {
        var raw = SafeRaw(TryRawString(obj, propertyName));
        return string.IsNullOrEmpty(raw) ? null : Truncate(raw, maxLength);
    }

    private static string SafeText(string? value, int maxLength)
    {
        var raw = SafeRaw(value);
        return string.IsNullOrEmpty(raw) ? string.Empty : Truncate(raw, maxLength);
    }

    private static string SafeRaw(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(Math.Min(value.Length, 256));
        var lastWasSpace = true;
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
                continue;
            }
            if (char.IsSurrogate(ch)) continue;
            builder.Append(ch);
            lastWasSpace = false;
            if (builder.Length >= 256) break;
        }
        return builder.ToString().Trim();
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength) return value;
        return maxLength <= 1 ? value[..maxLength] : string.Concat(value.AsSpan(0, maxLength - 1), "…");
    }
}
