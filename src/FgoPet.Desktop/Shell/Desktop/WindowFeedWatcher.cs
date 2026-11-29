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
    private const int TitleBarBandPx = 48;
    private const int DwmwaCloaked = 14;
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;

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
    private IntPtr _portraitTargetHandle;
    private bool _portraitDragging;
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

    public void BeginPortraitDrag()
    {
        if (_disposed) return;
        _timer.Stop();
        _activeHandle = IntPtr.Zero;
        _portraitTargetHandle = IntPtr.Zero;
        _portraitDragging = true;
        _activeAppName = null;
        _stateMachine.OnMoveStart();
        if (_lastReportedProgress > 0.0)
        {
            _lastReportedProgress = 0.0;
            ProgressChanged?.Invoke(0.0, null);
        }
        _timer.Start();
    }

    public void EndPortraitDrag()
    {
        if (_disposed || !_portraitDragging) return;
        _portraitDragging = false;
        _portraitTargetHandle = IntPtr.Zero;
        StopTracking(resetOverlay: true);
    }

    internal static bool IsCursorInTitleBar(
        int cursorX,
        int cursorY,
        int left,
        int top,
        int right,
        int bottom,
        int bandHeightPx = TitleBarBandPx)
    {
        if (right <= left || bottom <= top) return false;
        var effectiveBand = Math.Min(bandHeightPx, bottom - top);
        return cursorX >= left
            && cursorX <= right
            && cursorY >= top
            && cursorY <= top + effectiveBand;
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
            if (_portraitDragging || hwnd == IntPtr.Zero || !TryDescribeWindow(hwnd, out var info))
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
        if (_disposed)
        {
            StopTracking(resetOverlay: true);
            return;
        }

        if (_portraitDragging)
        {
            PollPortraitOverExternalTitleBar();
            return;
        }

        if (_activeHandle == IntPtr.Zero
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

    public static bool IsFullScreenRect(
        int winLeft,
        int winTop,
        int winRight,
        int winBottom,
        int monLeft,
        int monTop,
        int monRight,
        int monBottom)
    {
        var monW = monRight - monLeft;
        var monH = monBottom - monTop;
        if (monW <= 0 || monH <= 0) return false;
        return winLeft <= monLeft
            && winTop <= monTop
            && winRight >= monRight
            && winBottom >= monBottom;
    }

    public static bool IsExternalFullScreenAppActive()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == NativeMethods.GetShellWindow()) return false;
        if (!NativeMethods.IsWindowVisible(fg) || NativeMethods.IsIconic(fg)) return false;

        NativeMethods.GetWindowThreadProcessId(fg, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return false;
        if (IsWindowCloaked(fg) || IsClickThroughOverlay(fg)) return false;

        var classBuf = new StringBuilder(64);
        if (NativeMethods.GetClassName(fg, classBuf, classBuf.Capacity) > 0)
        {
            var cls = classBuf.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                return false;
            }
        }

        if (!NativeMethods.GetWindowRect(fg, out var winRect)) return false;
        var hMon = NativeMethods.MonitorFromWindow(fg, 2);
        if (hMon == IntPtr.Zero) return false;

        var monInfo = new NativeMethods.MonitorInfoStruct
        {
            cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoStruct>(),
        };
        if (!NativeMethods.GetMonitorInfo(hMon, ref monInfo)) return false;

        return IsFullScreenRect(
            winRect.Left,
            winRect.Top,
            winRect.Right,
            winRect.Bottom,
            monInfo.rcMonitor.Left,
            monInfo.rcMonitor.Top,
            monInfo.rcMonitor.Right,
            monInfo.rcMonitor.Bottom);
    }

    private void PollPortraitOverExternalTitleBar()
    {
        if ((NativeMethods.GetAsyncKeyState(VkLButton) & 0x8000) == 0)
        {
            EndPortraitDrag();
            return;
        }

        CaughtWindowInfo targetInfo = default;
        var hasTarget = NativeMethods.GetCursorPos(out var cursor)
            && TryFindTitleBarTargetAtCursor(cursor, out targetInfo);

        if (!hasTarget)
        {
            _portraitTargetHandle = IntPtr.Zero;
            _activeAppName = null;
        }
        else if (targetInfo.Handle != _portraitTargetHandle)
        {
            _portraitTargetHandle = targetInfo.Handle;
            _activeAppName = targetInfo.ApplicationName;
            _stateMachine.OnMoveStart();
            if (_lastReportedProgress > 0.0)
            {
                _lastReportedProgress = 0.0;
                ProgressChanged?.Invoke(0.0, null);
            }
        }

        var tick = _stateMachine.OnTick(hasTarget, _time.GetUtcNow());
        if (Math.Abs(tick.Progress - _lastReportedProgress) > 0.01)
        {
            _lastReportedProgress = tick.Progress;
            ProgressChanged?.Invoke(tick.Progress, tick.Progress > 0 ? _activeAppName : null);
        }

        if (tick.JustLocked && hasTarget)
        {
            WindowCaught?.Invoke(targetInfo);
        }
    }

    private static bool TryFindTitleBarTargetAtCursor(NativeMethods.PointStruct cursor, out CaughtWindowInfo info)
    {
        info = default;
        CaughtWindowInfo found = default;
        var matched = false;
        var inspected = 0;

        NativeMethods.EnumWindows((hwnd, _lParam) =>
        {
            if (++inspected > 256) return false;
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return true;
            if (IsWindowCloaked(hwnd) || IsClickThroughOverlay(hwnd)) return true;
            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return true;
            if (cursor.X < rect.Left || cursor.X > rect.Right || cursor.Y < rect.Top || cursor.Y > rect.Bottom)
                return true;

            if (IsCursorInTitleBar(cursor.X, cursor.Y, rect.Left, rect.Top, rect.Right, rect.Bottom)
                && TryDescribeWindow(hwnd, out found))
            {
                matched = true;
            }
            return false;
        }, IntPtr.Zero);

        info = found;
        return matched;
    }

    private static bool IsWindowCloaked(IntPtr hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool IsClickThroughOverlay(IntPtr hwnd)
    {
        var exStyle = IntPtr.Size == 8
            ? NativeMethods.GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64()
            : NativeMethods.GetWindowLong32(hwnd, GwlExStyle);
        return (exStyle & WsExTransparent) != 0;
    }

    private void StopTracking(bool resetOverlay)
    {
        _timer.Stop();
        _activeHandle = IntPtr.Zero;
        _portraitTargetHandle = IntPtr.Zero;
        _portraitDragging = false;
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

        internal delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

        [StructLayout(LayoutKind.Sequential)]
        internal struct PointStruct
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RectStruct
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RectStruct lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsIconic(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        internal static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        internal static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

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

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoStruct lpmi);

        [StructLayout(LayoutKind.Sequential)]
        internal struct MonitorInfoStruct
        {
            public int cbSize;
            public RectStruct rcMonitor;
            public RectStruct rcWork;
            public uint dwFlags;
        }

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
