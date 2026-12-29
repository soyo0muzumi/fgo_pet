using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FgoPet.App.Windowing;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private static readonly string[] HandoffAssets =
        ["pet-stage-r4/handoff/runtime.js", "pet-stage-r4/handoff/motion-core.js"];
    private string? HandoffKey => !preferences.Current.ReduceMotion ? pack.HandoffKey(runtime.ActiveRole) : null;
    private string? handoffReadyKey;
    private bool HandoffAvailable => HandoffKey is not null;
    private Rect handoffCanvas = Rect.Empty;
    private Rect[] handoffBaseRegions = [];
    private string? handoffId, handoffKind;
    private long handoffSeq;
    private Point handoffLatest;
    private bool handoffPending, handoffActive, handoffCancelled, handoffResultSent;
    private Func<bool>? handoffReceipt;
    private DispatcherTimer? handoffLeave;
    private Rect HandoffRect(double x, double y, double w, double h) =>
        new(handoffCanvas.X + x * handoffCanvas.Width / 256,
            handoffCanvas.Y + y * handoffCanvas.Height / 256,
            w * handoffCanvas.Width / 256, h * handoffCanvas.Height / 256);
    private bool HandoffGeometry(TransparentPropWindow window, JsonElement data)
    {
        if (HandoffKey is not { } key || Field(data, "key") != key || rendererPaused || !data.TryGetProperty("rect", out var rect) ||
            !data.TryGetProperty("viewport", out var viewport)) return false;
        var r = rect.Deserialize<double[]>(Json);
        var v = viewport.Deserialize<double[]>(Json);
        if (r is not { Length: 4 } || v is not { Length: 2 } ||
            r.Concat(v).Any(x => !double.IsFinite(x) || Math.Abs(x) > 8192) ||
            r[2] <= 0 || r[3] <= 0 || v.Any(x => x <= 0)) return false;
        var sx = window.ActualWidth / v[0]; var sy = window.ActualHeight / v[1];
        if (sx <= 0 || sy <= 0) return false;
        handoffCanvas = new(r[0] * sx, r[1] * sy, r[2] * sx, r[3] * sy);
        handoffReadyKey = key;
        ApplyHandoffRegions(window);
        return true;
    }
    private bool HandoffPhase(JsonElement data)
    {
        if (Field(data, "sessionId") != handoffId || handoffId is null) return false;
        if (Field(data, "phase") == "settled")
        {
            var generation = voice.Generation;
            var receipt = handoffReceipt;
            handoffReceipt = null;
            if (!handoffActive || handoffCancelled || !handoffResultSent || !HandoffReady || receipt?.Invoke() != true)
                return false;
            PlayReaction("M23", expectedGeneration: generation);
            return true;
        }
        if (Field(data, "phase") != "idle") return false;
        handoffReceipt = null;
        handoffLeave?.Stop();
        handoffId = handoffKind = null;
        handoffPending = handoffActive = handoffCancelled = handoffResultSent = false;
        if (petStage is { } w) ApplyHandoffRegions(w);
        return true;
    }
    private void ApplyHandoffRegions(TransparentPropWindow window)
    {
        if (handoffActive && !handoffPending && !handoffCancelled && !handoffCanvas.IsEmpty)
        {
            var track = HandoffRect(12, 6, 232, 246);
            window.UpdateHitRegions([..handoffBaseRegions.Take(127), track]);
            var drawing = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(1, 100, 80, 120)), null, new RectangleGeometry(track));
            window.Background = new DrawingBrush(drawing)
            {
                Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, window.ActualWidth, window.ActualHeight),
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, window.ActualWidth, window.ActualHeight),
            };
        }
        else
        {
            window.UpdateHitRegions(handoffBaseRegions);
            window.Background = Brushes.Transparent;
        }
    }
    private bool HandoffReady => HandoffKey is { } key && handoffReadyKey == key && !handoffCanvas.IsEmpty && PetHost?.State == FgoPet.UiSdk.WebSurfaceState.Ready;
    private void HandoffEvent(string evt, Point p, bool inside, bool? ok = null, string? reason = null)
    {
        if (handoffId is null || handoffCanvas.IsEmpty) return;
        PetHost?.PostEvent(new
        {
            type = "character.handoff", sessionId = handoffId, seq = ++handoffSeq, @event = evt,
            x = (p.X - handoffCanvas.X) / handoffCanvas.Width * 256,
            y = (p.Y - handoffCanvas.Y) / handoffCanvas.Height * 256, inside, kind = handoffKind, ok, reason,
        });
    }
    private bool HandoffCanHover => !wardrobeSwitching && HandoffReady && !handoffPending && !handoffCancelled && CanReceiveAttachmentDrop() &&
        !rendererPaused && petStage?.IsVisible == true;
    private DragDropEffects HandoffHover(string? path, Point p, DragDropEffects allowed)
    {
        handoffLeave?.Stop();
        if (handoffCancelled || handoffPending) return DragDropEffects.None;
        handoffLatest = p;
        if (path is null || !allowed.HasFlag(DragDropEffects.Copy) || !HandoffCanHover ||
            DroppableAttachmentKind(path) is not { } kind)
        {
            if (handoffActive && !handoffPending) CancelHandoff("unavailable");
            return DragDropEffects.None;
        }
        var inside = HandoffRect(30, 18, 196, 206).Contains(p);
        if (!handoffActive)
        {
            if (!PetAttachmentHit(p)) return DragDropEffects.None;
            StopDialogue();
            handoffId = Guid.NewGuid().ToString("N");
            handoffSeq = 0; handoffActive = true; handoffKind = kind;
            ApplyHandoffRegions(petStage!);
            HandoffEvent("enter", p, inside);
        }
        else if (handoffKind != kind)
        {
            CancelHandoff("changed");
            return DragDropEffects.None;
        }
        else HandoffEvent("move", p, inside);
        return inside ? DragDropEffects.Copy : DragDropEffects.None;
    }
    private void HandoffLeave()
    {
        if (!handoffActive || handoffPending || handoffCancelled) return;
        HandoffEvent("move", handoffLatest, false);
        if (handoffLeave is null)
        {
            handoffLeave = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(140) };
            handoffLeave.Tick += (_, _) => { handoffLeave.Stop(); CancelHandoff("drag-leave"); };
        }
        handoffLeave.Stop(); handoffLeave.Start();
    }
    private void ResetHandoff(string reason)
    {
        handoffReceipt = null;
        CancelHandoff(reason);
        handoffLeave?.Stop();
        handoffId = handoffKind = handoffReadyKey = null;
        handoffCanvas = Rect.Empty;
        handoffPending = handoffActive = handoffCancelled = handoffResultSent = false;
        if (petStage is { IsClosed: false } w) ApplyHandoffRegions(w);
        PetHost?.PostEvent(new { type = "character.handoff.reset", reason });
    }

    private void CancelHandoff(string reason)
    {
        handoffLeave?.Stop();
        if (!handoffActive || handoffCancelled || handoffResultSent) return;
        handoffCancelled = true;
        HandoffEvent("cancel", handoffLatest, false, false, reason);
        // Invalidate the in-flight read; keep session identity until withdrawal finishes.
        handoffPending = false;
        if (petStage is { IsClosed: false } w) ApplyHandoffRegions(w);
    }
    private async Task HandoffDropAsync(string path, Point p)
    {
        handoffLeave?.Stop();
        if (handoffId is not { } id) return;
        var role = runtime.ActiveRole;
        var adapter = bridge.ConnectedAdapter;
        var letter = bridge.GetViewState().ActiveLetterId;
        handoffLatest = p;
        handoffPending = true;
        HandoffEvent("drop", p, true);
        if (petStage is { } w) ApplyHandoffRegions(w);
        var ok = await ReceiveDroppedAttachmentAsync(path, () => handoffId == id && handoffPending && !handoffCancelled &&
            HandoffReady && petStage?.IsVisible == true, handoff: true);
        if (handoffId != id || handoffCancelled) return; // old result cannot affect a subsequent gesture
        handoffResultSent = true;
        var at = elapsed.Elapsed;
        var generation = voice.Generation;
        handoffReceipt = ok && VoiceAllowed && voice.CanStart ? () =>
            generation == voice.Generation && runtime.ActiveRole == role && bridge.IsConnected && ReferenceEquals(adapter, bridge.ConnectedAdapter) &&
            bridge.GetViewState().ActiveLetterId == letter && elapsed.Elapsed - at < TimeSpan.FromSeconds(3) : null;
        HandoffEvent("result", p, true, ok, ok ? null : "attachment-failed");
        // The renderer owns the return-to-idle handshake, not an arbitrary delay.
    }
}
