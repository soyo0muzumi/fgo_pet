using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FgoPet.Core.Dialogue;
using Microsoft.Win32.SafeHandles;

namespace FgoPet.App.Dialogue;

internal static class SelectedFileReader
{
    private const int MaxBytes = 16 * 1024;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private static readonly char[] InvalidPathComponentChars = Path.GetInvalidFileNameChars().Where(c => c != '\\').ToArray();
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".rst", ".adoc", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".toml",
        ".cs", ".csproj", ".py", ".js", ".jsx", ".ts", ".tsx", ".html", ".css", ".sql", ".rs", ".go",
        ".java", ".kt", ".c", ".cpp", ".h", ".hpp", ".swift", ".rb", ".sh", ".ps1",
    };

    internal static (SelectedFileContent? Content, string? ErrorCode) Read(string path, CancellationToken token)
    {
        var parents = new List<SafeFileHandle>();
        try
        {
            token.ThrowIfCancellationRequested();
            if (!IsLocalPath(path)) return (null, "FILE_PATH_DENIED");
            var name = Path.GetFileName(path);
            if (name.Length > 160 || !TextExtensions.Contains(Path.GetExtension(name)))
                return (null, "FILE_TYPE_UNSUPPORTED");
            var ancestors = new Stack<string>();
            for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
                ancestors.Push(parent);
            foreach (var parent in ancestors)
            {
                token.ThrowIfCancellationRequested();
                // Do not allow moving or replacing an ancestor during this read.
                var handle = Open(parent, 0, FileShare.ReadWrite, OpenReparsePoint | BackupSemantics);
                parents.Add(handle);
                if (!ReadAttributes(handle, out var attributes) || !attributes.HasFlag(FileAttributes.Directory))
                    return (null, "FILE_PATH_DENIED");
            }

            using var target = Open(path, 0x80000000, FileShare.Read, OpenReparsePoint);
            if (target.IsInvalid)
                return (null, Marshal.GetLastWin32Error() == 5 ? "FILE_PERMISSION_DENIED" : "FILE_READ_FAILED");
            if (parents.Any(handle => !ReadAttributes(handle, out _))
                || !ReadAttributes(target, out var targetAttributes)
                || (targetAttributes & (FileAttributes.Directory | FileAttributes.Device)) != 0
                || GetFileType(target) != 1)
                return (null, "FILE_PATH_DENIED");

            using var file = new FileStream(target, FileAccess.Read);
            var length = file.Length;
            if (length == 0) return (null, "FILE_EMPTY");
            if (length > MaxBytes) return (null, "FILE_TOO_LARGE");
            var bytes = new byte[(int)length];
            token.ThrowIfCancellationRequested();
            file.ReadExactly(bytes);
            token.ThrowIfCancellationRequested();
            var text = Decode(bytes);
            if (text.Any(character => char.IsControl(character) && character is not ('\t' or '\n' or '\r')))
                return (null, "FILE_TYPE_UNSUPPORTED");
            if (string.IsNullOrWhiteSpace(text)) return (null, "FILE_EMPTY");
            if (text.Length > SelectedFileContent.MaxTextChars) return (null, "FILE_TOO_LARGE");
            return (new(name, text), null);
        }
        catch (DecoderFallbackException) { return (null, "FILE_ENCODING_UNSUPPORTED"); }
        catch (UnauthorizedAccessException) { return (null, "FILE_PERMISSION_DENIED"); }
        catch (Exception exception) when (exception is IOException or ArgumentException or NotSupportedException)
        { return (null, "FILE_READ_FAILED"); }
        finally { foreach (var handle in parents) handle.Dispose(); }
    }

    private static bool IsLocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length is < 4 or > 1024 || path.Any(char.IsControl)
            || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
            || path.AsSpan(3).IndexOfAny(InvalidPathComponentChars) >= 0)
            return false;
        foreach (var part in path[3..].Split('\\'))
        {
            if (part.Length == 0 || part != part.TrimEnd(' ', '.') || IsDeviceName(part)) return false;
        }
        return new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;
    }

    private static bool IsDeviceName(string segment)
    {
        var stem = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || stem.Length == 4 && "123456789¹²³".Contains(stem[3])
                && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal));
    }

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe })) return new UnicodeEncoding(false, false, true).GetString(bytes[2..]);
        if (bytes.StartsWith(new byte[] { 0xfe, 0xff })) return new UnicodeEncoding(true, false, true).GetString(bytes[2..]);
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static bool ReadAttributes(SafeFileHandle handle, out FileAttributes attributes)
    {
        attributes = default;
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)) return false;
        attributes = (FileAttributes)info.Attributes;
        return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | RecallOnDataAccess)) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle Open(string path, uint access, FileShare share, nint security,
        uint disposition, uint flags, nint template);
    private static SafeFileHandle Open(string path, uint access, FileShare share, uint flags) =>
        Open(path, access, share, 0, 3, flags, 0);

    [DllImport("kernel32.dll")] private static extern uint GetFileType(SafeFileHandle handle);
    [DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
}
