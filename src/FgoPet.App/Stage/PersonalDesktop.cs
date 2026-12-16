using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FgoPet.App.Stage;

/// <summary>The personal apphost owns only its bridge. A shared Hermes outlives the desktop.</summary>
internal sealed class PersonalDesktop(ILogger<PersonalDesktop> logger)
{
    private readonly CancellationTokenSource stop = new();
    private Task? supervisor;
    private readonly Guid session = Guid.NewGuid();

    private static bool Portable(string? name) =>
        string.Equals(name, "Mash-Portable.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool IsEntry(string? name) =>
        Portable(name) || string.Equals(name, "Mash.exe", StringComparison.OrdinalIgnoreCase);

    private static readonly string? EntryName = Path.GetFileName(Environment.ProcessPath);
    internal static bool Enabled { get; } = IsEntry(EntryName);

    internal static string StateRoot(string? name, string app, string local, string? configured)
    {
        var root = configured ?? (Portable(name) ? Path.Combine(app, "Data") : Path.Combine(local, "MashDesktop"));
        if (!Path.IsPathFullyQualified(root) || Path.GetPathRoot(root)?.Length != 3)
            throw new ArgumentException("请选择本机的绝对存档路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    internal static void Configure()
    {
        var configured = Environment.GetEnvironmentVariable("MASH_DESKTOP_STATE");
        var root = StateRoot(EntryName, AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), configured);
        if (Portable(EntryName) && configured is null)
        {
            // Never silently switch to the installed profile on an unwritable drive.
            var folder = Directory.CreateDirectory(root);
            for (var parent = folder; parent is not null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("便携存档不支持链接目录。");
        }
        Environment.SetEnvironmentVariable("FGO_PET_STATE_ROOT", root);
        Environment.SetEnvironmentVariable("FGO_PET_STAGE_ROOT", root);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(root, "webview"));
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
        Environment.SetEnvironmentVariable("FGO_PET_PIPE_SUFFIX", "MashDesktop-" + Convert.ToHexString(hash)[..16]);
    }

    internal static System.Drawing.Point? RestorePoint(string root, IEnumerable<System.Drawing.Rectangle> screens)
    {
        var file = Path.Combine(root, "pet-position.json");
        try
        {
            if (new FileInfo(file).Length <= 128 &&
                JsonSerializer.Deserialize<int[]>(File.ReadAllText(file)) is [var x, var y] &&
                screens.Any(area => area.Contains(x, y)))
                return new(x, y);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    internal static bool SavePoint(string root, System.Drawing.Point point)
    {
        var file = Path.Combine(root, "pet-position.json");
        var temporary = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new[] { point.X, point.Y }));
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    internal void Start(string root) => supervisor = Task.Run(() => Supervise(root, stop.Token));

    internal async Task StopAsync()
    {
        stop.Cancel();
        if (supervisor is not null) await supervisor;
        stop.Dispose();
    }

    private static string Home() =>
        Environment.GetEnvironmentVariable("MASH_HERMES_ROOT") ??
        Environment.GetEnvironmentVariable("HERMES_HOME", EnvironmentVariableTarget.User) ??
        Environment.GetEnvironmentVariable("HERMES_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".hermes");

    private static IEnumerable<string> Interpreters(string home)
    {
        if (Environment.GetEnvironmentVariable("MASH_HERMES_PYTHON") is { } python)
        {
            if (Path.IsPathFullyQualified(python) && Path.GetPathRoot(python)?.Length == 3 && File.Exists(python))
                yield return python;
            yield break;
        }
        var installs = Path.Combine(home, "installs");
        if (!Directory.Exists(installs)) yield break;
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var candidates = Directory.EnumerateDirectories(installs, "*", options)
            .Select(path => Path.Combine(path, "environments")).Where(Directory.Exists)
            .SelectMany(path => Directory.EnumerateDirectories(path, "*", options))
            .Select(path => Path.Combine(path, "venv", "Scripts", "python.exe")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc);
        foreach (var candidate in candidates) yield return candidate;
    }

    internal static ProcessStartInfo AdapterStart(string python, string home, string root)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "adapters", "hermes-mash", "src");
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = source,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        var profile = Path.Combine(home, "profiles", "mash");
        start.Environment.Clear();
        foreach (var key in new[] { "SystemRoot", "WINDIR", "PATH", "PATHEXT", "TEMP", "TMP", "USERPROFILE",
                     "LOCALAPPDATA", "APPDATA", "PROGRAMDATA", "SYSTEMDRIVE" })
            if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
        start.Environment["HERMES_HOME"] = start.Environment["HERMES_DATA_DIR"] = profile;
        start.Environment["MASH_DESKTOP_STATE"] = start.Environment["FGO_PET_STAGE_ROOT"] = root;
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("import sys,runpy;sys.path.insert(0,sys.argv[1]);runpy.run_module('hermes_mash.personal',run_name='__main__')");
        start.ArgumentList.Add(source);
        return start;
    }

    private void Report(string phase, string code) =>
        logger.LogInformation("Mash {Session} {Phase} {Code}", session, phase, code);

    private void OnEvent(object sender, DataReceivedEventArgs args)
    {
        if (args.Data is not { Length: > 1 and <= 512 } line || line[0] != '{') return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var data = doc.RootElement;
            if (data.TryGetProperty("stage", out var stage) && stage.ValueKind == JsonValueKind.String &&
                stage.GetString() is "stage.handshake" or "stage.connection" or "personal.bridge" &&
                data.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String &&
                result.GetString() is "accepted" or "closed" or "retry" or "offline")
                Report(stage.GetString()!, result.GetString()!);
        }
        catch (JsonException) { }
    }

    private async Task<int> RunBridge(ProcessStartInfo info, CancellationToken token)
    {
        using var child = new Process { StartInfo = info };
        child.ErrorDataReceived += OnEvent;
        if (!child.Start()) return 1;
        child.BeginErrorReadLine();
        child.BeginOutputReadLine();
        try { await child.WaitForExitAsync(token); }
        finally
        {
            child.StandardInput.Close();
            if (!child.HasExited && !child.WaitForExit(2500))
                child.Kill(entireProcessTree: true);
        }
        return child.ExitCode;
    }

    private async Task Supervise(string root, CancellationToken token)
    {
        var delay = 2;
        var requestedStart = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var home = Home();
                    if (Path.IsPathFullyQualified(home) && Path.GetPathRoot(home)?.Length == 3 &&
                        File.Exists(Path.Combine(home, "profiles", "mash", ".env")))
                    {
                        foreach (var python in Interpreters(home))
                        {
                            token.ThrowIfCancellationRequested();
                            Report("dispatch", "BRIDGE_START");
                            int status;
                            try { status = await RunBridge(AdapterStart(python, home, root), token); }
                            catch (Win32Exception)
                            {
                                Report("dispatch", "PYTHON_UNAVAILABLE");
                                continue;
                            }
                            token.ThrowIfCancellationRequested();
                            Report("exit", status == 12 ? "GATEWAY_OFFLINE" : status == 11 ? "PROFILE_UNAVAILABLE" : "BRIDGE_EXIT");
                            if (status == 12 && !requestedStart &&
                                Environment.GetEnvironmentVariable("MASH_START_GATEWAY") == "1")
                            {
                                requestedStart = true;
                                var executable = Path.Combine(home, "bin", "hermes.exe");
                                if (File.Exists(executable))
                                {
                                    var gateway = new ProcessStartInfo(executable) { UseShellExecute = false,
                                        CreateNoWindow = true, WorkingDirectory = home, ArgumentList = { "gateway", "run" } };
                                    gateway.Environment["HERMES_HOME"] = home;
                                    gateway.Environment.Remove("HERMES_PROFILE");
                                    gateway.Environment.Remove("HERMES_DATA_DIR");
                                    gateway.Environment.Remove("MASH_DESKTOP_STATE");
                                    gateway.Environment.Remove("FGO_PET_STAGE_ROOT");
                                    gateway.Environment.Remove("FGO_PET_STATE_ROOT");
                                    using var process = Process.Start(gateway);
                                    Report("gateway", "START_REQUESTED");
                                }
                            }
                            if (status is 0 or 11 or 12) break;
                        }
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception
                    or ArgumentException or InvalidOperationException)
                {
                    Report("dispatch", "BRIDGE_UNAVAILABLE");
                }
                await Task.Delay(TimeSpan.FromSeconds(delay), token);
                delay = Math.Min(30, delay * 2);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { Report("shutdown", "SUPERVISOR_STOPPED"); }
    }
}
