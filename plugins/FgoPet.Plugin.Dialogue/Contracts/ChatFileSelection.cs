namespace FgoPet.Dialogue.Contracts;

/// <summary>One locally selected file. Only native host code may supply the path.</summary>
public interface IChatFileSelection
{
    bool CanChoose { get; }
    string? Label { get; }
    Task<ChatFileSelectionResult> AttachAsync(string trustedLocalPath, CancellationToken cancellationToken);
    void Clear();
}

public sealed record ChatFileSelectionResult(bool Success, string? ErrorCode = null);
