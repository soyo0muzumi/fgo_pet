namespace FgoPet.Platform.WindowText;

public static class WindowTextLimits
{
    public const int MaxTextChars = 6000;
    public const int MaxNodes = 400;
    public const int MaxDepth = 32;
    public const int MaxCandidates = 128;
    public static readonly TimeSpan ReadDeadline = TimeSpan.FromSeconds(3);
}

/// <summary>The token is native-owned, ephemeral, and never a window handle or a Web input.</summary>
public sealed record WindowTextCandidate(string Token, string Title, string Application)
{
    public bool Matches(string title, string application) => string.Equals(Title.Trim(), title, StringComparison.Ordinal)
        && string.Equals(Application, application, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Application} — {Title}";
}

public enum WindowTextReadStatus
{
    Complete, Partial, Unavailable, TimedOut, Busy, PermissionDenied, CaptureFailed, Visual, NoReadableText, VisualUnavailable,
}

public enum WindowTextReadStage { Requested, WorkerStarted, Completed, Cancelled, Deadline, WorkerReleased }

/// <summary>Safe boundary metadata only: never add source title, token, handle, application, or content.</summary>
public sealed record WindowTextReadDiagnostic(DateTimeOffset TimestampUtc, string RequestHash,
    WindowTextReadStage Stage, WindowTextReadStatus? Status, int CharacterCount);

public interface IWindowTextDiagnostics { void Record(WindowTextReadDiagnostic diagnostic); }

/// <summary>Local, in-memory snapshot. Never log or persist its text.</summary>
public sealed record WindowTextSnapshot(string SourceTitle, string Application, string Text,
    DateTimeOffset ReadAtUtc, WindowTextReadStatus Status)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? VisualPng { get; init; }
    public bool CanAttach => Status == WindowTextReadStatus.Visual
        ? VisualPng is { Length: > 0 }
        : Status is WindowTextReadStatus.Complete or WindowTextReadStatus.Partial && !string.IsNullOrWhiteSpace(Text);
    public override string ToString() => $"WindowTextSnapshot({Status}, {Text.Length} characters)";
}

public interface IWindowTextReader
{
    IReadOnlyList<WindowTextCandidate> ListCandidates();
    /// <summary>Native host only. Validates the exact target and issues an opaque token without reading content.</summary>
    WindowTextCandidate? IdentifyWindow(nint trustedHandle) => null;
    /// <summary>Conservative compatibility path for native observers without a handle.</summary>
    WindowTextCandidate? FindUniqueWindow(string title, string application)
    {
        var matches = ListCandidates().Where(candidate => candidate.Matches(title, application)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    Task<WindowTextSnapshot> ReadAsync(string candidateToken, CancellationToken cancellationToken);
    /// <summary>Native host only. Call after obtaining explicit permission to capture this one window.</summary>
    Task<WindowTextSnapshot> CaptureAsync(string candidateToken, CancellationToken cancellationToken) =>
        Task.FromResult(new WindowTextSnapshot("Unavailable window", "Unknown", "", DateTimeOffset.UtcNow,
            WindowTextReadStatus.CaptureFailed));
}
