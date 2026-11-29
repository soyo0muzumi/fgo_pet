using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FgoPet.App.CardDeck;

/// <summary>
/// Extracts native Windows shell icons and bounded image thumbnails into memory-only PNG data URLs.
/// Never invokes third-party shell thumbnail handlers for image files or UNC network paths.
/// </summary>
internal static class WindowsShellIconExtractor
{
    private const long MaxThumbnailBytes = 16L * 1024 * 1024;
    private const int ThumbnailDecodeWidth = 192;
    private const int ShellIconSizePx = 128;
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint WmGetIcon = 0x007F;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int GclpHIcon = -14;
    private const uint CfBitmap = 2;
    private const uint CfDib = 8;
    private const uint CfDibV5 = 17;
    private const int Srccopy = 0x00CC0020;
    private const int MaxCapturedImageDimension = 4096;
    private const long MaxCapturedImagePixels = 4_194_304;
    private const int MaxCapturedImageBytes = 8 * 1024 * 1024;

    private static readonly Guid ShellItemImageFactoryIid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif",
    };

    private static readonly HashSet<string> SnippetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".rst", ".adoc", ".csv", ".tsv", ".json", ".xml", ".xaml", ".yaml", ".yml", ".toml",
        ".cs", ".csproj", ".py", ".js", ".jsx", ".ts", ".tsx", ".html", ".css", ".sql", ".rs", ".go",
        ".java", ".kt", ".c", ".cpp", ".h", ".hpp", ".swift", ".rb", ".sh", ".ps1", ".log",
    };

    public static bool IsSafeLocalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.StartsWith("\\\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            return !full.StartsWith("\\\\", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool IsImageExtension(string? extension) =>
        !string.IsNullOrEmpty(extension) && ImageExtensions.Contains(extension);

    public static bool HasDroppablePayload(IDataObject? data) =>
        data is not null
        && (data.GetDataPresent(DataFormats.FileDrop)
            || data.GetDataPresent(DataFormats.UnicodeText)
            || data.GetDataPresent(DataFormats.Text));

    public static IReadOnlyList<string> TryExtractDroppedLocalPaths(IDataObject? data, int maxCount = 5)
    {
        if (data is null)
        {
            return [];
        }

        if (!data.GetDataPresent(DataFormats.FileDrop))
        {
            var rawText = ReadRawDroppedText(data)?.Trim();
            if (!string.IsNullOrWhiteSpace(rawText)
                && !rawText.Contains('\n')
                && !rawText.Contains('\r')
                && IsSafeLocalPath(rawText))
            {
                var full = Path.GetFullPath(rawText);
                if (File.Exists(full) || Directory.Exists(full))
                {
                    return [full];
                }
            }
            return [];
        }

        if (data.GetData(DataFormats.FileDrop) is not string[] rawPaths || rawPaths.Length == 0)
        {
            return [];
        }

        var result = new List<string>(Math.Min(maxCount, rawPaths.Length));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawPaths)
        {
            if (result.Count >= maxCount)
            {
                break;
            }
            if (!IsSafeLocalPath(raw))
            {
                continue;
            }

            var full = Path.GetFullPath(raw);
            if ((File.Exists(full) || Directory.Exists(full)) && seen.Add(full))
            {
                result.Add(full);
            }
        }
        return result;
    }

    public static string? TryExtractDroppedText(IDataObject? data, int maxChars = 4000)
    {
        if (data is null || data.GetDataPresent(DataFormats.FileDrop))
        {
            return null;
        }

        var raw = ReadRawDroppedText(data);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (!trimmed.Contains('\n') && !trimmed.Contains('\r') && IsSafeLocalPath(trimmed))
        {
            try
            {
                var full = Path.GetFullPath(trimmed);
                if (File.Exists(full) || Directory.Exists(full))
                {
                    return null;
                }
            }
            catch (Exception)
            {
                // Treat non-resolvable strings as plain text
            }
        }

        return trimmed.Length <= maxChars ? trimmed : trimmed[..maxChars];
    }

    private static string? ReadRawDroppedText(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.UnicodeText)
            && data.GetData(DataFormats.UnicodeText) is string unicode)
        {
            return unicode;
        }
        if (data.GetDataPresent(DataFormats.Text)
            && data.GetData(DataFormats.Text) is string plain)
        {
            return plain;
        }
        return null;
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024) return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KB");
        if (bytes < 1024L * 1024 * 1024) return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F1} MB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GB");
    }

    public static string ResolveAccentToken(bool isDirectory, string? extension)
    {
        var ext = (extension ?? string.Empty).ToLowerInvariant();
        if (isDirectory || ext is ".zip" or ".7z" or ".rar")
        {
            return "amber";
        }
        if (ext is ".pdf" or ".ppt" or ".pptx")
        {
            return "rose";
        }
        if (ext is ".xls" or ".xlsx" or ".csv" or ".tsv")
        {
            return "emerald";
        }
        if (ext is ".doc" or ".docx" || (!string.IsNullOrEmpty(ext) && SnippetExtensions.Contains(ext)))
        {
            return "cobalt";
        }
        return "violet";
    }

    public static string? TryReadSafeTextSnippet(string fullPath, string? extension)
    {
        if (string.IsNullOrEmpty(extension) || !SnippetExtensions.Contains(extension) || !IsSafeLocalPath(fullPath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length <= 0)
            {
                return null;
            }

            var toRead = (int)Math.Min(stream.Length, 4096);
            var buffer = new byte[toRead];
            var read = stream.Read(buffer, 0, toRead);
            if (read <= 0)
            {
                return null;
            }

            var span = buffer.AsSpan(0, read);
            if (span.IndexOf((byte)0) >= 0)
            {
                return null;
            }

            if (span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            {
                span = span[3..];
            }

            // Trim trailing UTF-8 continuation bytes in case the 4 KiB cap cut a multi-byte rune.
            while (!span.IsEmpty && (span[^1] & 0b1100_0000) == 0b1000_0000)
            {
                span = span[..^1];
            }
            if (!span.IsEmpty && (span[^1] & 0b1100_0000) == 0b1100_0000)
            {
                span = span[..^1];
            }

            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            var text = encoding.GetString(span);
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                var normalized = string.Join(' ', trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                return normalized.Length <= 44 ? normalized : string.Concat(normalized.AsSpan(0, 43), "…");
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static CardDeckFedFileRequest? TryInspectDroppedPath(string? rawPath, CardDeckIconStore? iconStore = null)
    {
        if (!IsSafeLocalPath(rawPath))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(rawPath!);
        var isDirectory = Directory.Exists(fullPath);
        var isFile = !isDirectory && File.Exists(fullPath);
        if (!isDirectory && !isFile)
        {
            return null;
        }

        var displayName = isDirectory
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(fullPath))
            : Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = fullPath;
        }

        var extension = isDirectory ? string.Empty : Path.GetExtension(fullPath).ToLowerInvariant();
        var isImage = !isDirectory && IsImageExtension(extension);

        var badge = isDirectory
            ? "DIR"
            : extension == ".fgopetpack"
                ? "PACK"
                : extension.Length > 1
                    ? extension[1..].ToUpperInvariant() is { Length: > 5 } trimmed ? trimmed[..5] : extension[1..].ToUpperInvariant()
                    : "FILE";

        var sizeMeta = isDirectory ? "本地目录" : TryReadSizeLabel(fullPath);
        var previewNote = !isDirectory && !isImage ? TryReadSafeTextSnippet(fullPath, extension) : null;
        var accentToken = ResolveAccentToken(isDirectory, extension);

        var pngDataUrl = TryExtractPathVisualDataUrl(fullPath, isDirectory, isImage);
        var iconAssetId = iconStore is not null && pngDataUrl is not null
            ? iconStore.RegisterPngDataUrl(pngDataUrl)
            : null;

        return new CardDeckFedFileRequest(
            FullPath: fullPath,
            IsDirectory: isDirectory,
            DisplayName: displayName,
            ExtensionBadge: badge,
            SizeMeta: sizeMeta,
            PreviewNote: previewNote,
            AccentToken: accentToken,
            IconAssetId: iconAssetId,
            IsImage: isImage);
    }

    public static string? TryExtractPathVisualDataUrl(string fullPath, bool isDirectory, bool isImage)
    {
        if (!IsSafeLocalPath(fullPath))
        {
            return null;
        }

        if (!isDirectory && isImage)
        {
            var thumbnail = TryCreateImageThumbnailDataUrl(fullPath);
            if (thumbnail is not null)
            {
                return thumbnail;
            }
        }

        return TryExtractShellImageFactoryIconDataUrl(fullPath)
            ?? TryExtractShGetFileInfoIconDataUrl(fullPath);
    }

    public static string? TryExtractWindowIconDataUrl(IntPtr hwnd, string? executablePath)
    {
        if (IsSafeLocalPath(executablePath) && File.Exists(executablePath))
        {
            var exeIcon = TryExtractPathVisualDataUrl(executablePath!, isDirectory: false, isImage: false);
            if (exeIcon is not null)
            {
                return exeIcon;
            }
        }

        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        // Icon handles returned by WM_GETICON / GetClassLongPtr belong to the target window and must NOT be destroyed.
        var iconHandle = QueryWindowIconHandle(hwnd, 1)
            ?? QueryWindowIconHandle(hwnd, 2)
            ?? GetWindowClassIconHandle(hwnd);

        if (iconHandle is not { } valid || valid == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(valid, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return EncodeBitmapSourceToPngDataUrl(source);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string TryReadSizeLabel(string fullPath)
    {
        try
        {
            return FormatFileSize(new FileInfo(fullPath).Length);
        }
        catch (Exception)
        {
            return "本地文件";
        }
    }

    private static string? TryCreateImageThumbnailDataUrl(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxThumbnailBytes)
            {
                return null;
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = ThumbnailDecodeWidth;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return EncodeBitmapSourceToPngDataUrl(bitmap);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? TryExtractShellImageFactoryIconDataUrl(string fullPath)
    {
        IShellItemImageFactory? factory = null;
        var hBitmap = IntPtr.Zero;
        try
        {
            var hr = NativeMethods.SHCreateItemFromParsingName(
                fullPath,
                IntPtr.Zero,
                ShellItemImageFactoryIid,
                out factory);
            if (hr != 0 || factory is null)
            {
                return null;
            }

            hr = factory.GetImage(
                new NativeMethods.NativeSize(ShellIconSizePx, ShellIconSizePx),
                NativeMethods.ShellItemImageFlags.IconOnly | NativeMethods.ShellItemImageFlags.BiggerSizeOk,
                out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            var source = CreateAlphaPreservingBitmapSource(hBitmap);
            return source is null ? null : EncodeBitmapSourceToPngDataUrl(source);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(hBitmap);
            }
            if (factory is not null && Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    private static string? TryExtractShGetFileInfoIconDataUrl(string fullPath)
    {
        var info = new NativeMethods.ShFileInfo();
        try
        {
            var result = NativeMethods.SHGetFileInfo(
                fullPath,
                0,
                ref info,
                (uint)Marshal.SizeOf<NativeMethods.ShFileInfo>(),
                ShgfiIcon | ShgfiLargeIcon);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return EncodeBitmapSourceToPngDataUrl(source);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (info.hIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(info.hIcon);
            }
        }
    }

    private static BitmapSource? CreateAlphaPreservingBitmapSource(IntPtr hBitmap)
    {
        if (NativeMethods.GetObject(hBitmap, Marshal.SizeOf<NativeMethods.NativeBitmap>(), out var bmp) == 0
            || bmp.bmWidth <= 0 || bmp.bmHeight <= 0
            || bmp.bmWidth > 1024 || bmp.bmHeight > 1024)
        {
            return null;
        }

        var stride = bmp.bmWidth * 4;
        var pixels = new byte[stride * bmp.bmHeight];
        var bmi = new NativeMethods.BitmapInfo
        {
            bmiHeader = new NativeMethods.BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                biWidth = bmp.bmWidth,
                biHeight = -bmp.bmHeight,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            },
        };

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var copied = NativeMethods.GetDIBits(screenDc, hBitmap, 0, (uint)bmp.bmHeight, pixels, ref bmi, 0);
            if (copied == 0)
            {
                return null;
            }
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        var source = BitmapSource.Create(
            bmp.bmWidth,
            bmp.bmHeight,
            96,
            96,
            hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32,
            null,
            pixels,
            stride);
        source.Freeze();
        return source;
    }

    private static string EncodeBitmapSourceToPngDataUrl(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var output = new MemoryStream();
        encoder.Save(output);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }

    /// <summary>
    /// Checks Win32 clipboard format metadata for an image without opening or reading any pixel data.
    /// </summary>
    public static bool HasClipboardImageFormat() =>
        NativeMethods.IsClipboardFormatAvailable(CfDib)
        || NativeMethods.IsClipboardFormatAvailable(CfDibV5)
        || NativeMethods.IsClipboardFormatAvailable(CfBitmap);

    public static bool TryEncodeBitmapSourcePngAndThumbnail(
        BitmapSource? source,
        out byte[] fullPngBytes,
        out string? thumbDataUrl,
        out int width,
        out int height)
    {
        fullPngBytes = [];
        thumbDataUrl = null;
        width = 0;
        height = 0;

        if (source is null) return false;
        width = source.PixelWidth;
        height = source.PixelHeight;
        if (width <= 0
            || height <= 0
            || width > MaxCapturedImageDimension
            || height > MaxCapturedImageDimension
            || (long)width * height > MaxCapturedImagePixels)
        {
            return false;
        }

        try
        {
            var fullEncoder = new PngBitmapEncoder();
            fullEncoder.Frames.Add(BitmapFrame.Create(source));
            using var fullStream = new MemoryStream();
            fullEncoder.Save(fullStream);
            if (fullStream.Length is <= 0 or > MaxCapturedImageBytes)
            {
                return false;
            }
            fullPngBytes = fullStream.ToArray();

            BitmapSource thumbSource = source;
            var maxEdge = Math.Max(width, height);
            if (maxEdge > 256)
            {
                var scale = 256.0 / maxEdge;
                var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                transformed.Freeze();
                thumbSource = transformed;
            }
            thumbDataUrl = EncodeBitmapSourceToPngDataUrl(thumbSource);
            return true;
        }
        catch (Exception)
        {
            fullPngBytes = [];
            thumbDataUrl = null;
            return false;
        }
    }

    public static CardDeckFedImageBytesRequest? TryReadClipboardImage(CardDeckIconStore? iconStore)
    {
        if (!HasClipboardImageFormat()) return null;

        try
        {
            if (!Clipboard.ContainsImage()) return null;
            var image = Clipboard.GetImage();
            if (!TryEncodeBitmapSourcePngAndThumbnail(image, out var fullPng, out var thumbDataUrl, out var w, out var h))
            {
                return null;
            }

            var iconId = thumbDataUrl is not null ? iconStore?.RegisterPngDataUrl(thumbDataUrl) : null;
            return new CardDeckFedImageBytesRequest(
                "剪贴板截图",
                fullPng,
                w,
                h,
                iconId,
                "cobalt",
                "CLIP");
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static CardDeckFedImageBytesRequest? TryCaptureScreenRegion(
        int leftPx,
        int topPx,
        int widthPx,
        int heightPx,
        CardDeckIconStore? iconStore)
    {
        if (widthPx < 16
            || heightPx < 16
            || widthPx > MaxCapturedImageDimension
            || heightPx > MaxCapturedImageDimension
            || (long)widthPx * heightPx > MaxCapturedImagePixels)
        {
            return null;
        }

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;

        var memDc = IntPtr.Zero;
        var hBitmap = IntPtr.Zero;
        var oldObj = IntPtr.Zero;
        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;

            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, widthPx, heightPx);
            if (hBitmap == IntPtr.Zero) return null;

            oldObj = NativeMethods.SelectObject(memDc, hBitmap);
            if (!NativeMethods.BitBlt(memDc, 0, 0, widthPx, heightPx, screenDc, leftPx, topPx, Srccopy))
            {
                return null;
            }

            NativeMethods.SelectObject(memDc, oldObj);
            oldObj = IntPtr.Zero;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            if (!TryEncodeBitmapSourcePngAndThumbnail(source, out var fullPng, out var thumbDataUrl, out var w, out var h))
            {
                return null;
            }

            var iconId = thumbDataUrl is not null ? iconStore?.RegisterPngDataUrl(thumbDataUrl) : null;
            return new CardDeckFedImageBytesRequest(
                "框选截图",
                fullPng,
                w,
                h,
                iconId,
                "emerald",
                "SNAP");
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static IntPtr? QueryWindowIconHandle(IntPtr hwnd, int iconKind)
    {
        var sent = NativeMethods.SendMessageTimeout(
            hwnd,
            WmGetIcon,
            new IntPtr(iconKind),
            IntPtr.Zero,
            SmtoAbortIfHung,
            120,
            out var result);
        return sent != IntPtr.Zero && result != IntPtr.Zero ? result : null;
    }

    private static IntPtr? GetWindowClassIconHandle(IntPtr hwnd)
    {
        var result = IntPtr.Size == 8
            ? NativeMethods.GetClassLongPtr64(hwnd, GclpHIcon)
            : new IntPtr(NativeMethods.GetClassLong32(hwnd, GclpHIcon));
        return result != IntPtr.Zero ? result : null;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeMethods.NativeSize size, NativeMethods.ShellItemImageFlags flags, out IntPtr phbm);
    }

    private static class NativeMethods
    {
        [Flags]
        internal enum ShellItemImageFlags
        {
            BiggerSizeOk = 0x01,
            IconOnly = 0x04,
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeSize
        {
            public int cx;
            public int cy;

            public NativeSize(int cx, int cy)
            {
                this.cx = cx;
                this.cy = cy;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct ShFileInfo
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeBitmap
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public ushort bmPlanes;
            public ushort bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfoHeader
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfo
        {
            public BitmapInfoHeader bmiHeader;
            public uint bmiColors;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        internal static extern int SHCreateItemFromParsingName(
            string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SHGetFileInfo(
            string pszPath,
            uint dwFileAttributes,
            ref ShFileInfo psfi,
            uint cbFileInfo,
            uint uFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        internal static extern int GetObject(IntPtr h, int c, out NativeBitmap pv);

        [DllImport("gdi32.dll")]
        internal static extern int GetDIBits(
            IntPtr hdc,
            IntPtr hbm,
            uint start,
            uint cLines,
            [Out] byte[] lpvBits,
            ref BitmapInfo lpbmi,
            uint usage);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool BitBlt(
            IntPtr hdcDest,
            int nXDest,
            int nYDest,
            int nWidth,
            int nHeight,
            IntPtr hdcSrc,
            int nXSrc,
            int nYSrc,
            int dwRop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
        internal static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLongW")]
        internal static extern uint GetClassLong32(IntPtr hWnd, int nIndex);
    }
}
