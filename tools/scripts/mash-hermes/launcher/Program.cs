using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

internal static class Program
{
    private static async Task<int> Main()
    {
        var program = AppContext.BaseDirectory;
        var runtime = Path.Combine(program, "runtime", "hermes");
        var stateRoot = Environment.GetEnvironmentVariable("FGO_PET_STATE_ROOT");
        if (string.IsNullOrWhiteSpace(stateRoot))
            stateRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FgoPet");
        if (!Path.IsPathFullyQualified(stateRoot)) return 2;
        var home = Path.Combine(stateRoot, "hermes");
        try
        {
            Directory.CreateDirectory(home);
            using var ownership = new FileStream(Path.Combine(home, ".mash-bundle.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            using var stage = Start(program, Path.Combine(program, "FgoPet.App.exe"), []);
            await RunHermesAsync(program, runtime, home, stage);
            return stage.ExitCode;
        }
        catch (IOException) { return 1; }
        catch (UnauthorizedAccessException) { return 1; }
        catch (System.ComponentModel.Win32Exception) { return 1; }
    }

    private static async Task RunHermesAsync(string program, string runtime, string home, Process stage)
    {
        Process? gateway = null;
        Process? adapter = null;
        using var stopping = new CancellationTokenSource();
        var stageExit = stage.WaitForExitAsync();
        try
        {
            var config = Path.Combine(home, "config.yaml");
            if (!File.Exists(config)) File.Copy(Path.Combine(runtime, "config.yaml.template"), config);
            var python = Path.Combine(runtime, "python", "python.exe");
            var bootstrapPath = Path.Combine(runtime, "mash_bundle_bootstrap.py");
            var port = GetLoopbackPort();
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            void Configure(ProcessStartInfo start)
            {
                start.Environment.Remove("PYTHONHOME");
                start.Environment["HERMES_HOME"] = home;
                start.Environment["PYTHONPATH"] = Path.Combine(runtime, "agent") + ";" + Path.Combine(program, "adapters", "hermes-mash", "src");
                start.Environment["PYTHONNOUSERSITE"] = "1";
                start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
                start.Environment["HERMES_NO_TELEMETRY"] = "1";
                start.Environment["API_SERVER_HOST"] = "127.0.0.1";
                start.Environment["API_SERVER_PORT"] = port.ToString(CultureInfo.InvariantCulture);
                start.Environment["API_SERVER_KEY"] = key;
                start.Environment["MASH_BUNDLE_GATEWAY_PORT"] = port.ToString(CultureInfo.InvariantCulture);
                start.Environment["MASH_BUNDLE_GATEWAY_KEY"] = key;
            }

            using var bootstrap = Start(runtime, python, [bootstrapPath], Configure);
            var boot = bootstrap.WaitForExitAsync(stopping.Token);
            if (await Task.WhenAny(boot, stageExit, Task.Delay(TimeSpan.FromSeconds(25))) != boot)
            {
                Stop(bootstrap);
                return;
            }
            if (bootstrap.ExitCode != 0 || stage.HasExited) return;
            gateway = Start(runtime, python, ["-m", "hermes_cli.main", "gateway", "run"], Configure);
            adapter = Start(runtime, python, [bootstrapPath, "run"], Configure);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.ComponentModel.Win32Exception) { }
        finally
        {
            await stageExit;
            await stopping.CancelAsync();
            Stop(adapter);
            Stop(gateway);
        }
    }

    private static Process Start(string directory, string executable, IEnumerable<string> arguments,
        Action<ProcessStartInfo>? configure = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        configure?.Invoke(start);
        start.RedirectStandardOutput = configure is not null;
        start.RedirectStandardError = configure is not null;
        var child = Process.Start(start) ?? throw new IOException("Unable to start bundled component.");
        if (start.RedirectStandardOutput)
        {
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
        }
        return child;
    }

    private static int GetLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private static void Stop(Process? process)
    {
        if (process is null) return;
        using (process)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
