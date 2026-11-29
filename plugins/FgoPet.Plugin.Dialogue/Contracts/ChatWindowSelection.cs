using FgoPet.Core.Dialogue;
using FgoPet.Platform.WindowText;

namespace FgoPet.Dialogue.Contracts;

/// <summary>Native local preview and explicit one-message attachment. Web sees metadata only.</summary>
public interface IChatWindowSelection
{
    bool CanChoose { get; }
    bool IsReading { get; }
    WindowTextSnapshot? Current { get; }
    WindowTextSnapshot? Preview { get; }
    SelectedWindowContent? CurrentContent { get; }
    event EventHandler? Changed;
    IReadOnlyList<WindowTextCandidate> ListCandidates();
    WindowTextCandidate? IdentifyWindow(nint trustedHandle) => null;
    WindowTextCandidate? FindUniqueWindow(string title, string application)
    {
        var matches = ListCandidates().Where(candidate => candidate.Matches(title, application)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    Task<WindowTextSnapshot?> PreviewAsync(string candidateToken, CancellationToken cancellationToken);
    /// <summary>Native-only. The callback must obtain explicit permission from the user for this window.</summary>
    Task<WindowTextSnapshot?> PreviewWithVisualFallbackAsync(string candidateToken,
        Func<WindowTextSnapshot, string, bool> confirmCapture, CancellationToken cancellationToken) =>
        PreviewAsync(candidateToken, cancellationToken);
    Task<WindowTextSnapshot?> RereadAsync(CancellationToken cancellationToken);
    bool AttachPreview();
    Task<bool> AttachPreviewAsync(CancellationToken cancellationToken) => Task.FromResult(AttachPreview());
    void CancelPreview();
    void Clear();
}
