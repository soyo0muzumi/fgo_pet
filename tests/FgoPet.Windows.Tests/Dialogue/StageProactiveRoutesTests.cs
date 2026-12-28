using System.Text.Json;
using System.Windows.Threading;
using FgoPet.App.Bootstrap;
using FgoPet.App.Runtime;
using FgoPet.App.Speech;
using FgoPet.App.Stage;
using FgoPet.Core.Portraits;
using FgoPet.Core.Speech;
using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Lifecycle;
using FgoPet.Kernel.Presentation;
using FgoPet.Plugin.DesktopContext;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.Speech.Settings;
using FgoPet.StageRpc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FgoPet.Windows.Tests.Dialogue;

public sealed class StageProactiveRoutesTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long GetTimestamp() => now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(int seconds) => now = now.AddSeconds(seconds);
    }

    private sealed class Channel : IStageRpcAdapterChannel
    {
        public StageAdapterConnection Adapter { get; } = new("fixture", "Fixture", "1", "hermes", StageAdapterTier.L3,
            new(true, true, true, true, new(true, true), true, true, true, true, null, true, true), null, null);
        public bool IsConnected => true;
        internal readonly List<(string Id, string Outcome)> Acks = [];
        public bool TryPublish(string action, object payload)
        {
            if (action == "ambient.proactive_ack" && payload is StageProactiveAcknowledgement ack)
                Acks.Add((ack.ProactiveId, ack.Outcome));
            return true;
        }

        public Task<StageRpcResult> RequestAsync(string action, object payload, CancellationToken cancellationToken = default) =>
            Task.FromResult(StageRpcResult.Success(JsonSerializer.SerializeToElement(new { turns = Array.Empty<object>() })));
    }

    private sealed class SilentPlayer : ISpeechAudioPlayer
    {
        internal readonly List<CancellationToken> Started = [];
        public Task PlayAsync(SpeechSynthesisResult audio, SpeechPlaybackOptions options,
            CancellationToken cancellationToken = default)
        {
            Started.Add(cancellationToken);
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        public void Stop() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task Reading_wins_over_proactive_narration_and_retired_letters_cannot_silence_a_new_reply()
    {
        await StaRunner.RunAsync(async () =>
        {
            const string roleId = "fixture.voice";
            await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
            var runtime = provider.GetRequiredService<AppRuntime>();
            runtime.SetActiveRole(new(roleId, "casual", "1", "fixture"));
            var audio = new SilentPlayer();
            var clock = new Clock();
            var animation = new StageAnimationCoordinator(clock);
            var cache = new StageAudioCache(provider.GetRequiredService<AppPaths>().StorageRoot);
            var gate = provider.GetRequiredService<StageVoiceGate>();
            using var routes = new StagePerformanceRoutes(runtime, Dispatcher.CurrentDispatcher,
                provider.GetRequiredService<CompanionPresentation>(), provider.GetRequiredService<ISpeechSettingsStore>(),
                provider.GetRequiredService<ProcessLifetime>(), animation,
                cache, new StageAudioMouthPlayer(cache, audio), () => true, gate);
            var interrupted = new List<string>();
            routes.SpeechInterrupted += report => interrupted.Add(JsonSerializer.SerializeToElement(report)
                .GetProperty("speechId").GetString()!);
            var adapter = new StageAdapterConnection("test", "Test", "1.0", "test", StageAdapterTier.L2,
                new(true, true, true, false, null, false, false, false, true, new(true, false, false, false)),
                null, null);
            async Task Speak(string speechId, bool invitation = true)
            {
                clock.Advance(4); // Each accepted performance has its own three-second slot.
                var response = await routes.ExecuteAsync(new StageRpcRequest("stage.perform", JsonSerializer.SerializeToElement(new
                {
                    roleId, correlationId = speechId, emotion = "happy",
                    speech = new { speechId, format = "pcm_s16le_24k", audioBase64 = Convert.ToBase64String(new byte[960]) }
                }), adapter), default, invitation ? () => true : null);
                Assert.True(response.Ok);
                Assert.True(JsonSerializer.SerializeToElement(response.Data).GetProperty("accepted").GetBoolean());
            }

            await Speak("opening");
            Assert.False(Assert.Single(audio.Started).IsCancellationRequested);
            animation.SetMouthLevel(.65);
            gate.SetReading(true);
            Assert.True(audio.Started[0].IsCancellationRequested);
            await routes.DrainAsync();
            Assert.Equal(0, routes.Snapshot.MouthLevel);
            await Speak("blocked");
            await routes.DrainAsync();
            Assert.Single(audio.Started);
            Assert.Equal(new[] { "opening", "blocked" }, interrupted);
            gate.SetReading(false);
            await Speak("dismissed");
            routes.EndInvitation();
            Assert.True(audio.Started[1].IsCancellationRequested);
            await routes.DrainAsync();
            await Speak("older");
            await Speak("reply", invitation: false);
            Assert.True(audio.Started[2].IsCancellationRequested);
            animation.SetMouthLevel(.42);
            routes.EndInvitation();
            Assert.Equal(.42, routes.Snapshot.MouthLevel);
            Assert.False(audio.Started[3].IsCancellationRequested);
            routes.StopSpeech();
            await routes.DrainAsync();
            Assert.True(audio.Started[3].IsCancellationRequested);
            Assert.False(gate.Occupied);
            Assert.Equal(new[] { "opening", "blocked", "dismissed", "older", "reply" }, interrupted);
        });
    }

    [Fact]
    public async Task Personal_acknowledgements_follow_the_visible_item_and_the_connection_that_owns_it()
    {
        await StaRunner.RunAsync(async () =>
        {
            const string role = "fixture.proactive";
            var desktop = new DesktopActivity(false, false, false, true);
            var clock = new Clock();
            var services = new ServiceCollection().AddFgoPet([]);
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<Func<DesktopActivity>>(() => desktop);
            services.AddSingleton(provider => ActivatorUtilities.CreateInstance<StageProactiveRoutes>(provider,
                Dispatcher.CurrentDispatcher, provider.GetRequiredService<FocusDesktopPlugin>(), true));
            await using var provider = services.BuildServiceProvider();
            var runtime = provider.GetRequiredService<AppRuntime>();
            runtime.SetActiveRole(new(role, "casual", "1", "fixture"));
            var bridge = provider.GetRequiredService<CompanionStageBridge>();
            var routes = provider.GetRequiredService<StageProactiveRoutes>();
            var sender = new Channel();
            await bridge.OnConnectedAsync(sender, default);
            async Task<string> Offer(string id, Channel? origin = null)
            {
                var from = origin ?? sender;
                var response = await routes.ExecuteAsync(new StageRpcRequest("stage.propose_proactive",
                    JsonSerializer.SerializeToElement(new { proactiveId = id, roleId = role, text = "fixture", ttlSeconds = 30 }),
                    from.Adapter, Channel: from), default);
                return response.Ok ? JsonSerializer.SerializeToElement(response.Data).GetProperty("outcome").GetString()!
                    : response.Error!.Code;
            }

            Assert.Equal("queued_cue", await Offer("one"));
            var first = Assert.IsType<string>(routes.BubbleTicket);
            Assert.Equal("queued_cue", await Offer("one"));
            Assert.False(routes.ConfirmPresentation(first, "held", true));
            Assert.False(routes.CanCall);
            Assert.True(routes.ConfirmPresentation(first, "visible", false));
            Assert.False(routes.CanCall);
            Assert.False(routes.ConfirmPresentation(first, "visible", false));
            Assert.False(routes.ConfirmPresentation(first, "held", false));
            Assert.True(routes.ConfirmPresentation(first, "held", true));
            Assert.True(routes.CanCall);
            Assert.NotNull(routes.TakeBubble("one", false));
            Assert.False(routes.ConfirmPresentation(first, "held", true));
            Assert.Equal(new[] { ("one", "queued_cue"), ("one", "queued_cue"), ("one", "spoken") }, sender.Acks);

            clock.Advance(61);
            Assert.Equal("queued_cue", await Offer("unseen"));
            var late = routes.BubbleTicket!;
            clock.Advance(31);
            Assert.False(routes.ConfirmPresentation(late, "visible", true));
            Assert.Null(routes.Bubble);
            Assert.Equal(("unseen", "expired"), sender.Acks[^1]);
            Assert.Equal("expired", await Offer("unseen"));

            clock.Advance(61);
            desktop = desktop with { RecentInput = true };
            Assert.Equal("queued_cue", await Offer("held"));
            Assert.Null(routes.Bubble);
            desktop = desktop with { RecentInput = false };
            routes.Tick();
            Assert.True(routes.ConfirmPresentation(routes.BubbleTicket!, "visible", false));
            clock.Advance(31);
            routes.Tick();
            Assert.Equal(("held", "ignored"), sender.Acks[^1]);
            Assert.DoesNotContain(sender.Acks, a => a.Id == "unseen" && a.Outcome is "spoken" or "ignored");

            clock.Advance(61);
            Assert.Equal("queued_cue", await Offer("reused"));
            var stale = routes.BubbleTicket!;
            var old = sender;
            sender = new Channel();
            await bridge.OnConnectedAsync(sender, default);
            Assert.False(routes.ConfirmPresentation(stale, "visible", false));
            Assert.Empty(sender.Acks);
            Assert.Equal("ROLE_SWITCH_BLOCKED", await Offer("reused", old));
            Assert.Equal("queued_cue", await Offer("reused"));
            Assert.NotEqual(stale, routes.BubbleTicket);
            Assert.False(routes.ConfirmPresentation(stale, "visible", true));
            desktop = desktop with { SuppressNotifications = true };
            Assert.False(routes.ConfirmPresentation(routes.BubbleTicket!, "visible", false));
            Assert.Equal(new[] { ("reused", "queued_cue"), ("reused", "expired") }, sender.Acks);

            clock.Advance(61);
            desktop = desktop with { SuppressNotifications = false };
            var prefs = provider.GetRequiredService<StageR4PreferenceStore>();
            var before = prefs.Current;
            try
            {
                Assert.True(prefs.TryUpdate(p => p with { ProactiveRemind = "silent" }));
                Assert.Equal("expired", await Offer("journal"));
                Assert.Null(routes.BubbleTicket);
                Assert.Equal(("journal", "expired"), sender.Acks[^1]);
                Assert.Single(bridge.ReadJournal("diary"));
            }
            finally { Assert.True(prefs.TryUpdate(_ => before)); }
        });
    }
}
