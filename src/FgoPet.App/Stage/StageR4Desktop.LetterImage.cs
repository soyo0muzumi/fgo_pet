using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FgoPet.Core.Dialogue;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private LetterImage? letterImage;
    private readonly List<SentLetterAttachment> sentLetterAttachments = [];
    private bool choosingLetterImage;
    private int letterImageRevision;

    internal Func<Window, string?> PickLetterImage { get; set; } = owner =>
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择图片 · 寄信时发送给 Hermes",
            Filter = "PNG 或 JPEG 图片|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false,
        };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    };

    private bool CanAttachLetterImage(CompanionStageViewState state) => state.CanSendLetter &&
        bridge.ConnectedAdapter is { HarnessKind: "hermes", Capabilities.Attachments: true };

    private async Task<WebSurfaceCommandResult> ChooseLetterImageAsync(Window owner, CompanionStageViewState state,
        CancellationToken token)
    {
        var adapter = bridge.ConnectedAdapter;
        if (!CanAttachLetterImage(state) || adapter is null || choosingLetterImage || run is not null)
            return Fail("LETTER_IMAGE_UNAVAILABLE");
        var revision = letterImageRevision;
        choosingLetterImage = true;
        try
        {
            if (PickLetterImage(owner) is not { } path) return Ok();
            var image = await Task.Run(() => ReadLetterImage(path, state, adapter, token), token);
            var current = bridge.GetViewState();
            if (disposed || revision != letterImageRevision || !owner.IsVisible || run is not null ||
                !CanAttachLetterImage(current) || !image.Matches(current, bridge.ConnectedAdapter))
                return Fail("LETTER_IMAGE_STALE");
            letterImage = image;
            return Ok(new { image.Id, image.Preview, image.Width, image.Height });
        }
        catch (Exception error) when (error is SelectedImageException or IOException or UnauthorizedAccessException
            or ArgumentException or FormatException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            return Fail("LETTER_IMAGE_INVALID");
        }
        finally { choosingLetterImage = false; }
    }

    private static LetterImage ReadLetterImage(string path, CompanionStageViewState state,
        StageAdapterConnection adapter, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new SelectedImageException("IMAGE_LOCAL_FILE_REQUIRED");
        RejectImageReparseDirectories(Path.GetDirectoryName(path)!);
        using var file = File.OpenRead(path);
        if (file.Length is < 24 or > SelectedImageFormat.MaxSourceBytes)
            throw new SelectedImageException("IMAGE_SIZE_LIMIT");
        var source = new byte[(int)file.Length];
        file.ReadExactly(source);
        var extension = Path.GetExtension(path);
        var (width, height) = SelectedImageFormat.Inspect(source, extension);
        var clean = SelectedImageSanitizer.Prepare(source, extension);
        if (clean.Length > ChatImageInput.MaxBytes) throw new SelectedImageException("IMAGE_SIZE_LIMIT");
        token.ThrowIfCancellationRequested();

        using var stream = new MemoryStream(clean, writable: false);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (frame.Frames.Count != 1 || frame.Frames[0].PixelWidth != width || frame.Frames[0].PixelHeight != height)
            throw new SelectedImageException("IMAGE_INVALID_DATA");
        var scale = Math.Min(1, 320d / Math.Max(width, height));
        var pixels = new FormatConvertedBitmap(frame.Frames[0], PixelFormats.Bgra32, null, 0);
        var verified = new byte[checked(width * height * 4)];
        pixels.CopyPixels(verified, width * 4, 0);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, verified, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap, new ScaleTransform(scale, scale))));
        using var preview = new MemoryStream();
        encoder.Save(preview);
        token.ThrowIfCancellationRequested();
        return new(Guid.NewGuid().ToString("N"), state.RoleId, state.ActiveLetterId, adapter, clean,
            extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg",
            "data:image/png;base64," + Convert.ToBase64String(preview.ToArray()), width, height);
    }

    private static void RejectImageReparseDirectories(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Attachment directory is a reparse point.");
    }

    private string StageLetterAttachment(string name, byte[] bytes)
    {
        var directory = Path.Combine(StageApplicationRuntime.ResolveStageRoot(paths), "runtime", "staged");
        RejectImageReparseDirectories(directory);
        Directory.CreateDirectory(directory);
        RejectImageReparseDirectories(directory);
        var file = Path.Combine(directory, name);
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            stream.Write(bytes);
            stream.Flush();
        }
        catch (IOException)
        {
            stream.Dispose();
            DeleteStagedLetterAttachment(file);
            throw;
        }
        return file;
    }

    private void ClearLetterImage()
    {
        letterImageRevision++;
        letterImage = null;
    }

    private void DeleteStagedLetterAttachment(string file)
    {
        try
        {
            RejectImageReparseDirectories(Path.GetDirectoryName(file)!);
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { LogStage("letter.attachment.cleanup", "LETTER_ATTACHMENT_CLEANUP_FAILED"); }
    }

    private void ReleaseSentLetterAttachments(Func<SentLetterAttachment, bool> release)
    {
        for (var i = sentLetterAttachments.Count - 1; i >= 0; i--)
        {
            var item = sentLetterAttachments[i];
            if (!release(item)) continue;
            DeleteStagedLetterAttachment(item.File);
            sentLetterAttachments.RemoveAt(i);
        }
    }

    private sealed record LetterImage(string Id, string RoleId, string LetterId, StageAdapterConnection Adapter,
        byte[] Bytes, string Mime, string Preview, int Width, int Height)
    {
        internal bool Matches(CompanionStageViewState state, StageAdapterConnection? adapter) =>
            RoleId == state.RoleId && LetterId == state.ActiveLetterId && ReferenceEquals(Adapter, adapter);
    }

    private sealed record SentLetterAttachment(string RoleId, string LetterId, StageAdapterConnection Adapter,
        string File, DateTimeOffset Expires)
    {
        internal string? RunId { get; set; }
    }
}
