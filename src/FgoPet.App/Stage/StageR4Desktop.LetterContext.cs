using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FgoPet.App.Windowing;
using FgoPet.Core.Dialogue;
using FgoPet.Kernel.Companion;
using FgoPet.Platform.WindowText;
using FgoPet.StageRpc;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private const int LetterExcerptLimit = 12_000;
    private TimeSpan attachmentCatchUntil;
    private Rect[] petAttachmentRegions = [];
    private readonly Dictionary<string, LetterContext> letterContexts = new(StringComparer.Ordinal);

    private bool AddLetterContext(LetterContext context)
    {
        if (context.Kind == "window")
        {
            if (letterContexts.Count >= 8 && !letterContexts.ContainsKey("window")) return false;
            letterContexts["window"] = context;
            return true;
        }
        if (letterContexts.Count >= 8 || (!context.Adapter.Capabilities.OrderedAttachments &&
            letterContexts.Values.Any(item => item.Kind == "file"))) return false;
        letterContexts.Add(context.Id, context);
        return true;
    }

    internal Func<Window, IReadOnlyList<WindowTextCandidate>, WindowTextCandidate?> PickLetterWindow { get; set; } =
        ShowWindowPicker;
    internal Func<Window, string?> PickLetterDocument { get; set; } = owner =>
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择文档 · 寄信时发送给 Hermes",
            Filter = "可读文档|*.pdf;*.docx;*.md;*.txt;*.csv",
            CheckFileExists = true,
            Multiselect = false,
        };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    };

    private static WindowTextCandidate? ShowWindowPicker(Window owner, IReadOnlyList<WindowTextCandidate> candidates)
    {
        if (candidates.Count == 0) return null;
        var dialog = new Window
        {
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 500, Height = 360, ShowInTaskbar = false, Title = "选择要读取文字的窗口",
        };
        var list = new ListBox { ItemsSource = candidates, Margin = new Thickness(12), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var choose = new Button { Content = "读取选定窗口", IsDefault = true, IsEnabled = false, Margin = new Thickness(6) };
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(6) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(choose);
        var panel = new DockPanel();
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(list);
        dialog.Content = panel;
        list.SelectionChanged += (_, _) => choose.IsEnabled = list.SelectedItem is WindowTextCandidate;
        choose.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true ? list.SelectedItem as WindowTextCandidate : null;
    }

    private static string? DroppableAttachmentKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" => "image",
        ".pdf" or ".docx" or ".md" or ".txt" or ".csv" => "file",
        _ => null,
    };

    private void EnablePetAttachmentDrop(TransparentPropWindow window)
    {
        window.AllowDrop = true;
        window.PreviewDragEnter += Feedback;
        window.PreviewDragOver += Feedback;
        window.PreviewDragLeave += (_, _) => { SetPetDropHighlight(false); HandoffLeave(); };
        window.PreviewDrop += async (_, e) =>
        {
            var path = DropPath(e);
            if ((HandoffReady && HasDropFile(e.Data)) || handoffActive)
            {
                var point = e.GetPosition(window);
                var valid = path is not null && handoffActive && HandoffCanHover && HandoffRect(30, 18, 196, 206).Contains(point) &&
                    e.AllowedEffects.HasFlag(DragDropEffects.Copy) && DroppableAttachmentKind(path) == handoffKind;
                e.Handled = true; e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
                if (valid) await HandoffDropAsync(path!, point);
                else if (!handoffPending) CancelHandoff("invalid-drop");
                return;
            }
            var text = path is null ? DropText(e.Data) : null;
            var accepted = (path is not null || text is not null) && CanReceiveAttachmentDrop() &&
                PetAttachmentHit(e.GetPosition(window)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
            e.Handled = true;
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            SetPetDropHighlight(false);
            if (!accepted) return;
            if (path is not null)
            {
                if (await ReceiveDroppedAttachmentAsync(path)) PlayReaction("M23");
            }
            else ReceiveDroppedText(text!);
        };

        void Feedback(object sender, System.Windows.DragEventArgs e)
        {
            var path = DropPath(e);
            if ((HandoffReady || handoffActive) && (HasDropFile(e.Data) || handoffActive))
            {
                SetPetDropHighlight(false);
                e.Effects = handoffPending ? DragDropEffects.None : HandoffHover(path, e.GetPosition(window), e.AllowedEffects);
                e.Handled = true;
                return;
            }
            var accepted = (path is not null || HasDropText(e.Data)) && CanReceiveAttachmentDrop() &&
                PetAttachmentHit(e.GetPosition(window)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
            SetPetDropHighlight(accepted);
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    private static bool HasDropFile(System.Windows.IDataObject data)
    {
        try { return data.GetDataPresent(System.Windows.DataFormats.FileDrop, false); }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }
    private static bool HasDropText(System.Windows.IDataObject data)
    {
        try { return data.GetDataPresent(System.Windows.DataFormats.UnicodeText, false); }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    private static string? DropText(System.Windows.IDataObject data)
    {
        if (!HasDropText(data)) return null;
        try
        {
            if (data.GetData(System.Windows.DataFormats.UnicodeText, false) is not string text ||
                string.IsNullOrWhiteSpace(text) || text.Length > LetterExcerptLimit ||
                text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))) return null;
            return text;
        }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    private void ReceiveDroppedText(string text)
    {
        var state = bridge.GetViewState();
        if (!CanReceiveAttachmentDrop() || bridge.ConnectedAdapter is not { } adapter) return;
        if (!AddLetterContext(LetterContext.Create(state, adapter, "window", "拖入的文字", text, false))) return;
        Open(DeskPropKind.Letter);
        Host(DeskPropKind.Letter)?.PostEvent(new { type = "letter.attachment.received", state.RoleId, letterId = state.ActiveLetterId });
        LogStage("letter.attachment.receive", "LETTER_ATTACHMENT_READY");
    }

    private bool PetAttachmentHit(Point point) => petAttachmentRegions.Any(region => region.Contains(point));

    private bool petDropHighlighted;
    private void SetPetDropHighlight(bool active)
    {
        if (petDropHighlighted == active) return;
        petDropHighlighted = active;
        PetHost?.PostEvent(new { type = "character.drop-target", active });
    }

    private static string? DropPath(System.Windows.DragEventArgs e)
    {
        try
        {
            var paths = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop, false)
                ? e.Data.GetData(System.Windows.DataFormats.FileDrop, false) as string[] : null;
            return paths is [{ } path] && DroppableAttachmentKind(path) is not null ? path : null;
        }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    private bool CanReceiveAttachmentDrop() => !disposed && !choosingLetterImage && !HasReport &&
        !petDragging && fetchAction is null && run is null && pending is null &&
        bridge.ConnectedAdapter is { HarnessKind: "hermes", Capabilities: { StreamingChat: true, Attachments: true } };

    internal Func<CancellationToken, Task>? BeforeDroppedAttachmentRead { get; set; }

    internal async Task<bool> ReceiveDroppedAttachmentAsync(string path, Func<bool>? isCurrent = null, bool handoff = false)
    {
        var state = bridge.GetViewState();
        var adapter = bridge.ConnectedAdapter;
        var kind = DroppableAttachmentKind(path);
        if (!CanReceiveAttachmentDrop() || adapter is null || kind is null || isCurrent?.Invoke() == false ||
            handoff && kind == "image" && letterImage is { } current && current.Matches(state, adapter)) return false;
        var token = shutdown.Token;
        var revision = letterImageRevision;
        choosingLetterImage = true;
        if (!handoff) attachmentCatchUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(1050);
        try
        {
            if (BeforeDroppedAttachmentRead is { } hook) await hook(token);
            if (isCurrent?.Invoke() == false || !AttachmentScopeMatches(state, adapter, revision)) return false;
            LetterImage? image = null;
            LetterContext? context = null;
            if (kind == "image") image = await Task.Run(() => ReadLetterImage(path, state, adapter, token), token);
            else context = await ReadLetterDocumentAsync(path, state, adapter, token);
            if (isCurrent?.Invoke() == false || !AttachmentScopeMatches(state, adapter, revision)) return false;
            if (image is not null) letterImage = image;
            else if (context is not null && !AddLetterContext(context)) return false;
            Open(DeskPropKind.Letter);
            Host(DeskPropKind.Letter)?.PostEvent(new
                { type = "letter.attachment.received", state.RoleId, letterId = state.ActiveLetterId });
            LogStage("letter.attachment.receive", "LETTER_ATTACHMENT_READY");
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error) when (IsAttachmentReadFailure(error))
        {
            if (!handoff || isCurrent?.Invoke() != false) PetHost?.PostEvent(new { type = "character.drop-error" });
            LogStage("letter.attachment.receive", "LETTER_ATTACHMENT_INVALID");
            return false;
        }
        finally { choosingLetterImage = false; }
    }

    private bool AttachmentScopeMatches(CompanionStageViewState state, StageAdapterConnection adapter, int revision)
    {
        if (disposed || letterImageRevision != revision || run is not null || pending is not null ||
            !ReferenceEquals(bridge.ConnectedAdapter, adapter)) return false;
        var current = bridge.GetViewState();
        return current.RoleId == state.RoleId && current.ActiveLetterId == state.ActiveLetterId && CanAttachLetterImage(current);
    }

    private object LetterAttachments(CompanionStageViewState state)
    {
        var adapter = bridge.ConnectedAdapter;
        var image = letterImage is { } current && current.Matches(state, adapter) ? current : null;
        return new
        {
            image = image is null ? null : new { image.Id, image.Preview, image.Width, image.Height },
            contexts = letterContexts.Values.Where(value => value.Matches(state, adapter))
                .Select(value => new { value.Id, value.Kind, value.Title, value.Text, value.Truncated, value.FileType }).ToArray(),
        };
    }

    private void ClearLetterAttachments()
    {
        ClearLetterImage();
        letterContexts.Clear();
    }

    private async Task<WebSurfaceCommandResult> ChooseLetterContextAsync(Window owner, CompanionStageViewState state,
        string kind, CancellationToken token)
    {
        var adapter = bridge.ConnectedAdapter;
        if (!CanAttachLetterImage(state) || adapter is null || choosingLetterImage || run is not null || pending is not null)
            return Fail("LETTER_IMAGE_UNAVAILABLE");
        var revision = letterImageRevision;
        choosingLetterImage = true;
        try
        {
            LetterContext context;
            if (kind == "window")
            {
                if (PickLetterWindow(owner, windowReader.ListCandidates()) is not { } selected) return Ok(LetterAttachments(state));
                var snapshot = await windowReader.ReadAsync(selected.Token, token);
                if (!snapshot.CanAttach) return Fail("LETTER_WINDOW_NO_TEXT");
                context = LetterContext.Create(state, adapter, kind, snapshot.SourceTitle,
                    snapshot.Text, snapshot.Status == WindowTextReadStatus.Partial);
            }
            else
            {
                if (PickLetterDocument(owner) is not { } path) return Ok(LetterAttachments(state));
                context = await ReadLetterDocumentAsync(path, state, adapter, token);
            }
            if (!owner.IsVisible || !AttachmentScopeMatches(state, adapter, revision)) return Fail("LETTER_IMAGE_STALE");
            if (!AddLetterContext(context)) return Fail("LETTER_ATTACHMENT_LIMIT");
            return Ok(LetterAttachments(state));
        }
        catch (Exception error) when (IsAttachmentReadFailure(error))
        { return Fail(error is EmptyLetterDocumentException ? "LETTER_DOCUMENT_NO_TEXT" : "LETTER_DOCUMENT_INVALID"); }
        finally { choosingLetterImage = false; }
    }

    private static bool IsAttachmentReadFailure(Exception error) => error is SelectedImageException or IOException
        or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException or InvalidDataException
        or JsonException or InvalidOperationException or KeyNotFoundException or System.Runtime.InteropServices.COMException;

    private async Task<LetterContext> ReadLetterDocumentAsync(string path, CompanionStageViewState state,
        StageAdapterConnection adapter, CancellationToken token)
    {
        if (DroppableAttachmentKind(path) != "file" || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Unsupported attachment file.");
        RejectImageReparseDirectories(Path.GetDirectoryName(path)!);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (input.Length is <= 0 or > SelectedImageFormat.MaxSourceBytes)
            throw new IOException("Attachment size is outside the accepted range.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1) throw new IOException("Attachment grew during reading.");
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var title = Path.GetFileName(path);
        var mime = extension switch
        {
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => null,
        };
        if (mime is not null)
            return LetterContext.Create(state, adapter, "file", title, "", false, extension[1..]) with
                { Bytes = bytes, Mime = mime };

        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text)) throw new EmptyLetterDocumentException();
        if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new InvalidDataException("Unsupported text control character.");
        var context = LetterContext.Create(state, adapter, "file", title, text, false, extension[1..]);
        return adapter.Capabilities is { OrderedAttachments: true, ManagedAttachments: true }
            ? context with { Bytes = bytes, Mime = "text/plain" } : context;
    }

    private sealed class EmptyLetterDocumentException() : IOException("The document has no readable text.");

    private sealed record LetterContext(string Id, string RoleId, string LetterId, StageAdapterConnection Adapter,
        string Kind, string Title, string Text, bool Truncated, string? FileType)
    {
        internal byte[]? Bytes { get; init; }
        internal string? Mime { get; init; }

        internal static LetterContext Create(CompanionStageViewState state, StageAdapterConnection adapter,
            string kind, string title, string text, bool truncated, string? fileType = null)
        {
            var length = Math.Min(text.Length, LetterExcerptLimit);
            if (length < text.Length && char.IsHighSurrogate(text[length - 1])) length--;
            return new(Guid.NewGuid().ToString("N"), state.RoleId, state.ActiveLetterId, adapter, kind,
                title.Length <= 160 ? title : title[..160], text[..length], truncated || length < text.Length, fileType);
        }

        internal bool Matches(CompanionStageViewState state, StageAdapterConnection? adapter) =>
            RoleId == state.RoleId && LetterId == state.ActiveLetterId && ReferenceEquals(Adapter, adapter);
    }
}
