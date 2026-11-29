using FgoPet.Core.Dialogue;
using FgoPet.Dialogue.Contracts;
using Microsoft.Extensions.Logging;

namespace FgoPet.App.Dialogue;

/// <summary>UI-thread owner for one transient file selection.</summary>
internal sealed class ChatFileSelection(ConversationViewModel conversation, ILogger<ChatFileSelection>? logger = null)
    : IChatFileSelection, IDisposable
{
    private SelectedFileContent? current;
    private string? selectedScope;
    private long epoch;
    private bool choosing;
    private bool disposed;

    public bool CanChoose => !disposed && !choosing && conversation.CanChooseWindowContext;
    public string? Label => Current?.Name;
    internal event Action? Changed;

    internal SelectedFileContent? Current
    {
        get
        {
            if (selectedScope is not null && selectedScope != conversation.WindowContextScopeKey()) Clear();
            return current;
        }
    }

    public async Task<ChatFileSelectionResult> AttachAsync(string trustedLocalPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanChoose) return new(false, "FILE_SELECTION_UNAVAILABLE");
        var correlation = Guid.NewGuid().ToString("N");
        Record("requested");
        choosing = true;
        var scope = conversation.WindowContextScopeKey();
        var expectedEpoch = epoch + 1;
        Clear();
        try
        {
            if (!StillCurrent()) return Finish("FILE_SELECTION_STALE");
            var result = await Task.Run(() =>
            {
                Record("read-started");
                return SelectedFileReader.Read(trustedLocalPath, cancellationToken);
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!StillCurrent()) return Finish("FILE_SELECTION_STALE");
            if (result.Content is null) return Finish(result.ErrorCode ?? "FILE_READ_FAILED");
            current = result.Content;
            selectedScope = scope;
            Changed?.Invoke();
            if (StillCurrent()) return Finish(null);
            if (ReferenceEquals(current, result.Content)) Clear();
            return Finish("FILE_SELECTION_STALE");
        }
        catch (OperationCanceledException) { Record("cancelled", "FILE_SELECTION_CANCELLED"); throw; }
        finally { choosing = false; }

        bool StillCurrent() => !disposed && !cancellationToken.IsCancellationRequested && expectedEpoch == epoch && conversation.CanChooseWindowContext
            && scope == conversation.WindowContextScopeKey();
        ChatFileSelectionResult Finish(string? error)
        {
            Record("completed", error ?? "OK");
            return new(error is null, error);
        }
        void Record(string stage, string? result = null) => logger?.LogInformation(
            "Selected file {TimestampUtc} {CorrelationId} {Stage} {Result}", DateTimeOffset.UtcNow, correlation, stage, result);
    }

    public void Clear()
    {
        epoch++;
        var hadFile = current is not null;
        selectedScope = null;
        current = null;
        if (hadFile) Changed?.Invoke();
    }

    public void Dispose()
    {
        disposed = true;
        Clear();
    }
}
