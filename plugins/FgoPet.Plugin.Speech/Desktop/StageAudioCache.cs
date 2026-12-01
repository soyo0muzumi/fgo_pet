using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using FgoPet.Core.Speech;
using Microsoft.Win32.SafeHandles;

namespace FgoPet.App.Speech;

/// <summary>Opens validated stage audio without following a pathname again during playback or cleanup.</summary>
public sealed class StageAudioCache
{
    private const int MaxFileBytes = 32 * 1024 * 1024;
    private const int MaxInlineBytes = 4 * 1024 * 1024;
    private readonly string directory;

    public StageAudioCache(string stageRoot)
    {
        if (!Path.IsPathFullyQualified(stageRoot)) throw new ArgumentException("Absolute stage root required.", nameof(stageRoot));
        directory = Path.GetFullPath(Path.Combine(stageRoot, "runtime", "tts-cache"));
    }

    public StageCachedAudio? Open(SpeechAudioSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.SpeechId is not { Length: > 0 and <= 128 } ||
            !spec.SpeechId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
            spec.Format is not ("wav" or "pcm_s16le_24k") ||
            (spec.FilePath is null) == (spec.AudioBase64 is null))
            return null;
        try
        {
            return spec.FilePath is { } path ? OpenFile(path, spec.Format) : OpenInline(spec);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    private StageCachedAudio? OpenFile(string path, string format)
    {
        if (path.Length is < 4 or > 1024 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] is not ('/' or '\\') || path.AsSpan(2).Contains(':') ||
            path.Any(char.IsControl) ||
            path[3..].Split(new[] { '/', '\\' }, StringSplitOptions.None)
                .Any(segment => segment.Length == 0 || segment[^1] is '.' or ' ' || ReservedName(segment)))
            return null;
        var full = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(directory, full);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(full), format == "wav" ? ".wav" : ".pcm", StringComparison.OrdinalIgnoreCase))
            return null;
        full = Path.Combine(directory, relative);

        var ancestors = new Stack<string>();
        for (var parent = Path.GetDirectoryName(full); parent is not null; parent = Path.GetDirectoryName(parent))
            ancestors.Push(parent);
        var pins = new List<SafeFileHandle>();
        FileStream? stream = null;
        try
        {
            foreach (var ancestor in ancestors)
            {
                var pin = OpenHandle(ancestor, 0, 3, out var info);
                pins.Add(pin);
                if ((info.Attributes & FileAttributes.Directory) == 0) return null;
            }
            const uint readAndDelete = 0x80010000;
            var handle = OpenHandle(full, readAndDelete, 1, out var file);
            if ((file.Attributes & FileAttributes.Directory) != 0 || file.Links != 1 ||
                file.SizeHigh != 0 || file.SizeLow is 0 or > MaxFileBytes)
            {
                handle.Dispose();
                return null;
            }
            try { stream = new FileStream(handle, FileAccess.Read); }
            catch { handle.Dispose(); throw; }
            var bytes = new byte[file.SizeLow];
            stream.ReadExactly(bytes);
            var wav = ValidateWav(bytes, format);
            if (wav is null) return null;
            // The validated handle denies delete/rename and concurrent writes until playback releases it.
            var audio = new StageCachedAudio(wav, stream);
            stream = null;
            return audio;
        }
        finally
        {
            stream?.Dispose();
            foreach (var pin in pins) pin.Dispose();
        }
    }

    private static bool ReservedName(string segment)
    {
        var name = segment.Split('.', 2)[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
                                name.StartsWith("LPT", StringComparison.Ordinal)) &&
            (char.IsAsciiDigit(name[3]) || name[3] is '¹' or '²' or '³');
    }

    private static StageCachedAudio? OpenInline(SpeechAudioSpec spec)
    {
        var encoded = spec.AudioBase64!;
        if (encoded.Length > 4 * ((MaxInlineBytes + 2) / 3)) return null;
        var bytes = Convert.FromBase64String(encoded);
        if (bytes.Length > MaxInlineBytes || ValidateWav(bytes, spec.Format) is not { } wav) return null;
        return new(wav, null);
    }

    private static byte[]? ValidateWav(byte[] bytes, string format)
    {
        if (format == "pcm_s16le_24k")
        {
            if (bytes.Length == 0 || bytes.Length % 2 != 0) return null;
            var wrapped = new byte[checked(bytes.Length + 44)];
            "RIFF"u8.CopyTo(wrapped);
            BinaryPrimitives.WriteInt32LittleEndian(wrapped.AsSpan(4), wrapped.Length - 8);
            "WAVEfmt "u8.CopyTo(wrapped.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(wrapped.AsSpan(16), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wrapped.AsSpan(20), 1);
            BinaryPrimitives.WriteInt16LittleEndian(wrapped.AsSpan(22), 1);
            BinaryPrimitives.WriteInt32LittleEndian(wrapped.AsSpan(24), 24000);
            BinaryPrimitives.WriteInt32LittleEndian(wrapped.AsSpan(28), 48000);
            BinaryPrimitives.WriteInt16LittleEndian(wrapped.AsSpan(32), 2);
            BinaryPrimitives.WriteInt16LittleEndian(wrapped.AsSpan(34), 16);
            "data"u8.CopyTo(wrapped.AsSpan(36));
            BinaryPrimitives.WriteInt32LittleEndian(wrapped.AsSpan(40), bytes.Length);
            bytes.CopyTo(wrapped.AsSpan(44));
            bytes = wrapped;
        }
        return WavSpeechEnvelope.Create(bytes, pcmOnly: true).IsSupported ? bytes : null;
    }

    private static SafeFileHandle OpenHandle(string path, uint access, uint share, out FileInformation information)
    {
        const uint openExisting = 3;
        const uint openReparsePointWithBackupSemantics = 0x02200000;
        var handle = CreateFileW(path, access, share, IntPtr.Zero, openExisting,
            openReparsePointWithBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out information) ||
            (information.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            handle.Dispose();
            throw new IOException("AUDIO_FORMAT_UNSUPPORTED");
        }
        return handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public FileAttributes Attributes;
        public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
}

public sealed class StageCachedAudio : IDisposable
{
    private readonly FileStream? input;
    private bool disposed;
    public byte[] WavBytes { get; }

    internal StageCachedAudio(byte[] wavBytes, FileStream? input) => (WavBytes, this.input) = (wavBytes, input);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (input is null) return;
        try
        {
            // Delete the file we opened even if its path is renamed after the handle is released.
            byte deleteFile = 1;
            _ = SetFileInformationByHandle(input.SafeFileHandle, 4, ref deleteFile, 1);
        }
        finally { input.Dispose(); }
    }

    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte info, uint size);
}
