using System.Diagnostics;
using System.IO;
using FgoPet.App.Runtime;
using FgoPet.App.Speech;
using FgoPet.Core.Speech;
using Microsoft.Extensions.Logging;

namespace FgoPet.App.Stage;

// Both TTS entry points can acquire or release the channel off the UI thread.
// Cancellation runs outside the lock. A late completion owns only its own token.
internal sealed class StageVoiceGate(TimeProvider? time = null) : IDisposable
{
    private readonly object sync = new();
    private CancellationTokenSource? active;
    private int speech;
    private CancellationTokenSource? narration;
    private bool reading;
    private bool disposed;
    private long generation;
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private long? speechEnded;
    private long? reactionEnded;

    // Drop automatic interjections during the pause, never enqueue a late one.
    private bool Available => !disposed && !reading && speech == 0 && active is null;
    private bool Rested => (speechEnded is not { } t || clock.GetElapsedTime(t) >= TimeSpan.FromMilliseconds(600))
        && (reactionEnded is not { } r || clock.GetElapsedTime(r) >= TimeSpan.FromMilliseconds(450));

    internal bool AutomaticAllowed { get { lock (sync) return Available && Rested; } }
    internal long Generation { get { lock (sync) return generation; } }
    internal bool Occupied { get { lock (sync) return disposed || reading || speech > 0; } }

    internal bool TryStart(out CancellationToken token, long? expectedGeneration = null, bool automatic = false)
    {
        lock (sync)
        {
            token = default;
            if (!Available || expectedGeneration is { } armed && generation != armed || automatic && !Rested)
                return false;
            active = new();
            token = active.Token;
            return true;
        }
    }

    internal void End(CancellationToken token, bool played = true)
    {
        lock (sync)
        {
            if (active?.Token != token) return;
            active.Dispose();
            active = null;
            if (played) reactionEnded = clock.GetTimestamp();
        }
    }

    internal void SetReading(bool busy)
    {
        CancellationTokenSource? old = null, previousNarration = null;
        lock (sync)
        {
            if (reading == busy || disposed) return;
            reading = busy;
            if (busy)
            {
                old = Interrupt();
                previousNarration = narration;
                narration = null;
            }
            else if (speech == 0) speechEnded = clock.GetTimestamp();
        }
        Cancel(old);
        Cancel(previousNarration);
    }

    internal IDisposable BeginSpeech() => BeginSpeech(out _);

    // The user's reader takes priority over adapter narration, including
    // while preparing. A cancelled reader never restarts a discarded clip.
    internal IDisposable BeginSpeech(out CancellationToken preempted)
    {
        CancellationTokenSource? old;
        lock (sync)
        {
            if (reading || disposed)
            {
                preempted = new(canceled: true);
                return new Lease(null);
            }
            speech++;
            preempted = (narration ??= new()).Token;
            old = Interrupt();
        }
        Cancel(old);
        return new Lease(this);
    }

    private sealed class Lease(StageVoiceGate? gate) : IDisposable
    {
        private int ended;
        public void Dispose()
        {
            if (gate is null || Interlocked.Exchange(ref ended, 1) != 0) return;
            lock (gate.sync)
            {
                if (--gate.speech != 0) return;
                gate.narration?.Dispose();
                gate.narration = null;
                if (!gate.reading) gate.speechEnded = gate.clock.GetTimestamp();
            }
        }
    }

    internal void Stop()
    {
        CancellationTokenSource? old;
        lock (sync) old = Interrupt();
        Cancel(old);
    }

    private CancellationTokenSource? Interrupt()
    {
        generation++;
        var old = active;
        active = null;
        return old;
    }

    private static void Cancel(CancellationTokenSource? old)
    {
        if (old is null) return;
        try { old.Cancel(); }
        finally { old.Dispose(); }
    }

    public void Dispose()
    {
        CancellationTokenSource? old, previousNarration;
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            old = Interrupt();
            previousNarration = narration;
            narration = null;
        }
        Cancel(old);
        Cancel(previousNarration);
    }
}

internal sealed class StageReactionCues
{
    internal static bool IsAutomatic(string action) => action is not
        ("head_pat" or "poke_cheek" or "caught" or "land" or "land_quick" or "land_dizzy" or "lift_head" or "lift_limb");

    internal string? Id { get; private set; }
    internal string? Action { get; private set; }
    private TimeSpan deadline;
    private TimeSpan beatWindow;
    private string? waitingForBody;
    internal void Arm(string action, TimeSpan now, int turnMs = 0, string? expressionId = null)
    {
        Action = action;
        Id = Guid.NewGuid().ToString("N");
        waitingForBody = action is "nod" or "greet_proactive" ? expressionId : null;
        beatWindow = TimeSpan.FromMilliseconds(action switch
        {
            // At most two seconds to the nearest seam, then the authored F187 cue.
            "focus_exit" => 3300, "land" => 1300, "head_pat" => 1200,
            "focus_enter" => 3000, "land_quick" => 1800, "land_dizzy" => 3600,
            "lift_head" or "lift_limb" => 4500, "caught" => 1000,
            "invitation" or "question" => 4500, "greet_proactive" => 950,
            "rest_wake" => 2600, "rest_stand" => 10500,
            "happy" or "shy" or "surprised" => 680,
            "nod" => 1650, "thinking" => 1450, _ => 350
        });
        deadline = now + beatWindow;
        // Only extend the receipt deadline. The painted contact frame still starts playback.
        if (action is "head_pat" or "poke_cheek" or "greet_proactive")
            deadline += TimeSpan.FromMilliseconds(turnMs);
    }

    // The incoming gesture may first have to lower the hand and turn. Keep
    // the original voice gate and cue ID, and start the short beat budget once.
    internal void BodyDrawn(string expressionId, TimeSpan now)
    {
        if (waitingForBody != expressionId || Id is null) return;
        waitingForBody = null;
        deadline = now + beatWindow;
    }

    internal void Reset() => Id = Action = waitingForBody = null;

    internal string? Consume(string id, string phase, TimeSpan now)
    {
        if (id != Id || phase != Action || waitingForBody is not null) return null;
        Reset();
        if (now > deadline) return null;
        return phase switch
        {
            "head_pat" => "M01", "poke_cheek" => "M08", "land" => "M18", "focus_exit" => "M32",
            "lift_head" => "M15", "lift_limb" => "M16", "land_quick" => "M19",
            "land_dizzy" => "M21", "focus_enter" => "M29", "caught" => "M13",
            "invitation" => "M37", "question" => "M40", "greet_proactive" => "M36",
            "rest_wake" => "M03", "rest_stand" => "M36",
            "happy" => "M01", "shy" => "M04", "surprised" => "M08",
            "nod" => "M22", "thinking" => "M03", _ => null
        };
    }
}

internal sealed class StageTouchSequence
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(12);
    private readonly Queue<TimeSpan> recent = new(3);
    private (TimeSpan Last, int Count) pats, pokes;
    private TimeSpan? lastTease;

    internal void Reset()
    {
        recent.Clear();
        pats = pokes = default;
        lastTease = null;
    }

    internal string? Pick(string id, TimeSpan now, bool full = false)
    {
        // A full bow takes seven seconds. Keep its variations in sequence,
        // but count only the last twelve seconds towards the shared limit.
        while (recent.TryPeek(out var first) && now - first >= Window)
            recent.Dequeue();
        if (recent.Count >= 3) return null;

        ref var series = ref (id == "M01" ? ref pats : ref pokes);
        int next = now - series.Last >= Window ? 1 : series.Count + 1;
        if (next > 3) return null;
        series = (now, next);
        recent.Enqueue(now);
        // Only the bow has enough time for the longer shy reply. A third
        // cheek poke keeps its short, surprised performance.
        if (full && recent.Count == 3 && id == "M01" &&
            (lastTease is null || now - lastTease >= TimeSpan.FromSeconds(60)))
        {
            lastTease = now;
            return "M07";
        }
        if (full && id == "M08" && next == 3) return "M10";
        return id == "M01" ? next switch { 1 => "M01", 2 => "M02", _ => "M04" }
            : next == 1 ? "M08" : "M09";
    }
}

internal sealed class StageInteractionVoice : IDisposable
{
    private readonly StageInteractionVoiceLibrary library;
    private readonly SpeechPlaybackCoordinator? reading;
    private readonly StageVoiceGate gate;
    private readonly ILogger<StageInteractionVoice> log;
    private readonly Dictionary<string, long> last = [];
    private readonly StageTouchSequence touches = new();
    private readonly PersonalDialogueVoice dialogue = new();
    private readonly Stopwatch timeline = Stopwatch.StartNew();
    private readonly Dictionary<string, StageVoiceClip> clips = [];
    private ActiveRoleState? role;
    private CancellationTokenSource? loading;
    private CancellationToken current;
    private double mouth;
    private bool speaking;

    internal StageInteractionVoice(StageInteractionVoiceLibrary library, SpeechPlaybackCoordinator? reading,
        StageVoiceGate gate, ILogger<StageInteractionVoice> log)
    {
        this.library = library;
        this.reading = reading;
        this.gate = gate;
        this.log = log;
        if (reading is not null) reading.StateChanged += ReadingChanged;
        ReadingChanged(null, EventArgs.Empty);
    }

    internal int Count => clips.Count;
    internal double Mouth => Speaking ? mouth : 0;
    internal bool Speaking => speaking && !current.IsCancellationRequested;
    internal bool Playing => current.CanBeCanceled && !current.IsCancellationRequested;
    internal string? CurrentClip { get; private set; }
    internal bool Reading => gate.Occupied;
    internal long Generation => gate.Generation;
    internal bool CanStart => !gate.Occupied && !Playing && Count > 0;
    internal bool CanStartAutomatic => Count > 0 && gate.AutomaticAllowed;
    internal string[] ReplyVoices() => StageMashWardrobe.ContactSounds(role) && CanStartAutomatic
        ? dialogue.Offer(clips.Keys, timeline.Elapsed) : [];
    internal event Action? LibraryChanged;

    private void ReadingChanged(object? sender, EventArgs args) =>
        gate.SetReading(reading?.State is SpeechPlaybackState.Preparing or SpeechPlaybackState.Playing);

    internal void Select(ActiveRoleState? target, bool enabled)
    {
        // Only the locally verified pilots have the correlated V5 drawing contract.
        if (!enabled || !StageMashWardrobe.HasVoice(target)) target = null;
        if (role == target) return;
        // The two complete outfits share one verified local voice bank and cooldown clock.
        // Stop the old visual cue, not the shared audio catalog or anti-spam history.
        if (StageMashWardrobe.ContactSounds(role) && StageMashWardrobe.ContactSounds(target))
        {
            Stop();
            role = target;
            return;
        }
        Stop();
        loading?.Cancel();
        loading?.Dispose();
        loading = null;
        role = target;
        foreach (var clip in clips.Values) clip.Dispose();
        clips.Clear();
        last.Clear();
        touches.Reset();
        if (target is not null)
        {
            loading = new();
            _ = LoadAsync(loading.Token);
        }
        else LibraryChanged?.Invoke();
    }

    private async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var verified = await library.LoadAsync(token);
            if (token.IsCancellationRequested) return;
            if (StageMashWardrobe.ContactSounds(role))
            {
                var extra = await library.LoadDialogueAsync(token);
                if (token.IsCancellationRequested) return;
                foreach (var pair in extra) verified.Add(pair.Key, pair.Value);
            }
            foreach (var (id,audio) in verified)
            {
                var player = await StageVoiceClip.PreloadAsync(audio, token);
                if (token.IsCancellationRequested) { player?.Dispose(); return; }
                if (player is not null) clips.Add(id,player);
            }
            log.LogInformation("Stage voice {TimeUtc} {Phase} {Count}", DateTimeOffset.UtcNow, "library.verified", Count);
            LibraryChanged?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal void Stop(bool stopReading = false)
    {
        gate.Stop();
        current = default;
        CurrentClip = null;
        speaking = false;
        mouth = 0;
        if (stopReading) reading?.Stop();
    }

    internal bool TryReact(string id, ActiveRoleState? target, int volume, long expectedGeneration,
        bool automatic, bool emotional = false, string? correlation = null)
    {
        if (volume is < 1 or > 100 || role != target || !clips.TryGetValue(id, out var audio)) return false;
        if (PersonalDialogueVoice.IsClip(id) && (!StageMashWardrobe.ContactSounds(role) ||
            !automatic || emotional || !dialogue.Available(id, timeline.Elapsed))) return false;
        var full = StageMashWardrobe.FullInteractions(role);
        if (!full && id is "M07" or "M10" or "M13" or "M15" or "M16" or "M19" or "M21" or "M24" or "M29" or "M35")
            return false;
        var group = emotional ? "emotion" : id switch
        {
            "M01" or "M08" => "touch", "M15" or "M16" => "lift",
            "M18" or "M19" or "M21" when full => "landing",
            "M07" or "M13" => "shy", _ => id
        };
        var cooldown = group switch
        {
            "touch" => 2500, "M23" => 3000, "M03" => 60000, "M22" => 4000,
            "lift" or "landing" or "M35" or "M24" => 2500, "shy" => 60000,
            "emotion" => 3000, "M36" or "M37" or "M40" => 15000, _ => 0
        };
        if (last.TryGetValue(group, out var at) && Stopwatch.GetElapsedTime(at).TotalMilliseconds < cooldown)
            return false;
        bool Recent(string key, int seconds) => last.TryGetValue(key, out var t) &&
            Stopwatch.GetElapsedTime(t) < TimeSpan.FromSeconds(seconds);
        if (id == "M35" && Recent("M32", 5)) return false;
        if (!gate.TryStart(out var token, expectedGeneration, automatic)) return false;
        if (group == "touch" && StageMashWardrobe.TouchVariations(role))
        {
            if (touches.Pick(id, timeline.Elapsed, full) is not { } take)
            {
                gate.End(token, played: false);
                return false;
            }
            if (take == "M07" && Recent("shy", 60)) take = "M04";
            if (clips.TryGetValue(take, out var variation)) (id, audio) = (take, variation);
        }
        current = token;
        CurrentClip = id;
        speaking = false;
        mouth = 0;
        _ = PlayAsync(id, group, audio, volume / 100d, token, correlation);
        return true;
    }

    private async Task PlayAsync(string id, string group, StageVoiceClip audio, double volume, CancellationToken token,
        string? correlation)
    {
        var started = Stopwatch.GetTimestamp();
        var opened = false;
        var spoken = PersonalDialogueVoice.IsClip(id);
        void Trace(string phase) => log.LogInformation("Stage voice {TimeUtc} {Clip} {Phase} {ElapsedMs} {RequestHash}",
            DateTimeOffset.UtcNow, spoken ? "dialogue" : id, phase, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds, correlation);
        Trace("play.request");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(200);
        void Observe(double level)
        {
            if (current != token || deadline.IsCancellationRequested) return;
            if (!opened)
            {
                opened = true;
                last[group] = Stopwatch.GetTimestamp();
                if (id == "M07") last["shy"] = last[group];
                if (spoken) dialogue.Started(id, timeline.Elapsed);
                deadline.CancelAfter(TimeSpan.FromSeconds(spoken ? 5 : 4));
                Trace("play.opened");
            }
            if (!spoken && id is not ("M32" or "M22" or "M03" or "M36" or "M37" or "M40" or "M24" or "M29" or "M35" or "M13")) return;
            speaking = true;
            mouth = spoken || id is "M32" or "M36" or "M40" or "M24" or "M29" or "M35" ? level : Math.Min(.27, level);
        }
        try
        {
            await audio.PlayAsync(volume, Observe, deadline.Token);
            Trace("play.ended");
        }
        catch (OperationCanceledException) { Trace(token.IsCancellationRequested ? "play.cancelled" : "play.timeout"); }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException) { Trace("play.failed"); }
        finally
        {
            gate.End(token, played: opened);
            if (current == token) { current = default; CurrentClip = null; speaking = false; mouth = 0; }
        }
    }

    public void Dispose()
    {
        if (reading is not null) reading.StateChanged -= ReadingChanged;
        loading?.Cancel();
        loading?.Dispose();
        Stop();
        foreach (var clip in clips.Values) clip.Dispose();
        clips.Clear();
    }
}
