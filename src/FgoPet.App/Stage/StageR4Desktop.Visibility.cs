using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using FgoPet.App.Windowing;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private const int ToggleStageHotkey = 915;
    private HwndSource? hotkeyWindow;
    private DispatcherTimer? revealTimer;
    private DateTimeOffset revealAt;
    private readonly List<DeskPropKind> hiddenProps = [];

    private bool RegisterStageHotkey()
    {
        hotkeyWindow = new HwndSource(new HwndSourceParameters("FGO Pet privacy shortcut")
        {
            ParentWindow = new nint(-3), // HWND_MESSAGE
        });
        hotkeyWindow.AddHook(HandleHotkey);
        return RegisterHotKey(hotkeyWindow.Handle, ToggleStageHotkey, 0x4003, 0x4D); // Ctrl+Alt+M, no repeat
    }

    private nint HandleHotkey(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam == ToggleStageHotkey)
        {
            handled = true;
            ToggleFromTray(this, EventArgs.Empty);
        }
        return 0;
    }

    private void HideUntil(DateTimeOffset due)
    {
        SuspendStage();
        revealAt = due;
        if (revealTimer is null)
        {
            revealTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
            revealTimer.Tick += (_, _) => { if (DateTimeOffset.Now >= revealAt) Show(); };
        }
        revealTimer.Start();
    }

    private void HideForToday()
    {
        var tomorrow = DateTime.Today.AddDays(1);
        HideUntil(new DateTimeOffset(tomorrow, TimeZoneInfo.Local.GetUtcOffset(tomorrow)));
    }

    private void SuspendStage()
    {
        if (drawer is null || !drawer.IsVisible) return;
        StopPropSound();
        stowQueue.Clear();
        CancelFetch();
        EndDrawerDrag();
        ReleasePet();
        approval?.Close();
        SilenceReactions();
        proactive.SetPrivacyHidden(true);
        performance.SetPrivacyHidden(true);
        hiddenProps.Clear();
        foreach (var (kind, window) in open)
        {
            if (!window.IsVisible || closing.Contains(kind)) continue;
            hiddenProps.Add(kind);
            Host(kind)?.PostEvent(new { type = "prop.visibility", visible = false });
            window.Hide();
        }
        drawer.Hide();
        petStage?.Hide();
    }

    private void RevealStageProps()
    {
        revealTimer?.Stop();
        proactive.SetPrivacyHidden(false);
        performance.SetPrivacyHidden(false);
        foreach (var kind in hiddenProps)
        {
            if (!open.TryGetValue(kind, out var window) || window.IsClosed || window.IsVisible) continue;
            var activate = window.ShowActivated;
            window.ShowActivated = false;
            window.Show();
            window.ShowActivated = activate;
            Host(kind)?.PostEvent(new { type = "prop.visibility", visible = true });
        }
        hiddenProps.Clear();
        PublishOccupancy();
    }

    private void DisposeVisibility()
    {
        revealTimer?.Stop();
        if (hotkeyWindow is null) return;
        UnregisterHotKey(hotkeyWindow.Handle, ToggleStageHotkey);
        hotkeyWindow.Dispose();
        hotkeyWindow = null;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
