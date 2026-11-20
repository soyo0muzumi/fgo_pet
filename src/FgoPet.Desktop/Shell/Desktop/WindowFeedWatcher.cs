using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using FgoPet.Core.Geometry;

namespace FgoPet.App.CardDeck;

internal readonly record struct WindowCatchTickResult(double Progress, bool JustLocked);

internal readonly record struct CaughtWindowInfo(
    IntPtr Handle,
    string Title,
    string ApplicationName,
    string? ExecutablePath);

/// <summary>Pure 0.5s hover timing state machine for magnetic desktop window feeding.</summary>
internal sealed class WindowCatchStateMachine
{
    public static readonly TimeSpan HoverLockDuration = TimeSpan.FromMilliseconds(500);

    private DateTimeOffset? _hoverStart;
    private bool _lockedForDrag;

    public bool IsLockedForCurrentDrag => _lockedForDrag;

    public void OnMoveStart()
    {
        _hoverStart = null;
        _lockedForDrag = false;
    }

    public void OnMoveEnd()
    {
        _hoverStart = null;
        _lockedForDrag = false;
    }

    public WindowCatchTickResult OnTick(bool cursorInsidePortrait, DateTimeOffset now)
    {
        if (_lockedForDrag)
        {
            return new WindowCatchTickResult(1.0, false);
        }

        if (!cursorInsidePortrait)
        {
            _hoverStart = null;
            return new WindowCatchTickResult(0.0, false);
        }

        _hoverStart ??= now;
        var elapsed = now - _hoverStart.Value;
        if (elapsed <= TimeSpan.Zero)
        {
            return new WindowCatchTickResult(0.02, false);
        }

        var progress = Math.Clamp(elapsed.TotalMilliseconds / HoverLockDuration.TotalMilliseconds, 0.0, 1.0);
        if (progress >= 1.0)
        {
            _lockedForDrag = true;
            return new WindowCatchTickResult(1.0, true);
        }

        return new WindowCatchTickResult(progress, false);
    }
}

/// <summary>
/// Listens for external window drag moves via SetWinEventHook (zero CPU when idle)
/// and fires when an external window hovers over the companion for 0.5s.
/// </summary>
internal sealed class WindowFeedWatcher : IDisposable
{
    private const uint EventSystemMoveSizeStart = 0x000A;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int VkLButton = 0x01;
    private const int PortraitHitInflationPx = 16;

    private static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "CredentialUIBroker",
        "consent",
        "LogonUI",
        "LockApp",
        "lsass",
        "winlogon",
        "SearchHost",
        "StartMenuExperienceHost",
    };

    private readonly Dispatcher _dispatcher;
    private readonly Func<DeviceRect?> _getPortraitBounds;
    private readonly TimeProvider _time;
    private readonly WindowCatchStateMachine _stateMachine = new();
    private readonly DispatcherTimer _timer;
    private readonly NativeMethods.WinEventDelegate _winEventProc;

    private IntPtr _hook;
    private IntPtr _activeHandle;
    private string? _activeAppName;
    private double _lastReportedProgress;
    private bool _disposed;

    public WindowFeedWatcher(
        Dispatcher dispatcher,
        Func<DeviceRect?> getPortraitBounds,
        TimeProvider? time = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getPortraitBounds = getPortraitBounds ?? throw new ArgumentNullException(nameof(getPortraitBounds));
        _time = time ?? TimeProvider.System;
        _winEventProc = OnWinEvent;
        _timer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _timer.Tick += OnPollTick;
    }

    public event Action<double, string?>? ProgressChanged;
    public event Action<CaughtWindowInfo>? WindowCaught;

    public void Start()
    {
        if (_disposed || _hook != IntPtr.Zero)
        {
            return;
        }

        _hook = NativeMethods.SetWinEventHook(
            EventSystemMoveSizeStart,
            EventSystemMoveSizeEnd,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            WineventOutOfContext | WineventSkipOwnProcess);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || idObject != 0)
        {
            return;
        }

        if (eventType == EventSystemMoveSizeStart)
        {
            if (hwnd == IntPtr.Zero || !TryDescribeWindow(hwnd, out var info))
            {
                return;
            }

            _activeHandle = hwnd;
            _activeAppName = info.ApplicationName;
            _lastReportedProgress = 0.0;
            _stateMachine.OnMoveStart();
            _timer.Start();
        }
        else if (eventType == EventSystemMoveSizeEnd)
        {
            if (hwnd == _activeHandle || hwnd == IntPtr.Zero)
            {
                StopTracking(resetOverlay: true);
            }
        }
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (_disposed || _activeHandle == IntPtr.Zero
            || !NativeMethods.IsWindow(_activeHandle)
            || (NativeMethods.GetAsyncKeyState(VkLButton) & 0x8000) == 0)
        {
            StopTracking(resetOverlay: true);
            return;
        }

        var inside = false;
        if (NativeMethods.GetCursorPos(out var cursor) && _getPortraitBounds() is { } bounds)
        {
            inside = cursor.X >= bounds.Left - PortraitHitInflationPx
                && cursor.X <= bounds.Right + PortraitHitInflationPx
                && cursor.Y >= bounds.Top - PortraitHitInflationPx
                && cursor.Y <= bounds.Bottom + PortraitHitInflationPx;
        }

        var tick = _stateMachine.OnTick(inside, _time.GetUtcNow());
        if (Math.Abs(tick.Progress - _lastReportedProgress) > 0.01)
        {
            _lastReportedProgress = tick.Progress;
            ProgressChanged?.Invoke(tick.Progress, tick.Progress > 0 ? _activeAppName : null);
        }

        if (tick.JustLocked && TryDescribeWindow(_activeHandle, out var info))
        {
            WindowCaught?.Invoke(info);
        }
    }

    private void StopTracking(bool resetOverlay)
    {
        _timer.Stop();
        _activeHandle = IntPtr.Zero;
        _activeAppName = null;
        _stateMachine.OnMoveEnd();
        if (resetOverlay && _lastReportedProgress > 0.0)
        {
            _lastReportedProgress = 0.0;
            ProgressChanged?.Invoke(0.0, null);
        }
    }

    private static bool TryDescribeWindow(IntPtr handle, out CaughtWindowInfo info)
    {
        info = default;
        if (!NativeMethods.IsWindow(handle)
            || !NativeMethods.IsWindowVisible(handle)
            || NativeMethods.GetWindow(handle, 4) != IntPtr.Zero
            || handle == NativeMethods.GetShellWindow())
        {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        if (pid == 0 || pid == Environment.ProcessId)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(checked((int)pid));
            var processName = process.ProcessName;
            if (ExcludedProcesses.Contains(processName))
            {
                return false;
            }

            var titleBuffer = new StringBuilder(161);
            _ = NativeMethods.GetWindowText(handle, titleBuffer, titleBuffer.Capacity);
            var title = titleBuffer.ToString().Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return false;
            }

            var appName = processName.Length <= 160 ? processName : processName[..160];
            var exePath = TryQueryProcessExecutablePath(pid);
            info = new CaughtWindowInfo(handle, title, appName, exePath);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string? TryQueryProcessExecutablePath(uint pid)
    {
        var proc = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (proc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var sb = new StringBuilder(520);
            var size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(proc, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            NativeMethods.CloseHandle(proc);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopTracking(resetOverlay: false);
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private static class NativeMethods
    {
        internal delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [StructLayout(LayoutKind.Sequential)]
        internal struct PointStruct
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        internal static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out PointStruct lpPoint);

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr handle);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr handle);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindow(IntPtr handle, uint command);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowText(IntPtr handle, StringBuilder text, int maximum);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);
    }
}
