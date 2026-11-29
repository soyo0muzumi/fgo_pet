using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;
using FgoPet.Platform.WindowText;

namespace FgoPet.Platform.Windows.WindowText;

/// <summary>
/// Native picker port. All content reads occur on one MTA worker, from the selected root only.
/// A caller deadline cancels between UIA calls; an unresponsive synchronous provider cannot be
/// forcibly interrupted. The process-wide gate prevents abandoned reads accumulating threads.
/// </summary>
public sealed class WindowsWindowTextReader(IWindowTextDiagnostics? diagnostics = null) : IWindowTextReader, IDisposable
{
    private static readonly SemaphoreSlim WorkerGate = new(1, 1);
    private static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
        { "CredentialUIBroker", "consent", "LogonUI", "LockApp", "lsass", "winlogon", "SearchHost", "StartMenuExperienceHost" };
    private readonly Dictionary<string, NativeCandidate> candidates = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource lifetime = new();
    private bool disposed;

    public IReadOnlyList<WindowTextCandidate> ListCandidates()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var visible = new List<WindowTextCandidate>();
        var inspected = 0;
        NativeMethods.EnumWindows((handle, _) =>
        {
            if (++inspected > 1024 || visible.Count >= WindowTextLimits.MaxCandidates) return false;
            if (!TryDescribe(handle, out var native)) return true;
            visible.Add(RegisterCandidate(native!));
            return true;
        }, IntPtr.Zero);
        return visible.OrderBy(item => item.Application, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public WindowTextCandidate? IdentifyWindow(nint trustedHandle)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return TryDescribe(trustedHandle, out var candidate) ? RegisterCandidate(candidate!) : null;
    }

    public WindowTextCandidate? FindUniqueWindow(string title, string application)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        NativeCandidate? match = null;
        var inspected = 0;
        var complete = NativeMethods.EnumWindows((handle, _) =>
        {
            if (++inspected > 1024) return false;
            if (!TryDescribe(handle, out var current, title)
                || !string.Equals(current!.Application, application, StringComparison.OrdinalIgnoreCase)) return true;
            if (match is not null) return false;
            match = current;
            return true;
        }, 0);
        return complete && match is not null && Matches(match) ? RegisterCandidate(match) : null;
    }

    private WindowTextCandidate RegisterCandidate(NativeCandidate candidate)
    {
        var previous = candidates.FirstOrDefault(pair => pair.Value == candidate).Key;
        if (previous is not null) return new(previous, candidate.Title, candidate.Application);
        if (candidates.Count >= 2 * WindowTextLimits.MaxCandidates) candidates.Remove(candidates.Keys.First());
        var token = Guid.NewGuid().ToString("N");
        candidates.Add(token, candidate);
        return new(token, candidate.Title, candidate.Application);
    }

    public Task<WindowTextSnapshot> ReadAsync(string candidateToken, CancellationToken cancellationToken) =>
        ReadCoreAsync(candidateToken, capture: false, cancellationToken);

    public Task<WindowTextSnapshot> CaptureAsync(string candidateToken, CancellationToken cancellationToken) =>
        ReadCoreAsync(candidateToken, capture: true, cancellationToken);

    private async Task<WindowTextSnapshot> ReadCoreAsync(string candidateToken, bool capture, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var correlation = Convert.ToHexString(SHA256.HashData(Guid.NewGuid().ToByteArray()))[..16];
        Record(WindowTextReadStage.Requested);
        if (cancellationToken.IsCancellationRequested)
        {
            Record(WindowTextReadStage.Cancelled);
            cancellationToken.ThrowIfCancellationRequested();
        }
        if (!candidates.TryGetValue(candidateToken, out var selected) || !Matches(selected))
            return Complete(Empty(selected, WindowTextReadStatus.Unavailable));
        if (!WorkerGate.Wait(0)) return Complete(Empty(selected, WindowTextReadStatus.Busy));
        var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        operation.CancelAfter(WindowTextLimits.ReadDeadline);
        var completed = new TaskCompletionSource<WindowTextSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            WindowTextSnapshot result;
            try
            {
                Record(WindowTextReadStage.WorkerStarted);
                result = ReadSelectedWindow(selected, capture, operation.Token);
            }
            catch (OperationCanceledException) { result = Empty(selected, WindowTextReadStatus.TimedOut); }
            catch (Exception exception) when (exception is UnauthorizedAccessException
                || exception is COMException { HResult: unchecked((int)0x80070005) })
            { result = Empty(selected, WindowTextReadStatus.PermissionDenied); }
            catch (Exception exception) when (exception is ElementNotAvailableException or InvalidOperationException
                or COMException or NotSupportedException or ArgumentException or System.IO.IOException
                or System.ComponentModel.Win32Exception)
            {
                result = Empty(selected, !Matches(selected) ? WindowTextReadStatus.Unavailable
                    : capture ? WindowTextReadStatus.CaptureFailed : WindowTextReadStatus.NoReadableText);
            }
            finally { operation.Dispose(); WorkerGate.Release(); Record(WindowTextReadStage.WorkerReleased); }
            completed.TrySetResult(result);
        }) { IsBackground = true, Name = "FgoPet selected-window read" };
        worker.SetApartmentState(ApartmentState.MTA);
        try { worker.Start(); }
        catch { operation.Dispose(); WorkerGate.Release(); throw; }
        try
        {
            var result = await completed.Task.WaitAsync(WindowTextLimits.ReadDeadline, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return Complete(disposed ? Empty(selected, WindowTextReadStatus.Unavailable) : result);
        }
        catch (TimeoutException)
        {
            Record(WindowTextReadStage.Deadline, WindowTextReadStatus.TimedOut);
            return Complete(Empty(selected, WindowTextReadStatus.TimedOut));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { Record(WindowTextReadStage.Cancelled); throw; }
        // Cancellation suppresses any late content. The linked token is released by the worker,
        // so it remains valid even if a provider is still inside a synchronous call.

        WindowTextSnapshot Complete(WindowTextSnapshot result)
        {
            Record(WindowTextReadStage.Completed, result.Status, result.Text.Length);
            return result;
        }
        void Record(WindowTextReadStage stage, WindowTextReadStatus? status = null, int count = 0)
        {
            try { diagnostics?.Record(new(DateTimeOffset.UtcNow, correlation, stage, status, count)); }
            catch (Exception) { /* Best-effort diagnostics cannot change selection/read authority. */ }
        }
    }

    private static WindowTextSnapshot ReadSelectedWindow(NativeCandidate selected, bool capture, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Matches(selected)) return Empty(selected, WindowTextReadStatus.Unavailable);
        if (capture)
        {
            var visual = WindowsSingleWindowCapture.Capture(selected.Handle, token);
            return Matches(selected) ? Empty(selected, visual.Status) with { VisualPng = visual.Png }
                : Empty(selected, WindowTextReadStatus.Unavailable);
        }
        var contentRoot = WindowTextReadRoot.Select(selected.Handle, token);
        var root = AutomationElement.FromHandle(contentRoot);
        token.ThrowIfCancellationRequested();
        var scope = new WindowTextNativeScope(selected.Handle, selected.ProcessId, contentRoot);
        var result = WindowTextCollector.Collect(new AutomationWindowTextNode(root, scope), selected.ProcessId, token);
        token.ThrowIfCancellationRequested();
        return Matches(selected) && WindowTextReadRoot.Select(selected.Handle, token) == contentRoot
            ? new(selected.Title, selected.Application, result.Text, DateTimeOffset.UtcNow,
                string.IsNullOrWhiteSpace(result.Text) ? WindowTextReadStatus.NoReadableText : result.Status)
            : Empty(selected, WindowTextReadStatus.Unavailable);
    }

    private static WindowTextSnapshot Empty(NativeCandidate? selected, WindowTextReadStatus status) =>
        new(selected?.Title ?? "Unavailable window", selected?.Application ?? "Unknown", "", DateTimeOffset.UtcNow, status);

    private static bool Matches(NativeCandidate selected) => TryDescribe(selected.Handle, out var current) && current == selected;

    private static bool TryDescribe(IntPtr handle, out NativeCandidate? candidate, string? expectedTitle = null)
    {
        candidate = null;
        if (!NativeMethods.IsWindow(handle) || !NativeMethods.IsWindowVisible(handle)
            || NativeMethods.GetWindow(handle, 4) != IntPtr.Zero || handle == NativeMethods.GetShellWindow()) return false;
        var thread = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        if (thread == 0 || pid == 0 || pid == Environment.ProcessId) return false;
        var titleBuffer = new StringBuilder(161);
        NativeMethods.GetWindowText(handle, titleBuffer, titleBuffer.Capacity);
        var title = titleBuffer.ToString();
        if (string.IsNullOrWhiteSpace(title) || expectedTitle is not null && title.Trim() != expectedTitle) return false;
        try
        {
            using var process = Process.GetProcessById(checked((int)pid));
            var name = process.ProcessName;
            if (ExcludedProcesses.Contains(name)) return false;
            candidate = new(handle, thread, process.Id, process.StartTime.ToUniversalTime().Ticks, title,
                name.Length <= 160 ? name : name[..160]);
            return true;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException
            or ArgumentException or OverflowException or NotSupportedException) { return false; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        candidates.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private sealed record NativeCandidate(IntPtr Handle, uint ThreadId, int ProcessId, long ProcessStartedUtc, string Title, string Application);

    private static class NativeMethods
    {
        internal delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr handle);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr handle, uint command);
        [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr handle, StringBuilder text, int maximum);
    }
}
