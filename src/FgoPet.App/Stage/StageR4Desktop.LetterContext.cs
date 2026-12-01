using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FgoPet.App.Windowing;
using FgoPet.Core.Dialogue;
using FgoPet.Kernel.Companion;
using FgoPet.Platform.Processes;
using FgoPet.Platform.WindowText;
using FgoPet.Plugin.Documents;
using FgoPet.StageRpc;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private const int LetterExcerptLimit = 12_000;
    private TimeSpan attachmentCatchUntil;
    private Rect petAttachmentRegion;
    private readonly Dictionary<string, LetterContext> letterContexts = new(StringComparer.Ordinal);

    internal Func<Window, IReadOnlyList<WindowTextCandidate>, WindowTextCandidate?> PickLetterWindow { get; set; } =
        ShowWindowPicker;
    internal Func<Window, string?> PickLetterDocument { get; set; } = owner =>
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择文档 · 本机提取正文",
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
        window.PreviewDragLeave += (_, _) => SetPetDropHighlight(false);
        window.PreviewDrop += async (_, e) =>
        {
            var path = DropPath(e);
            var accepted = path is not null && CanReceiveAttachmentDrop() &&
                PetAttachmentHit(e.GetPosition(window)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
            e.Handled = true;
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            SetPetDropHighlight(false);
            if (accepted) await ReceiveDroppedAttachmentAsync(path!);
        };

        void Feedback(object sender, System.Windows.DragEventArgs e)
        {
            var accepted = DropPath(e) is not null && CanReceiveAttachmentDrop() &&
                PetAttachmentHit(e.GetPosition(window)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
            SetPetDropHighlight(accepted);
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    private bool PetAttachmentHit(Point point) => petAttachmentRegion.Width > 0 && petAttachmentRegion.Contains(point);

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

    internal async Task<bool> ReceiveDroppedAttachmentAsync(string path)
    {
        var state = bridge.GetViewState();
        var adapter = bridge.ConnectedAdapter;
        var kind = DroppableAttachmentKind(path);
        if (!CanReceiveAttachmentDrop() || adapter is null || kind is null) return false;
        var token = shutdown.Token;
        var revision = letterImageRevision;
        choosingLetterImage = true;
        try
        {
            LetterImage? image = null;
            LetterContext? context = null;
            if (kind == "image") image = await Task.Run(() => ReadLetterImage(path, state, adapter, token), token);
            else context = await ReadLetterDocumentAsync(path, state, adapter, token);
            if (!AttachmentScopeMatches(state, adapter, revision)) return false;
            attachmentCatchUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(1050);
            await Task.Delay(850, token);
            if (!AttachmentScopeMatches(state, adapter, revision)) return false;
            if (image is not null) letterImage = image;
            else if (context is not null) letterContexts["file"] = context;
            Open(DeskPropKind.Letter);
            Host(DeskPropKind.Letter)?.PostEvent(new
                { type = "letter.attachment.received", state.RoleId, letterId = state.ActiveLetterId });
            LogStage("letter.attachment.receive", "LETTER_ATTACHMENT_READY");
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error) when (IsAttachmentReadFailure(error))
        {
            PetHost?.PostEvent(new { type = "character.drop-error" });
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
            letterContexts[kind] = context;
            return Ok(LetterAttachments(state));
        }
        catch (Exception error) when (IsAttachmentReadFailure(error))
        { return Fail(error is DocumentExtractionException { Code: "DOCUMENT_NO_TEXT" } ? "LETTER_DOCUMENT_NO_TEXT" : "LETTER_DOCUMENT_INVALID"); }
        finally { choosingLetterImage = false; }
    }

    private static bool IsAttachmentReadFailure(Exception error) => error is SelectedImageException or IOException
        or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException or DocumentExtractionException
        or JsonException or InvalidOperationException or KeyNotFoundException or System.Runtime.InteropServices.COMException;

    private async Task<LetterContext> ReadLetterDocumentAsync(string path, CompanionStageViewState state,
        StageAdapterConnection adapter, CancellationToken token)
    {
        if (DroppableAttachmentKind(path) != "file" || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new DocumentExtractionException("DOCUMENT_UNSUPPORTED");
        RejectImageReparseDirectories(Path.GetDirectoryName(path)!);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (input.Length is <= 0 or > SelectedImageFormat.MaxSourceBytes)
            throw new DocumentExtractionException("DOCUMENT_INPUT_TOO_LARGE");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1) throw new DocumentExtractionException("DOCUMENT_INPUT_TOO_LARGE");
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var title = Path.GetFileName(path);
        try
        {
            var (text, partial) = extension == ".pdf" ? await ReadLetterPdfAsync(bytes, token) : extension == ".docx"
                ? (await Task.Run(() => DocxTextExtractor.Extract(bytes, token), token), false)
                : (new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'), false);
            if (string.IsNullOrWhiteSpace(text) || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw new DocumentExtractionException("DOCUMENT_NO_TEXT");
            return LetterContext.Create(state, adapter, "file", title, text, partial);
        }
        catch (Exception error) when (IsAttachmentReadFailure(error))
        {
            LogStage("letter.document.preview", "LETTER_DOCUMENT_TYPE_PREVIEW");
            return LetterContext.Create(state, adapter, "file", title, "", false, extension[1..]);
        }
    }

    private async Task<(string Text, bool Partial)> ReadLetterPdfAsync(byte[] bytes, CancellationToken token)
    {
        const int maxPages = 5;
        var parser = Path.Combine(AppContext.BaseDirectory, "FgoPet.DocumentParser.exe");
        if (!File.Exists(parser)) throw new DocumentExtractionException("DOCUMENT_PARSER_UNAVAILABLE");
        var text = new StringBuilder();
        var version = Convert.ToHexString(SHA256.HashData(bytes));
        var total = maxPages;
        var skipped = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        for (var page = 1; page <= Math.Min(total, maxPages) && text.Length < LetterExcerptLimit; page++)
        {
            BoundedProcessResult result;
            try
            {
                result = await documentRunner.RunAsync(new(parser, [page.ToString(CultureInfo.InvariantCulture)],
                    AppContext.BaseDirectory, TimeSpan.FromSeconds(5), MaxOutputBytes: 2097152, MaxProcesses: 1)
                    { StandardInput = bytes }, deadline.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new DocumentExtractionException("DOCUMENT_PARSE_TIMEOUT"); }
            token.ThrowIfCancellationRequested();
            if (!result.Started || result.Exit != BoundedProcessExit.Completed || result.Truncated)
                throw new DocumentExtractionException("DOCUMENT_PARSE_FAILED");
            using var output = JsonDocument.Parse(result.StandardOutput, new() { MaxDepth = 8 });
            var data = output.RootElement;
            if (!data.GetProperty("success").GetBoolean())
            {
                var error = data.GetProperty("errorCode").GetString();
                if (error == "DOCUMENT_NO_TEXT") { skipped = true; continue; }
                if (error == "DOCUMENT_PAGE_NOT_FOUND") { total = page - 1; break; }
                throw new DocumentExtractionException("DOCUMENT_PARSE_FAILED");
            }
            if (result.ExitCode != 0 || data.GetProperty("page").GetInt32() != page ||
                data.GetProperty("sourceVersion").GetString() != version)
                throw new DocumentExtractionException("DOCUMENT_PARSE_FAILED");
            total = data.GetProperty("totalPages").GetInt32();
            text.AppendLine(data.GetProperty("content").GetString());
        }
        return (text.ToString(), skipped || total > maxPages || text.Length >= LetterExcerptLimit);
    }

    private sealed record LetterContext(string Id, string RoleId, string LetterId, StageAdapterConnection Adapter,
        string Kind, string Title, string Text, bool Truncated, string? FileType)
    {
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
