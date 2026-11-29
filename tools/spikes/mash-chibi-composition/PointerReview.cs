using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace CompositionProbe;

internal static class PointerReview
{
    public static async Task Run(CoreWebView2 core, Window actor, Window backdrop, string root,
        string direction, bool rehearse, Action<string, object> log)
    {
        var status = new TextBlock { Text = "正在加载动作…", TextWrapping = TextWrapping.Wrap };
        var close = new Button { Content = "结束预览", Margin = new Thickness(0, 8, 0, 0) };
        var panel = new StackPanel { Width = 186, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
        panel.Children.Add(new TextBlock { Text = direction == "right" ? "玛修 · 右向" : "玛修 · 左向",
            FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(status);
        panel.Children.Add(close);
        backdrop.Background = Brushes.AliceBlue;
        backdrop.Content = panel;

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var signals = Channel.CreateUnbounded<string>();
        using var cancellation = new CancellationTokenSource();
        bool loading = true, captured = false, moved = false;
        Point offset = default;
        int releases = 0, backdropClicks = 0;
        void Play(string clip) => core.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "play", clip }));
        void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source != Program.Page) return;
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var data = doc.RootElement;
            if (data.TryGetProperty("error", out _))
            {
                var exception = new InvalidOperationException("PLAYBACK_RENDER");
                signals.Writer.TryComplete(exception);
                done.TrySetException(exception);
                return;
            }
            if (data.TryGetProperty("loaded", out var clip))
            {
                signals.Writer.TryWrite(clip.GetString() + "-" + data.GetProperty("count").GetInt32());
                return;
            }
            if (!data.TryGetProperty("phase", out var phaseElement)) return;
            var phase = phaseElement.GetString()!;
            log("playback", new { phase, frame = data.GetProperty("frame").GetInt32(), tick = data.GetProperty("tick").GetInt32() });
            if (rehearse) signals.Writer.TryWrite(phase);
        }
        async Task Expect(string next)
        {
            string received = await signals.Reader.ReadAsync(cancellation.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(12));
            if (received != next) throw new InvalidOperationException("PLAYBACK_ORDER");
        }
        void Release()
        {
            if (!captured) return;
            captured = false;
            if (Mouse.Captured == actor) actor.ReleaseMouseCapture();
            Play("land");
            log("pointer-release", new { moved, releases = ++releases });
        }
        void Down(object sender, MouseButtonEventArgs e)
        {
            if (loading || rehearse || captured || !actor.CaptureMouse()) return;
            var pointer = actor.PointToScreen(e.GetPosition(actor));
            var origin = actor.PointToScreen(new Point());
            offset = new Point(pointer.X - origin.X, pointer.Y - origin.Y);
            captured = true;
            moved = false;
            Play("dragged");
            log("pointer-capture", new { primary = true });
            e.Handled = true;
        }
        void Move(object sender, MouseEventArgs e)
        {
            if (!captured) return;
            var pointer = actor.PointToScreen(e.GetPosition(actor));
            int x = (int)Math.Round(pointer.X - offset.X), y = (int)Math.Round(pointer.Y - offset.Y);
            var origin = actor.PointToScreen(new Point());
            if (x == (int)Math.Round(origin.X) && y == (int)Math.Round(origin.Y)) return;
            if (SetWindowPos(new WindowInteropHelper(actor).Handle, 0, x, y, 0, 0, 0x15))
                moved = true; // NOSIZE | NOZORDER | NOACTIVATE
            else
                done.TrySetException(new Win32Exception(Marshal.GetLastWin32Error()));
        }
        void Up(object sender, MouseButtonEventArgs e) => Release();
        void Lost(object sender, MouseEventArgs e) => Release();
        void BackdropDown(object sender, MouseButtonEventArgs e)
        {
            var point = actor.PointFromScreen(backdrop.PointToScreen(e.GetPosition(backdrop)));
            if (point.X < 0 || point.Y < 0 || point.X >= actor.ActualWidth || point.Y >= actor.ActualHeight) return;
            status.Text = $"透明处已点到底板 {++backdropClicks} 次。按住玛修可以拖动。";
            log("backdrop-click", new { backdropClicks });
        }
        void Close(object? sender, CancelEventArgs e) { e.Cancel = true; done.TrySetResult(); }
        close.Click += (_, _) => done.TrySetResult();
        backdrop.Closing += Close;
        actor.PreviewMouseLeftButtonDown += Down;
        actor.PreviewMouseMove += Move;
        actor.PreviewMouseLeftButtonUp += Up;
        actor.LostMouseCapture += Lost;
        backdrop.MouseLeftButtonDown += BackdropDown;
        core.WebMessageReceived += Receive;
        try
        {
            async Task LoadAndRehearse()
            {
                foreach (var group in StageFrame.ReadSamples(root, direction).GroupBy(s => s.Clip))
                {
                    var frames = group.Select(s => new { tick = s.Tick, frame = s.Frame, png = Convert.ToBase64String(s.Png) }).ToArray();
                    var contact = group.SingleOrDefault(s => s.Contact)?.Tick;
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "load", clip = group.Key,
                        period = group.First().Period, contact, frames }));
                    await Expect(group.Key + "-" + frames.Length);
                    log("clip-ready", new { direction, clip = group.Key, samples = frames.Length });
                }
                loading = false;
                status.Text = rehearse ? "正在自动回放动作。" : "按住玛修拖动，松手看她落地。点角色四周的空白可以验证穿透。";
                Play("idle");
                if (!rehearse) return;
                await Expect("idle-cycle");
                Play("dragged");
                await Expect("held");
                Play("land");
                await Expect("contact");
                await Expect("land-ended");
                await Expect("idle-cycle");
            }
            var prepared = LoadAndRehearse();
            if (await Task.WhenAny(prepared, done.Task) == prepared)
            {
                await prepared;
                if (!rehearse) await done.Task;
            }
            else
            {
                cancellation.Cancel();
                try { await prepared; }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                await done.Task;
                if (rehearse) throw new OperationCanceledException();
            }
        }
        finally
        {
            backdrop.Closing -= Close;
            actor.PreviewMouseLeftButtonDown -= Down;
            actor.PreviewMouseMove -= Move;
            actor.PreviewMouseLeftButtonUp -= Up;
            actor.LostMouseCapture -= Lost;
            backdrop.MouseLeftButtonDown -= BackdropDown;
            core.WebMessageReceived -= Receive;
            if (Mouse.Captured == actor) actor.ReleaseMouseCapture();
            signals.Writer.TryComplete();
            log("review-closed", new { direction, rehearse, releases, backdropClicks });
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
}
