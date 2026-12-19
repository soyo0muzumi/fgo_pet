using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using FgoPet.App.Windowing;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;
using Windows.Data.Pdf;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private readonly SemaphoreSlim previewSlots = new(2);
    private readonly Dictionary<CancellationTokenSource, Guid> attachmentPreviews = [];

    private void CancelAttachmentPreviews(Guid view)
    {
        foreach (var pair in attachmentPreviews.ToArray())
            if (pair.Value == view) pair.Key.Cancel();
    }

    // Mirrors personal.scope for the ASCII Stage identifier alphabet.
    internal static string InboxScope(string role, string letter) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"[\"{role}\", \"{letter}\"]")))[..24].ToLowerInvariant();

    internal static bool ValidInboxObject(string name) =>
        Regex.IsMatch(name, @"\A[a-f0-9]{64}\.(pdf|docx|md|txt|csv|png|jpg)\z");

    private async Task<WebSurfaceCommandResult> AccessAttachmentAsync(Window owner, CompanionStageViewState state,
        JsonElement data, CancellationToken token)
    {
        var adapter = bridge.ConnectedAdapter;
        var operation = Field(data, "operation");
        if (adapter is not { HarnessKind: "hermes", Capabilities.ManagedAttachments: true } ||
            Field(data, "letterId") is not { } letter || Field(data, "turnId") is not { } turn ||
            Field(data, "attachmentId") is not { } id ||
            operation is not ("preview" or "save" or "locate" or "open")) return Fail();
        bool Current() => !disposed && ReferenceEquals(adapter, bridge.ConnectedAdapter) &&
            bridge.GetViewState() is { } now && now.RoleId == state.RoleId && now.ActiveLetterId == state.ActiveLetterId;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        timer.CancelAfter(TimeSpan.FromSeconds(8));
        var ct = timer.Token;
        if (operation == "preview" && Guid.TryParseExact(Field(data, "view"), "D", out var previewView))
            attachmentPreviews.Add(timer, previewView);
        try
        {
            await previewSlots.WaitAsync(ct);
            try
            {
                var request = JsonSerializer.SerializeToElement(new
                    { state.RoleId, state.MainChannelId, letterId = letter, turnId = turn, attachmentId = id }, Json);
                var receipt = await bridge.RequestLetterAsync("letter.attachment.resolve", request, ct);
                if (!Current() || !receipt.Ok || receipt.Data is not JsonElement binding ||
                    Field(binding, "scope") is not { } folder || folder != InboxScope(state.RoleId, letter) ||
                    Field(binding, "object") is not { } name || !ValidInboxObject(name))
                    return Fail(receipt.ErrorCode == "INVALID_ATTACHMENT" ? "ATTACHMENT_EXPIRED" : "LETTER_UNAVAILABLE");
                var directory = Path.Combine(StageApplicationRuntime.ResolveStageRoot(paths), "hermes-inbox", folder);
                RejectImageReparseDirectories(directory);
                var path = Path.Combine(directory, name);
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    return Fail("ATTACHMENT_EXPIRED");
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
                if (file.Length is <= 0 or > 8 * 1024 * 1024) return Fail("ATTACHMENT_EXPIRED");
                var bytes = new byte[(int)file.Length];
                await file.ReadExactlyAsync(bytes, ct);
                if (!Current() || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(name[..64], StringComparison.OrdinalIgnoreCase))
                    return Fail("ATTACHMENT_EXPIRED");
                var ext = Path.GetExtension(name);
                if (operation == "save")
                {
                    var dialog = new Microsoft.Win32.SaveFileDialog
                        { FileName = "附件" + ext, DefaultExt = ext, Filter = $"附件|*{ext}", AddExtension = true };
                    using (EnterModalDialog(DeskPropKind.Letter))
                        if (dialog.ShowDialog(owner) != true) return Ok(new { saved = false });
                    if (!Current()) return Fail("ATTACHMENT_EXPIRED");
                    await SaveAttachmentCopyAsync(dialog.FileName, ext, bytes, Current, token);
                    return Ok(new { saved = true });
                }
                if (operation == "locate")
                {
                    var options = new Windows.System.FolderLauncherOptions();
                    options.ItemsToSelect.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                    var location = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(directory);
                    return Current() && await Windows.System.Launcher.LaunchFolderAsync(location, options) ? Ok() : Fail();
                }
                var preview = await Task.Run(() => AttachmentPreviewAsync(bytes, ext, ct, operation == "open"), ct);
                return Current() ? Ok(preview) : Fail();
            }
            finally { previewSlots.Release(); }
        }
        catch (OperationCanceledException) { return Fail("PREVIEW_UNAVAILABLE"); }
        catch (Exception error) when (IsAttachmentReadFailure(error) || error is System.Xml.XmlException)
        {
            LogStage("letter.attachment.access", "ATTACHMENT_ACCESS_FAILED");
            return Fail("ATTACHMENT_ACCESS_FAILED");
        }
        finally { attachmentPreviews.Remove(timer); }
    }

    internal static async Task SaveAttachmentCopyAsync(string destination, string extension, byte[] bytes,
        Func<bool> current, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(destination) || destination.StartsWith(@"\\", StringComparison.Ordinal) ||
            Path.GetPathRoot(destination)?.Length != 3 || destination[2..].Contains(':') ||
            !string.Equals(Path.GetExtension(destination), extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var folder = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        RejectImageReparseDirectories(folder);
        token.ThrowIfCancellationRequested();
        var temporary = Path.Combine(folder, $".mash-{Guid.NewGuid():N}.tmp");
        var pending = false;
        try
        {
            await using (var copy = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
            {
                pending = true;
                await copy.WriteAsync(bytes, token);
            }
            token.ThrowIfCancellationRequested();
            if (!current()) throw new OperationCanceledException();
            RejectImageReparseDirectories(folder);
            File.Move(temporary, destination, overwrite: false);
            pending = false;
        }
        finally
        {
            if (pending) File.Delete(temporary);
        }
    }

    internal static async Task<object> AttachmentPreviewAsync(byte[] bytes, string ext, CancellationToken ct, bool open = false)
    {
        using var input = new MemoryStream(bytes, writable: false);
        if (ext is ".png" or ".jpg")
        {
            var (width, height) = FgoPet.Core.Dialogue.SelectedImageFormat.Inspect(bytes, ext);
            if (open) return new { image = "data:image/" + (ext == ".png" ? "png" : "jpeg") +
                ";base64," + Convert.ToBase64String(bytes), photo = true };
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = input;
            if (width >= height) bitmap.DecodePixelWidth = Math.Min(800, width);
            else bitmap.DecodePixelHeight = Math.Min(800, height);
            bitmap.EndInit();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var png = new MemoryStream();
            encoder.Save(png);
            return new { image = "data:image/png;base64," + Convert.ToBase64String(png.ToArray()), photo = true };
        }
        if (ext == ".pdf")
        {
            using var source = input.AsRandomAccessStream();
            var pdf = await PdfDocument.LoadFromStreamAsync(source).AsTask(ct);
            using var page = pdf.GetPage(0);
            var scale = 800 / Math.Max(page.Size.Width, page.Size.Height);
            using var output = new MemoryStream();
            using var target = output.AsRandomAccessStream();
            await page.RenderToStreamAsync(target, new PdfPageRenderOptions
            {
                DestinationWidth = Math.Clamp((uint)(page.Size.Width * scale), 1u, 800u),
                DestinationHeight = Math.Clamp((uint)(page.Size.Height * scale), 1u, 800u)
            }).AsTask(ct);
            // WinRT may rasterize at a higher resolution than the requested destination.
            ct.ThrowIfCancellationRequested();
            if (output.Length > 16_000_000) throw new InvalidDataException();
            output.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = output;
            if (page.Size.Width >= page.Size.Height) bitmap.DecodePixelWidth = 800;
            else bitmap.DecodePixelHeight = 800;
            bitmap.EndInit();
            if (bitmap.PixelWidth > 800 || bitmap.PixelHeight > 800) throw new InvalidDataException();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var png = new MemoryStream();
            encoder.Save(png);
            ct.ThrowIfCancellationRequested();
            if (png.Length > 2_800_000) throw new InvalidDataException();
            return new { image = "data:image/png;base64," + Convert.ToBase64String(png.ToArray()) };
        }
        if (ext == ".csv" && !open) return new { link = true };
        var limit = open ? 12000 : 600;
        if (ext == ".docx")
        {
            using var zip = new System.IO.Compression.ZipArchive(input);
            if (zip.GetEntry("word/document.xml") is not { Length: > 0 and <= 4194304 } document)
                throw new InvalidDataException();
            using var stream = document.Open();
            using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
                { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4194304 });
            var excerpt = new StringBuilder();
            while (excerpt.Length < limit && reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NamespaceURI != "http://schemas.openxmlformats.org/wordprocessingml/2006/main") continue;
                if (reader.NodeType == System.Xml.XmlNodeType.Element && reader.LocalName == "t")
                    excerpt.Append(reader.ReadString());
                if (reader.NodeType == System.Xml.XmlNodeType.EndElement && reader.LocalName == "p") excerpt.AppendLine();
            }
            return new { excerpt = excerpt.ToString(0, Math.Min(limit, excerpt.Length)) };
        }
        using var text = new StreamReader(input, new UTF8Encoding(false, true));
        var buffer = new char[limit];
        var count = await text.ReadBlockAsync(buffer, ct);
        if (count > 0 && char.IsHighSurrogate(buffer[count - 1])) count--;
        return new { excerpt = new string(buffer, 0, count) };
    }
}
