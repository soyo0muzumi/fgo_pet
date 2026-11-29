using System.Runtime.InteropServices;
using FgoPet.Platform.WindowText;

namespace FgoPet.Plugin.DesktopContext;

public sealed record DesktopActivity(bool SuppressNotifications, bool RecentInput, bool IdleResumed, bool Available);

/// <summary>Separates anonymous interruptibility signals from explicitly selected contextual data.</summary>
public sealed class DesktopSensor
{
    private readonly object gate = new();
    private readonly Func<NativeDesktopActivity> readActivity;
    private readonly Func<CancellationToken, ApplicationSnapshot> readOverview;
    private readonly IWindowTextReader? readWindow;
    private bool overviewAllowed;
    private long overviewGeneration;
    private bool wasIdle;

    public DesktopSensor(IWindowTextReader? readWindow = null)
        : this(WindowsDesktopActivity.Read, WindowsApplicationDiscovery.Read, readWindow) { }

    internal DesktopSensor(Func<NativeDesktopActivity> readActivity,
        Func<CancellationToken, ApplicationSnapshot> readOverview, IWindowTextReader? readWindow = null)
    {
        this.readActivity = readActivity;
        this.readOverview = readOverview;
        this.readWindow = readWindow;
    }

    public DesktopActivity Sample()
    {
        lock (gate)
        {
            var activity = readActivity();
            if (!activity.Available) return new(true, false, false, false);
            bool idle = activity.IdleDuration >= TimeSpan.FromMinutes(5);
            bool resumed = wasIdle && !idle && !activity.SuppressNotifications;
            wasIdle = idle;
            return new(activity.SuppressNotifications, activity.IdleDuration < TimeSpan.FromSeconds(2), resumed, true);
        }
    }

    public void SetOverviewConsent(bool allowed)
    {
        lock (gate)
        {
            overviewAllowed = allowed;
            overviewGeneration++;
        }
    }

    public ApplicationSnapshot? ReadAuthorizedOverview(CancellationToken cancellationToken)
    {
        long generation;
        lock (gate)
        {
            if (!overviewAllowed) return null;
            generation = overviewGeneration;
        }
        var snapshot = readOverview(cancellationToken);
        lock (gate) return overviewAllowed && generation == overviewGeneration ? snapshot : null;
    }

    /// <summary>Call from the local picker opened by the user.</summary>
    public IReadOnlyList<WindowTextCandidate> ListWindowChoices() => readWindow?.ListCandidates() ?? [];

    /// <summary>Read the specific picker result after user confirmation. The reader revalidates window identity.</summary>
    public Task<WindowTextSnapshot?> ReadSelectedWindowAsync(string? selectedCandidate,
        CancellationToken cancellationToken) =>
        readWindow is null || string.IsNullOrWhiteSpace(selectedCandidate)
            ? Task.FromResult<WindowTextSnapshot?>(null)
            : ReadSelectedAsync(readWindow, selectedCandidate, cancellationToken);

    private static async Task<WindowTextSnapshot?> ReadSelectedAsync(IWindowTextReader reader, string selected,
        CancellationToken cancellationToken) => await reader.ReadAsync(selected, cancellationToken);
}

internal readonly record struct NativeDesktopActivity(bool Available, bool SuppressNotifications, TimeSpan IdleDuration);

internal static class WindowsDesktopActivity
{
    internal static NativeDesktopActivity Read()
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        if (!GetLastInputInfo(ref input) || SHQueryUserNotificationState(out var state) != 0)
            return new(false, true, TimeSpan.Zero);
        uint elapsed = unchecked((uint)Environment.TickCount64 - input.Tick);
        return new(true, state is 1 or 2 or 3 or 4 or 6 or 7 || CoversMonitor(GetForegroundWindow()),
            TimeSpan.FromMilliseconds(elapsed));
    }

    private static bool CoversMonitor(nint window)
    {
        if (window == 0 || window == GetShellWindow() || !IsWindowVisible(window) || IsIconic(window))
            return false;
        GetWindowThreadProcessId(window, out uint processId);
        if (processId == Environment.ProcessId) return false;
        var monitor = MonitorFromWindow(window, 0);
        var information = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref information)) return false;
        if (DwmGetWindowAttribute(window, 9, out var frame, Marshal.SizeOf<Rect>()) != 0 &&
            !GetWindowRect(window, out frame)) return false;
        var bounds = information.Bounds;
        return frame.Left <= bounds.Left + 2 && frame.Top <= bounds.Top + 2 &&
            frame.Right >= bounds.Right - 2 && frame.Bottom >= bounds.Bottom - 2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Tick; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public uint Size; public Rect Bounds, WorkArea; public uint Flags; }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo information);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect bounds, int size);
}
