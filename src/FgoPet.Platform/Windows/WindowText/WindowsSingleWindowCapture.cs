using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FgoPet.Platform.WindowText;

namespace FgoPet.Platform.Windows.WindowText;

internal static class WindowsSingleWindowCapture
{
    private const int MaxSourcePixels = 16_777_216;
    private const int MaxOutputEdge = 1024;
    private const uint RenderFullContent = 2;

    internal static (WindowTextReadStatus Status, byte[]? Png) Capture(nint window, CancellationToken token)
    {
        if (IsCaptureProtected(window)) return (WindowTextReadStatus.PermissionDenied, null);
        if (IsIconic(window) || !GetWindowRect(window, out var bounds))
            return (WindowTextReadStatus.CaptureFailed, null);
        long width = (long)bounds.Right - bounds.Left, height = (long)bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || width * height > MaxSourcePixels)
            return (WindowTextReadStatus.CaptureFailed, null);

        var dc = CreateCompatibleDC(0);
        if (dc == 0) return (WindowTextReadStatus.CaptureFailed, null);
        nint bitmap = 0, original = 0;
        try
        {
            var info = new BitmapInfo
            {
                Size = 40, Width = (int)width, Height = -(int)height, Planes = 1, BitCount = 32,
            };
            bitmap = CreateDIBSection(dc, ref info, 0, out var bits, 0, 0);
            if (bitmap == 0 || bits == 0) return (WindowTextReadStatus.CaptureFailed, null);
            original = SelectObject(dc, bitmap);
            if (original == 0 || original == -1) return (WindowTextReadStatus.CaptureFailed, null);

            var pixels = new byte[checked((int)(width * height * 4))];
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            token.ThrowIfCancellationRequested();
            if (!PrintWindow(window, dc, RenderFullContent))
                return (Marshal.GetLastWin32Error() == 5 ? WindowTextReadStatus.PermissionDenied : WindowTextReadStatus.CaptureFailed, null);
            token.ThrowIfCancellationRequested();
            if (IsCaptureProtected(window)) return (WindowTextReadStatus.PermissionDenied, null);
            if (!GetWindowRect(window, out var after) || !bounds.Equals(after))
                return (WindowTextReadStatus.CaptureFailed, null);

            GdiFlush();
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            if (!HasVisibleContent(pixels)) return (WindowTextReadStatus.CaptureFailed, null);
            BitmapSource source = BitmapSource.Create((int)width, (int)height, 96, 96,
                PixelFormats.Bgr32, null, pixels, checked((int)width * 4));
            var scale = (double)MaxOutputEdge / Math.Max(width, height);
            if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            token.ThrowIfCancellationRequested();
            return (WindowTextReadStatus.Visual, stream.ToArray());
        }
        finally
        {
            if (original != 0 && original != -1) SelectObject(dc, original);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    private static bool HasVisibleContent(byte[] pixels)
    {
        for (var i = 4; i < pixels.Length; i += 4)
            if (pixels[i] != pixels[0] || pixels[i + 1] != pixels[1] || pixels[i + 2] != pixels[2]) return true;
        return false;
    }

    private static bool IsCaptureProtected(nint window) =>
        GetWindowDisplayAffinity(window, out var affinity) ? affinity != 0 : Marshal.GetLastWin32Error() == 5;

    [StructLayout(LayoutKind.Sequential)]
    private record struct WindowRect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out WindowRect bounds);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage,
        out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
