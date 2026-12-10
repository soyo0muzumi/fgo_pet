using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace FgoPet.App.Stage;

internal sealed class BundledHermesRuntime(ILogger<BundledHermesRuntime> log)
{
    private const string DesktopSettingsLink = "hermes://open/settings?tab=providers&pview=accounts";
    private static readonly string[] DesktopEnvironment =
    [
        "SystemRoot", "WINDIR", "PATH", "PATHEXT", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA",
        "USERNAME", "USERDOMAIN", "PROGRAMDATA", "NUMBER_OF_PROCESSORS", "COMSPEC", "ProgramFiles",
        "ProgramFiles(x86)", "PROCESSOR_ARCHITECTURE", "SystemDrive", "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY",
    ];

    private readonly List<Process> children = [];
    private readonly SemaphoreSlim settingsGate = new(1, 1);
    private readonly string runtime = Path.Combine(AppContext.BaseDirectory, "runtime", "hermes");
    private CancellationTokenSource settingsLifetime = new();
    private FileStream? ownership;
    private Uri? dashboardUrl;
    private string? dashboardSessionToken;
    private Process? settingsServer;
    private Task? settingsServerReady;
    private string? settingsServerMode;
    private Process? desktop;

    private bool Available =>
        File.Exists(Path.Combine(runtime, "python", "python.exe")) &&
        File.Exists(Path.Combine(runtime, "mash_bundle_bootstrap.py")) &&
        File.Exists(Path.Combine(runtime, "config.yaml.template"));
    internal bool Managed => ownership is not null;

    internal async Task StartAsync(string storageRoot, string stageRoot, CancellationToken token)
    {
        if (!Available || ownership is not null) return;
        if (settingsLifetime.IsCancellationRequested)
        {
            settingsLifetime.Dispose();
            settingsLifetime = new CancellationTokenSource();
        }
        var home = Path.Combine(storageRoot, "hermes");
        try
        {
            Directory.CreateDirectory(home);
            ownership = new FileStream(Path.Combine(home, ".mash-bundle.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var config = Path.Combine(home, "config.yaml");
            if (!File.Exists(config)) File.Copy(Path.Combine(runtime, "config.yaml.template"), config);
            var port = FreePort();
            int dashboardPort;
            do { dashboardPort = FreePort(); } while (dashboardPort == port);
            dashboardUrl = new Uri($"http://127.0.0.1:{dashboardPort}/");
            dashboardSessionToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var bootstrap = Path.Combine(runtime, "mash_bundle_bootstrap.py");
            token.ThrowIfCancellationRequested();
            Start([bootstrap, "supervise"]);
            log.LogInformation("Stage backend {Phase} {Code}", "dispatch", "HERMES_BUNDLE_STARTED");

            Process Start(string[] arguments)
            {
                var options = StartInfo(home, arguments);
                options.Environment["FGO_PET_STAGE_ROOT"] = stageRoot;
                options.Environment["API_SERVER_HOST"] = "127.0.0.1";
                options.Environment["API_SERVER_PORT"] = port.ToString(CultureInfo.InvariantCulture);
                options.Environment["API_SERVER_KEY"] = key;
                options.Environment["MASH_BUNDLE_GATEWAY_PORT"] = port.ToString(CultureInfo.InvariantCulture);
                options.Environment["MASH_BUNDLE_GATEWAY_KEY"] = key;
                options.Environment["MASH_BUNDLE_SETTINGS_URL"] = dashboardUrl.AbsoluteUri;
                var process = StartTransient(options);
                children.Add(process);
                return process;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await StopAsync();
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or OperationCanceledException)
        {
            await StopAsync();
            log.LogWarning("Stage backend {Phase} {Code}", "dispatch", "HERMES_BUNDLE_UNAVAILABLE");
        }
    }

    internal async Task<bool> OpenSettingsAsync(string storageRoot, CancellationToken token)
    {
        if (!Managed) return false;
        await settingsGate.WaitAsync(token);
        try
        {
            if (!Managed || dashboardUrl is not { } endpoint || dashboardSessionToken is not { } session) return false;
            using var requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(token, settingsLifetime.Token);
            token = requestLifetime.Token;
            var home = Path.Combine(storageRoot, "hermes");
            var executable = FindDesktopExecutable();
            var dist = Path.Combine(runtime, "agent", "hermes_cli", "web_dist");
            var hasWebUi = File.Exists(Path.Combine(dist, "index.html"));
            // Both surfaces can use the owned dashboard server. Keep a headless route for packages
            // without browser assets and only open the browser if the Desktop launch was unavailable.
            if ((executable is not null || hasWebUi) &&
                await EnsureSettingsServerAsync(home, endpoint, session, dist, hasWebUi ? "dashboard" : "serve",
                    TimeSpan.FromSeconds(115), token))
            {
                if (executable is not null && await TryOpenDesktopAsync(executable, home, endpoint, session, token))
                    return true;
                if (hasWebUi)
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        using var browser = Process.Start(new ProcessStartInfo(endpoint.AbsoluteUri) { UseShellExecute = true });
                        log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_DASHBOARD_OPENED");
                        return true;
                    }
                    catch (Win32Exception) { }
                }
            }
            token.ThrowIfCancellationRequested();
            try
            {
                // A new console keeps the wizard independent of WPF and targets only the bundled home.
                var command = StartInfo(home, ["-m", "hermes_cli.main", "setup"], console: true);
                var console = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "conhost.exe"))
                {
                    WorkingDirectory = command.WorkingDirectory,
                    UseShellExecute = false,
                };
                console.ArgumentList.Add(command.FileName);
                foreach (var argument in command.ArgumentList) console.ArgumentList.Add(argument);
                console.Environment.Clear();
                foreach (var (key, value) in command.Environment) console.Environment[key] = value;
                var wizard = Process.Start(console);
                if (wizard is null) return false;
                children.Add(wizard);
                log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_SETUP_OPENED");
                return true;
            }
            catch (Win32Exception) { return false; }
        }
        finally
        {
            settingsGate.Release();
        }
    }

    private async Task<bool> EnsureSettingsServerAsync(string home, Uri endpoint, string session, string dist,
        string mode, TimeSpan timeout, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (settingsServer is not { HasExited: false } || settingsServerMode != mode)
            {
                if (settingsServer is { } oldServer)
                {
                    if (!oldServer.HasExited) oldServer.Kill(entireProcessTree: true);
                    await oldServer.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(2), token);
                    children.Remove(oldServer);
                    oldServer.Dispose();
                    settingsServer = null;
                }
                var port = endpoint.Port.ToString(CultureInfo.InvariantCulture);
                var options = StartInfo(home, ["-B", "-m", "hermes_cli.main", mode,
                    "--host", "127.0.0.1", "--port", port, "--no-open", "--isolated"]);
                options.Environment["HERMES_DASHBOARD_SESSION_TOKEN"] = session;
                options.Environment["HERMES_NONINTERACTIVE"] = "1";
                if (mode == "dashboard") options.Environment["HERMES_WEB_DIST"] = dist;
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                // Read the exact ready line from the owned process instead of probing the browser or profile API.
                var marker = mode == "serve" ? "HERMES_BACKEND_READY" : "HERMES_DASHBOARD_READY";
                settingsServer = StartTransient(options, line =>
                {
                    if (line == $"{marker} port={port}") ready.TrySetResult();
                });
                children.Add(settingsServer);
                settingsServerReady = ready.Task;
                settingsServerMode = mode;
            }
            if (!settingsServerReady!.IsCompletedSuccessfully)
                await Task.WhenAny(settingsServerReady, settingsServer.WaitForExitAsync(token)).WaitAsync(timeout, token);
            return settingsServerReady.IsCompletedSuccessfully && !settingsServer.HasExited;
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_SETTINGS_SERVER_UNAVAILABLE");
            return false;
        }
    }

    private async Task<bool> TryOpenDesktopAsync(string executable, string home, Uri endpoint, string session,
        CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var process = Process.Start(CreateDesktopStartInfo(executable, home, endpoint, session));
            if (process is null) return false;
            if (desktop is { HasExited: false } existing)
            {
                // Electron forwards the fixed settings link to the existing bundle-owned window.
                using (process)
                {
                    await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(2), token);
                    if (process.ExitCode == 0 && !existing.HasExited)
                    {
                        log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_DESKTOP_ACTIVATED");
                        return true;
                    }
                }
                return false;
            }
            desktop = process;
            children.Add(process);
            try
            {
                await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(2), token);
                return false;
            }
            catch (TimeoutException)
            {
                log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_DESKTOP_LAUNCHED");
                return true;
            }
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            log.LogInformation("Stage backend {Phase} {Code}", "settings", "HERMES_DESKTOP_UNAVAILABLE");
            return false;
        }
    }

    private static string? FindDesktopExecutable()
    {
        try
        {
            using var protocol = Registry.ClassesRoot.OpenSubKey("hermes");
            if (protocol?.GetValue("URL Protocol") is null) return null;
            using var command = protocol.OpenSubKey(@"shell\open\command");
            var executable = GetDesktopExecutable(command?.GetValue(null) as string);
            if (executable is null || !File.Exists(executable) ||
                !File.Exists(Path.Combine(Path.GetDirectoryName(executable)!, "resources", "app.asar")))
                return null;
            return string.Equals(FileVersionInfo.GetVersionInfo(executable).ProductName, "Hermes",
                StringComparison.OrdinalIgnoreCase) ? executable : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException
            or Win32Exception or ArgumentException)
        {
            return null;
        }
    }

    internal static string? GetDesktopExecutable(string? command)
    {
        var text = command.AsSpan().Trim();
        if (text.IsEmpty || text[0] != '"') return null;
        var closingQuote = text[1..].IndexOf('"') + 1;
        if (closingQuote <= 1 || closingQuote >= text.Length - 1 || !char.IsWhiteSpace(text[closingQuote + 1]))
            return null;
        var argument = text[(closingQuote + 1)..].Trim();
        if (!argument.SequenceEqual("\"%1\"") && !argument.SequenceEqual("%1")) return null;
        var path = text[1..closingQuote].ToString();
        return Path.IsPathFullyQualified(path) && Path.GetPathRoot(path) is { Length: 3 } &&
            string.Equals(Path.GetFileName(path), "Hermes.exe", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    internal static ProcessStartInfo CreateDesktopStartInfo(string executable, string home, Uri endpoint, string session)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttp || endpoint.Host != "127.0.0.1" ||
            endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            endpoint.UserInfo.Length != 0)
            throw new ArgumentException("Expected the bundle's loopback settings endpoint.", nameof(endpoint));

        var options = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
        };
        options.ArgumentList.Add(DesktopSettingsLink);
        options.Environment.Clear();
        foreach (var name in DesktopEnvironment)
            if (Environment.GetEnvironmentVariable(name) is { } value) options.Environment[name] = value;
        options.Environment.TryGetValue("NO_PROXY", out var noProxy);
        options.Environment["NO_PROXY"] = string.IsNullOrEmpty(noProxy) ? "127.0.0.1,localhost" : $"127.0.0.1,localhost,{noProxy}";
        options.Environment["HERMES_HOME"] = home;
        options.Environment["HERMES_NO_TELEMETRY"] = "1";
        options.Environment["HERMES_DESKTOP_USER_DATA_DIR"] = Path.Combine(home, "desktop-settings");
        options.Environment["HERMES_DESKTOP_SKIP_PROTOCOL_REGISTRATION"] = "1";
        options.Environment["HERMES_DESKTOP_IGNORE_EXISTING"] = "1";
        options.Environment["HERMES_DESKTOP_REMOTE_URL"] = endpoint.AbsoluteUri;
        options.Environment["HERMES_DESKTOP_REMOTE_TOKEN"] = session;
        return options;
    }

    private Process StartTransient(ProcessStartInfo options, Action<string>? stdoutLine = null)
    {
        options.RedirectStandardOutput = options.RedirectStandardError = true;
        var process = Process.Start(options) ?? throw new IOException("Bundled Hermes did not start.");
        if (stdoutLine is not null)
            process.OutputDataReceived += (_, args) => { if (args.Data is { } line) stdoutLine(line); };
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data is not { Length: > 2 and < 1024 } line || line[0] != '{') return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var raw = doc.RootElement;
                if (!raw.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String ||
                    stage.GetString() is not ("bundle.runtime" or "stage.handshake" or "stage.connection" or "proactive.generation") ||
                    !raw.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.String ||
                    result.GetString() is not ("started" or "failed" or "accepted" or "retry" or "closed"
                        or "requested" or "generated" or "unavailable")) return;
                log.LogInformation("Stage backend {Phase} {Outcome}", stage.GetString(), result.GetString());
            }
            catch (JsonException) { }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    internal ProcessStartInfo StartInfo(string home, IEnumerable<string> arguments, bool console = false)
    {
        var options = new ProcessStartInfo(Path.Combine(runtime, "python", "python.exe"))
        {
            WorkingDirectory = runtime,
            UseShellExecute = false,
            CreateNoWindow = !console,
        };
        foreach (var argument in arguments) options.ArgumentList.Add(argument);
        options.Environment.Remove("PYTHONHOME");
        options.Environment.Remove("PYTHONPATH");
        options.Environment["HERMES_HOME"] = home;
        options.Environment["HERMES_GATEWAY_LOCK_DIR"] = Path.Combine(home, "gateway-locks");
        options.Environment["GATEWAY_MULTIPLEX_PROFILES"] = "false";
        options.Environment["PYTHONNOUSERSITE"] = "1";
        options.Environment["PYTHONPYCACHEPREFIX"] = Path.Combine(home, ".pycache");
        options.Environment.Remove("PYTHONDONTWRITEBYTECODE");
        options.Environment["HERMES_NO_TELEMETRY"] = "1";
        return options;
    }

    internal async Task StopAsync()
    {
        settingsLifetime.Cancel();
        await settingsGate.WaitAsync();
        try
        {
            for (var index = children.Count - 1; index >= 0; index--)
            {
                using var child = children[index];
                try
                {
                    if (!child.HasExited) child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or TimeoutException)
                {
                    log.LogWarning("Stage backend {Phase} {Code}", "shutdown", "HERMES_BUNDLE_STOP_INCOMPLETE");
                }
            }
            children.Clear();
            desktop = null;
            settingsServer = null;
            settingsServerReady = null;
            settingsServerMode = null;
            dashboardUrl = null;
            dashboardSessionToken = null;
            ownership?.Dispose();
            ownership = null;
        }
        finally
        {
            settingsGate.Release();
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
