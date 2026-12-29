using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FgoPet.App.Bootstrap;
using FgoPet.App.Focus;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.App.Windowing;
using FgoPet.Core.Focus;
using FgoPet.Plugin.DesktopContext;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.StageRpc;
using FgoPet.Speech.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Windowing;

public sealed partial class StageR4DesktopWebTests
{
    // Only the isolated trial clock is accelerated. All Focus commands and commits go
    // through the same local routes as the watch, including the completion signal.
    private sealed class TrialClock : TimeProvider
    {
        private long offset;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref offset));
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => TimeProvider.System.GetElapsedTime(0).Ticks + Interlocked.Read(ref offset);
        internal void Advance() => Interlocked.Add(ref offset, TimeSpan.FromMinutes(5).Ticks);
    }

    // Sample all eligible moods in the isolated audition. Normal desktops
    // retain their low probability and the same speech and cooldown gates.
    private sealed class PreviewChance : Random
    {
        public override double NextDouble() => 0;
    }

    private sealed class TrialLetters(CompanionStageBridge bridge, StageProactiveRoutes proactive,
        AttachmentChannel channel, TrialClock clock, StageR4PreferenceStore prefs) : IStageRpcAdapterChannel
    {
        private string? question;
        internal bool Answered { get; private set; }
        public StageAdapterConnection Adapter { get; } = channel.Adapter with
        {
            Capabilities = channel.Adapter.Capabilities with { Voice = new(true,false,false,false) }
        };
        public bool IsConnected => true;
        public Task<StageRpcResult> RequestAsync(string action, object payload, CancellationToken cancellationToken=default) =>
            channel.RequestAsync(action,payload,cancellationToken);
        public bool TryPublish(string action, object payload)
        {
            if (action=="interaction.answer_ask")
            {
                Answered=true;
                _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(()=>Question(true));
            }
            return channel.TryPublish(action,payload);
        }
        internal void Reading(bool enabled) =>
            Assert.True(prefs.TryUpdate(p=>p with { VoiceEnabled=enabled }));
        private static string Id() => "trial_"+Guid.NewGuid().ToString("N");
        internal async Task Invite(int ttl = 90, bool narrate = false)
        {
            if (proactive.Bubble is not null) return;
            clock.Advance();
            var state = bridge.GetViewState();
            object? speech=null;
            if (narrate)
            {
                // Use a verified, already supplied recording as the in-process
                // adapter's short WAV. No synthesizer, network or user settings.
                var catalog=new StageInteractionVoiceLibrary(Path.GetDirectoryName(HandoffPackPath())!);
                var audio=(await catalog.LoadAsync(default))["M37"];
                speech=new { speechId=Id(),format="wav",audioBase64=Convert.ToBase64String(audio.WavBytes) };
            }
            var result = await proactive.ExecuteAsync(new("stage.propose-proactive",JsonSerializer.SerializeToElement(new
            {
                proactiveId=Id(),roleId=state.RoleId,ttlSeconds=ttl,emotion="shy",speech,
                text="前辈，要看看今天的简报吗？"
            }),Adapter,Channel:this),default);
            Assert.True(result.Ok,result.Error?.Code);
            Assert.NotNull(proactive.Bubble);
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.proposal",result="delivered"}));
        }
        internal async Task Question(bool end=false)
        {
            if (end && question is null) return;
            if(!end) Answered=false;
            var state=bridge.GetViewState();
            var runId=question ??= Id();
            var payload=JsonSerializer.SerializeToElement(new {
                roleId=state.RoleId, letterId=state.ActiveLetterId, runId, requestId=Id(), revision=1,
                title="午后休息", expiresAtUtc=DateTimeOffset.UtcNow.AddMinutes(3),
                questions=new[]{new { questionId="tea", prompt="前辈，休息时想喝什么？", options=new[]{"红茶","咖啡"} }}
            });
            foreach(var type in end ? new[]{"turn.completed"} : new[]{"turn.started","turn.ask"})
            {
                var result=await bridge.ExecuteAsync(new(type,payload,Adapter,Channel:this),default);
                Assert.True(result.Ok,result.Error?.Code);
                Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase=type,result="accepted"}));
            }
            if(end)question=null;
        }
    }

    private sealed class QuietPilotSpeech : ISpeechSettingsStore
    {
        private SpeechSettings settings = new(SpeechSettings.Defaults.Connection with { Volume=0 });
        public SpeechSettings Load() => settings;
        public void Save(SpeechSettings value) => settings = new(value.Connection with { Volume=0 });
    }

    private static T PilotField<T>(object owner,string name) =>
        (T)owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!;

    private sealed class VoiceTrace : ILogger<StageInteractionVoice>, ILogger<StageR4Desktop>
    {
        public bool Quiet { get; init; }
        public readonly ConcurrentQueue<string> Effects = new();
        public readonly ConcurrentQueue<string> FinishedEffects = new();
        public readonly ConcurrentQueue<string> Ducked = new();
        public readonly ConcurrentQueue<string> Opened = new();
        public readonly ConcurrentQueue<string> Ended = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> fields) return;
            var data = fields.ToDictionary(x=>x.Key,x=>x.Value);
            if (data.GetValueOrDefault("Code") is string code)
            {
                if (data.GetValueOrDefault("Phase") is not string phase || !phase.StartsWith("foley.",StringComparison.Ordinal)) return;
                Console.WriteLine(JsonSerializer.Serialize(new { time=DateTimeOffset.UtcNow,phase,clip=code }));
                if (phase=="foley.duck") Ducked.Enqueue(code);
                if (phase=="foley.ended") FinishedEffects.Enqueue(code);
                if (phase is "foley.play" or "foley.duck") Effects.Enqueue(code);
                return;
            }
            Console.WriteLine(JsonSerializer.Serialize(new { time=DateTimeOffset.UtcNow,
                phase=data.GetValueOrDefault("Phase"), clip=data.GetValueOrDefault("Clip"),
                count=data.GetValueOrDefault("Count"), ms=data.GetValueOrDefault("ElapsedMs") }));
            if (data.GetValueOrDefault("Phase") is "play.opened" && data.GetValueOrDefault("Clip") is string clip)
                Opened.Enqueue(clip);
            if (data.GetValueOrDefault("Phase") is "play.ended" && data.GetValueOrDefault("Clip") is string ended)
                Ended.Enqueue(ended);
        }
    }

    // Hosted Windows runners need not provide a working native audio decoder or
    // output device. Keep the actual packaged PCM files, WebView routing, cue
    // lifecycle and volume assertions; substitute only the native media endpoint.
    private sealed class DeterministicFoleyPlayer : IStageFoleyPlayer
    {
        public event EventHandler? MediaOpened;
        public event EventHandler<ExceptionEventArgs>? MediaFailed { add { } remove { } }
        public event EventHandler? MediaEnded;
        public bool IsMuted { get; set; }
        public double Volume { get; set; }
        public TimeSpan Position { get; set; }

        private TimeSpan duration;
        private int generation;

        internal static TimeSpan ReadDuration(string path)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            Assert.Equal(0x46464952u, reader.ReadUInt32()); // RIFF
            Assert.Equal(reader.BaseStream.Length - 8, (long)reader.ReadUInt32());
            Assert.Equal(0x45564157u, reader.ReadUInt32()); // WAVE
            Assert.Equal(0x20746d66u, reader.ReadUInt32()); // fmt
            Assert.Equal(16u, reader.ReadUInt32());
            Assert.Equal((ushort)1, reader.ReadUInt16()); // PCM
            Assert.Equal((ushort)1, reader.ReadUInt16()); // mono
            Assert.Equal(44100u, reader.ReadUInt32());
            Assert.Equal(88200u, reader.ReadUInt32());
            Assert.Equal((ushort)2, reader.ReadUInt16());
            Assert.Equal((ushort)16, reader.ReadUInt16());
            Assert.Equal(0x61746164u, reader.ReadUInt32()); // data
            var dataBytes = reader.ReadUInt32();
            Assert.Equal(reader.BaseStream.Length - reader.BaseStream.Position, (long)dataBytes);
            Assert.True(dataBytes > 0 && dataBytes % 2 == 0);
            Assert.InRange(dataBytes / 88200d, .1, .3);
            return TimeSpan.FromSeconds(dataBytes / 88200d);
        }

        public void Open(Uri source)
        {
            Stop();
            Assert.True(source.IsFile);
            duration = ReadDuration(source.LocalPath);
            MediaOpened?.Invoke(this, EventArgs.Empty);
        }

        public void Play() => _ = CompleteAsync(++generation);

        private async Task CompleteAsync(int current)
        {
            await Task.Delay(duration - Position);
            if (current != generation) return;
            Position = duration;
            MediaEnded?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            generation++;
            Position = TimeSpan.Zero;
        }

        public void Close() => Stop();
    }

    private static void MuteEffects(Dictionary<string,IStageFoleyPlayer> effects)
    {
        foreach (var player in effects.Values)
        {
            player.IsMuted=true;
            player.MediaOpened+=(_,_)=>player.IsMuted=true;
        }
    }

    [Fact]
    public Task FoleySurfaces_PlayOnlyLocalCues_AndRemainIndependentOfSpeech() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var events = new VoiceTrace { Quiet=true };
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<ILogger<StageR4Desktop>>(events);
        // Local audio-capable hosts can exercise the very same surface assertions
        // through native WPF playback; hosted CI uses the deterministic endpoint.
        if (Environment.GetEnvironmentVariable("FGO_PET_FOLEY_NATIVE") != "1")
            services.AddSingleton<Func<IStageFoleyPlayer>>(() => new DeterministicFoleyPlayer());
        services.AddSingleton<ISpeechSettingsStore>(new QuietPilotSpeech());
        services.AddSingleton<Func<DesktopActivity>>(()=>new DesktopActivity(false,false,false,true));
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var runtime=provider.GetRequiredService<AppRuntime>();
        runtime.SetActiveRole(new("official.mash.paladin","paladin","1.0.26","mash_kyrielight"));
        var prefs=provider.GetRequiredService<StageR4PreferenceStore>();
        Assert.True(prefs.TryUpdate(p=>p with { EffectsVolume=60,VoiceEnabled=false,InteractionVoiceEnabled=false,ReduceMotion=false }));
        var desktop=(StageR4Desktop)provider.GetRequiredService<IDesktopAppUi>();
        Assert.Equal(15, StageFoley.Files.Count());
        foreach (var clip in StageFoley.Files)
            DeterministicFoleyPlayer.ReadDuration(Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip));
        desktop.ShowPortrait();
        var effects=PilotField<Dictionary<string,IStageFoleyPlayer>>(desktop,"effects");
        Assert.Equal(15, effects.Count);
        MuteEffects(effects);
        var drawer=await Web(()=>desktop.DrawerWindow,"desk-drawer-r4");
        await Until(()=>Task.FromResult(PilotField<HashSet<IStageFoleyPlayer>>(desktop,"readyEffects").Count==15),"effect bank");
        Assert.All(effects.Values,p=>Assert.True(p.IsMuted));
        async Task Sound(WebView2CompositionControl surface,string? cue,string name)
        {
            await Task.Delay(260);
            events.FinishedEffects.Clear();
            await Command(surface,"prop.sound",cue is null ? new {} : new { cue });
            await Until(()=>Task.FromResult(events.FinishedEffects.Contains(name+".wav")),name+" ended");
        }
        async Task Denied(WebView2CompositionControl surface,string payload)
        {
            await Js(surface,"window.rejectedCue=null;StageHost.call('prop.sound',"+payload+").then(()=>window.rejectedCue=false,()=>window.rejectedCue=true)");
            await Until(()=>Bool(surface,"window.rejectedCue===true"),"invalid effect rejected");
        }
        await Denied(drawer,"{cue:'land'}");
        var pet=await Web(()=>desktop.PetStageWindow,"pet-stage-r4");
        await Denied(pet,"{cue:'grip',sessionId:'stale'}");
        var entries=Enumerable.Range(0,5).Select(i=>JsonSerializer.SerializeToElement(new {
            id=$"qa_diary_{i}",roleId="official.mash.paladin",chapter="diary",title=$"QA diary {i}",
            bodyMarkdown=string.Concat(Enumerable.Repeat("A synthetic page for the isolated audio test. ",12)),
            updatedAtUtc=DateTimeOffset.UtcNow.AddDays(-i)
        })).ToArray();
        new StageOfflineMirrors(state.Root).ReplaceJournal("official.mash.paladin",entries);
        await Open(drawer,"journal");
        var journal=await Web(()=>desktop.PropWindow(DeskPropKind.Journal),"journal-diary-v5");
        // The contact sound belongs to the animated page turn. Hosted Windows
        // can report reduced motion even with the app preference switched off.
        // Exercise the animation path explicitly in this isolated WebView.
        await journal.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            """{"features":[{"name":"prefers-reduced-motion","value":"no-preference"}]}""");
        await Until(()=>Bool(journal,"!StageHost.motion.matches"),"journal normal motion");
        await Sound(journal,"cover","book-cover");
        await Sound(journal,"page","paper-turn");
        await Until(()=>Bool(journal,"document.documentElement.dataset.readerStatus==='loaded'"),"journal data loaded");
        await Js(journal,"if(document.querySelector('#book-stage').dataset.mode==='closed')document.querySelector('#clasp-open-hit').click()");
        const string readyToTurn = "StageHost.visible && !document.hidden && !StageHost.motion.matches && "+
            "document.documentElement.dataset.readerStatus==='loaded' && document.querySelector('#book-stage').dataset.mode==='open' && "+
            "!document.querySelector('#card-lightbox').open && "+
            "['#next-page-hit','#prev-page-hit'].some(s=>{const b=document.querySelector(s);return b&&!b.hidden&&!b.disabled})";
        await Until(()=>Bool(journal,readyToTurn),"actual page turn enabled");
        await Until(()=>Task.FromResult(PilotField<IStageFoleyPlayer?>(desktop,"propSound") is null),"previous journal contact finished");
        events.Effects.Clear(); events.FinishedEffects.Clear();
        await Js(journal,"window.qaFoleyPageBefore=document.querySelector('#page-left').textContent+'|'+document.querySelector('#page-right').textContent; "+
            "['#next-page-hit','#prev-page-hit'].map(s=>document.querySelector(s)).find(b=>b&&!b.hidden&&!b.disabled).click()");
        await Until(()=>Bool(journal,"document.querySelector('#book-stage').dataset.mode==='open' && "+
            "window.qaFoleyPageBefore!==document.querySelector('#page-left').textContent+'|'+document.querySelector('#page-right').textContent"),"actual journal page changed");
        await Until(()=>Task.FromResult(events.Effects.Contains("paper-turn.wav") &&
            events.FinishedEffects.Contains("paper-turn.wav")),"real journal page click sound");
        Console.WriteLine("QA_REAL_JOURNAL_PAGE_OK");
        await Open(drawer,"letter");
        var letter=await Web(()=>desktop.PropWindow(DeskPropKind.Letter),"chat-envelope-r4");
        await Denied(letter,"{cue:'../stamp.wav'}");
        await Denied(letter,"{cue:3}");
        await Sound(letter,"fold","paper-fold");
        await Sound(letter,"stamp","stamp");
        await Sound(letter,"tear","paper-tear");
        await Open(drawer,"focus");
        var focus=await Web(()=>desktop.PropWindow(DeskPropKind.Focus),"focus-timer-r4");
        await Sound(focus,"button","brass-click");
        await Js(focus,"if(foldedProp)document.querySelector('#ruby').click()");
        await Until(()=>Bool(focus,"ready&&!busy&&focusStatus==='idle'"),"focus ready");
        await Task.Delay(300); events.FinishedEffects.Clear();
        await Js(focus,"columns.find(c=>c.step).slot.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowUp',bubbles:true}))");
        await Until(()=>Task.FromResult(events.FinishedEffects.Contains("brass-click.wav")),"real focus detent sound");
        Console.WriteLine("QA_REAL_FOCUS_DETENT_OK");
        await Open(drawer,"todo");
        var todo=await Web(()=>desktop.PropWindow(DeskPropKind.Todo),"todo-clipboard-r4");
        await Sound(todo,"clip","clip-snap");
        await Js(todo,"if(!TodoRig.open())document.querySelector('[data-act=clip]').click()");
        await Command(todo,"todo.create",new {title="QA isolated completion",priority="low",steps=Array.Empty<string>()});
        await Js(todo,"refreshItems().then(()=>render())");
        await Until(()=>Bool(todo,"!![...document.querySelector('#todo-overview').shadowRoot.querySelectorAll('button.check')].find(b=>b.getAttribute('aria-label')?.includes('QA isolated completion'))"),"todo checkbox");
        await Task.Delay(300); events.FinishedEffects.Clear();
        await Js(todo,"[...document.querySelector('#todo-overview').shadowRoot.querySelectorAll('button.check')].find(b=>b.getAttribute('aria-label')?.includes('QA isolated completion')).click()");
        await Until(()=>Task.FromResult(events.FinishedEffects.Contains("pencil-stroke.wav")),"real Todo completion sound");
        Console.WriteLine("QA_REAL_TODO_COMPLETION_OK");
        await Sound(todo,null,"pencil-stroke");
        await Sound(todo,"erase","eraser");
        using(provider.GetRequiredService<StageVoiceGate>().BeginSpeech())
        {
            await Sound(todo,"erase","eraser");
            Assert.Contains("eraser.wav",events.Ducked);
            Assert.Equal(.6*.55*.4,effects["eraser.wav"].Volume,4);
        }
        await Sound(todo,"erase","eraser");
        Assert.Equal(.6*.55,effects["eraser.wav"].Volume,4);
        runtime.SetActiveRole(new("official.mash.paladin","paladin","1.0.16","mash_kyrielight"));
        await Task.Delay(350);
        await Sound(todo,"clip","pencil-stroke");
    },TimeSpan.FromMinutes(2));

    internal static Task RunVoicePilot(bool smoke) => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var clock = new TrialClock();
        var events = new VoiceTrace { Quiet=smoke && Environment.GetEnvironmentVariable("FGO_PET_PILOT_QUIET")=="1" };
        var version=HandoffPackVersion();
        var full=version is "1.0.25" or "1.0.26";
        var social=full || version is "1.0.23" or "1.0.24";
        var services = new ServiceCollection().AddFgoPet([]);
        if (social) services.AddSingleton<Random>(new PreviewChance());
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<ILogger<StageInteractionVoice>>(events);
        if (events.Quiet) services.AddSingleton<ISpeechSettingsStore>(new QuietPilotSpeech());
        if (version=="1.0.26") services.AddSingleton<ILogger<StageR4Desktop>>(events);
        services.AddSingleton(new StageInteractionVoiceLibrary(Path.GetDirectoryName(HandoffPackPath())!));
        var sensor = new DesktopSensor();
        bool manualTrial = false, suppressed = false;
        bool manualRest = false, manualLetter = false;
        StageRestCycle? restDemo = null;
        services.AddSingleton<Func<DesktopActivity>>(() =>
        {
            if (smoke) return new DesktopActivity(false, false, false, true);
            var sample = sensor.Sample();
            // A guide click is part of an explicit demo. Keep real input visible
            // for the automatic idle timer whenever the demo has ended.
            if (restDemo?.Goal == RestGoal.Stand) manualRest = false;
            if (version=="1.0.23" || manualRest || manualLetter)
                sample = sample with { RecentInput = false, IdleResumed = false };
            suppressed = sample is { Available: true, SuppressNotifications: true };
            return manualTrial ? sample with { SuppressNotifications = false } : sample;
        });
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        Assert.Contains(version,new[] { "1.0.17", "1.0.18", "1.0.19", "1.0.20", "1.0.21", "1.0.22", "1.0.23", "1.0.24", "1.0.25", "1.0.26" });
        var daily=social || version=="1.0.22";
        var voiceCount=full ? 23 : social ? 13 : daily ? 10 : 5;
        var installed = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(),default);
        Assert.True(installed.Installed, installed.Failure?.Message);
        var prefs = provider.GetRequiredService<StageR4PreferenceStore>();
        Assert.True(prefs.TryUpdate(p=>p with { InteractionVoiceEnabled=true, InteractionVoiceVolume=65, VoiceEnabled=false }));
        if (version=="1.0.26") Assert.True(prefs.TryUpdate(p=>p with { EffectsVolume=65 }));
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin","paladin",version,"mash_kyrielight"));
        var desktop = (StageR4Desktop)provider.GetRequiredService<IDesktopAppUi>();
        var voice = provider.GetRequiredService<StageInteractionVoice>();
        var performance = provider.GetRequiredService<StagePerformanceRoutes>();
        var focus = provider.GetRequiredService<IFocusSessionService>();
        var plugin = provider.GetRequiredService<FocusDesktopPlugin>();
        await plugin.StartAsync(default);
        var channel = new AttachmentChannel();
        var bridge=provider.GetRequiredService<CompanionStageBridge>();
        var proactive=provider.GetRequiredService<StageProactiveRoutes>();
        var letters=new TrialLetters(bridge,proactive,channel,clock,prefs);
        restDemo = desktop.Rest;
        void DemoRest(RestGoal goal)
        {
            manualRest = true;
            desktop.Rest.Request(goal);
            proactive.Tick();
        }
        async Task DemoLetter()
        {
            manualLetter = true;
            try { await letters.Invite(); }
            finally { manualLetter = false; }
        }
        await bridge.OnConnectedAsync(social ? letters : channel,default);
        void MuteClips()
        {
            foreach (var clip in PilotField<Dictionary<string,StageVoiceClip>>(voice,"clips").Values)
                PilotField<MediaPlayer>(clip,"player").IsMuted=true;
        }
        if (events.Quiet) voice.LibraryChanged+=MuteClips;
        Assert.Equal(15, StageFoley.Files.Count());
        foreach (var clip in StageFoley.Files)
            DeterministicFoleyPlayer.ReadDuration(Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "shared-r4", "sfx", clip));
        desktop.ShowPortrait();
        var effects=PilotField<Dictionary<string,IStageFoleyPlayer>>(desktop,"effects");
        Assert.Equal(15, effects.Count);
        if (events.Quiet) MuteEffects(effects);
        var pet=await Web(()=>desktop.PetStageWindow,"pet-stage-r4");
        var drawer=await Web(()=>desktop.DrawerWindow,"desk-drawer-r4");
        // Loading the verified index precedes decoding sit, pat and cheek in order.
        // Report each milestone so a missing clip is distinct from a handoff failure.
        async Task Preload(string phase, string condition)
        {
            await Until(()=>Bool(pet,condition),phase);
            Console.WriteLine(JsonSerializer.Serialize(new { time=DateTimeOffset.UtcNow, phase, result="ready" }));
        }
        await Preload("pilot.index","performance.getEntriesByName('character.bundle','measure').length>0");
        await Preload("pilot.stand","!!model?.palette && !!model.images.clips.sit");
        await Preload("pilot.pat","!!model?.images.clips.head_pat");
        await Preload("pilot.cheek","!!model?.images.clips.poke_cheek");
        await Preload("pilot.handoff","!!pet.dataset.handoffDecodedCount && !!model?.images.clips.poke_cheek && !!model.palette");
        if (daily)
        {
            await Preload("pilot.nod","Object.keys(model.images.clips.nod||{}).length===96");
            await Preload("pilot.thinking","Object.keys(model.images.clips.thinking||{}).length===192");
            Assert.True(provider.GetRequiredService<StageRolePackData>().HasDailyMotions(provider.GetRequiredService<AppRuntime>().ActiveRole));
        }
        await Until(()=>Task.FromResult(voice.Count==voiceCount),"all preloaded clips");
        if (events.Quiet)
        {
            MuteClips();
            Assert.All(effects.Values,p=>Assert.True(p.IsMuted));
            Assert.Equal(0,provider.GetRequiredService<ISpeechSettingsStore>().Load().Connection.Volume);
        }
        if (social)
        {
            foreach (var (clip,count) in new[] { ("letter_enter",86),("holding_letter",72),("letter_exit",82),("greeting",64) })
                await Preload("pilot."+clip,$"Object.keys(model.images.clips.{clip}||{{}}).length==={count}");
            Assert.True(provider.GetRequiredService<StageRolePackData>().HasLetterMotions(provider.GetRequiredService<AppRuntime>().ActiveRole));
        }
        string? demoId=null, demoEtag=null;
        async Task DemoTodo(bool complete)
        {
            // The guide explicitly delegates one sample task in its temporary
            // database. Ordinary task creation and attachment drops are silent here.
            var local=new StageAdapterConnection("stage","Stage","1","local",StageAdapterTier.L1,
                new(true,false,false,false,null,false,false,false,false,null),null,null);
            var routes=provider.GetRequiredService<StageDeskKitRoutes>();
            var result=await routes.ExecuteAsync(complete
                ? new("todo.completion",JsonSerializer.SerializeToElement(new { completed=true,expectedEtag=demoEtag }),local,demoId)
                : new("todo.create",JsonSerializer.SerializeToElement(new { title="整理今天的试听笔记" }),local),default);
            Assert.True(result.Ok);
            if (complete) { demoId=demoEtag=null; return; }
            var data=JsonSerializer.SerializeToElement(result.Data,new JsonSerializerOptions(JsonSerializerDefaults.Web));
            demoId=data.GetProperty("id").GetString();
            demoEtag=data.GetProperty("etag").GetString();
            desktop.AcknowledgeTask();
        }
        async Task ShortFocus()
        {
            await Until(()=>Task.FromResult(voice.CanStartAutomatic),"automatic channel before focus");
            await Command(drawer,"focus.command",new { command="start",minutes=5 });
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='focus_work'"),"focus hold");
            await Task.Delay(1400);
            if(focus.Current.Status!=FocusStatus.Focusing)return;
            clock.Advance();
            focus.Tick();
        }
        if (smoke)
        {
            if (daily || version=="1.0.21")
            {
                var role = provider.GetRequiredService<AppRuntime>().ActiveRole;
                var pack = provider.GetRequiredService<StageRolePackData>();
                Assert.Equal(625, pack.FrontTurnDurationMs(role));
                Assert.Equal(7000, pack.AuthoredActionDurationMs(role, "head_pat", "once"));
                Assert.Equal(4250, pack.AuthoredActionDurationMs(role, "poke_cheek", "left"));
                Assert.True(await Bool(pet,"""
                    model.clips.sit.frames.length===130 &&
                    model.clips.sit.frames.every(f=>!!model.images.clips.sit[f.index])
                    """),"every standing and turning pose is decoded");
            }
            await Until(()=>Bool(pet,"pet.dataset.handoffReady==='true'"),"R10.1 ready");
            if (version=="1.0.26")
            {
                Assert.Equal(15,effects.Count);
                await Until(()=>Task.FromResult(PilotField<HashSet<IStageFoleyPlayer>>(desktop,"readyEffects").Count==15),"all effects decoded");
                await Js(drawer,"setExpanded(false,false);setExpanded(true)");
                await Until(()=>Task.FromResult(events.Effects.Contains("drawer-open.wav")),"slide open");
                await Task.Delay(320);
                await Js(drawer,"setExpanded(false)");
                await Until(()=>Task.FromResult(events.Effects.Contains("drawer-close.wav")),"slide closed");
                await Task.Delay(350);
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='loop'"),"ready after drawer");
            }
            await CheckPilot(pet,drawer,desktop,events,ShortFocus,voice,provider.GetRequiredService<StageVoiceGate>(),performance,version,letters,DemoTodo);
            if (version=="1.0.26")
            {
                foreach(var name in new[]{"hair-brush","shoe-land","paper-grip","paper-fold","paper-turn","sleeve","brass-click"})
                    Assert.Contains(name+".wav",events.Effects);
                Assert.NotEmpty(events.Ducked);
            }
            await Open(drawer, "settings");
            var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
            await Until(()=>Bool(settings, $$"""
                saved.MashProfile.interactionCount==={{voiceCount}} && document.querySelector('#interaction-volume')?.value==='65'
                && document.querySelector('[data-name=interactionVoiceEnabled]')?.getAttribute('aria-pressed')==='true'
                """), "voice settings ready");
            await Js(settings, """
                (()=>{const slider=document.querySelector('#interaction-volume');slider.value='38';
                slider.dispatchEvent(new Event('change',{bubbles:true}));})()
                """);
            await Until(()=>Task.FromResult(prefs.Current.InteractionVoiceVolume==38),"voice volume");
            await Until(()=>Bool(settings,"!saving && saved.MashProfile.interactionVoiceVolume===38"),"voice volume saved");
            if (version=="1.0.26")
            {
                Assert.True(await Bool(settings,"document.querySelector('#effects-volume')?.value==='65'"));
                await Js(settings,"(()=>{const s=document.querySelector('#effects-volume');s.value='72';s.dispatchEvent(new Event('change',{bubbles:true}));})()");
                await Until(()=>Bool(settings,"!saving && saved.MashProfile.effectsVolume===72"),"effects saved");
                Assert.Equal(72,prefs.Current.EffectsVolume);
                Assert.Equal(38,prefs.Current.InteractionVoiceVolume);
                await Js(settings,"document.querySelector('[data-name=effectsEnabled]').click()");
                await Until(()=>Bool(settings,"!saving && !saved.MashProfile.effectsEnabled"),"effects disabled");
                var count=events.Effects.Count;
                await Task.Delay(150);
                await Command(settings,"prop.sound");
                Assert.Equal(count,events.Effects.Count);
                await Command(settings,"settings.preferences",new { effectsEnabled=true,muteAll=true });
                await Command(settings,"prop.sound");
                Assert.Equal(count,events.Effects.Count);
                await Command(settings,"settings.preferences",new { muteAll=false });
                await Command(settings,"prop.sound");
                Assert.Equal(count+1,events.Effects.Count);
                Console.WriteLine(JsonSerializer.Serialize(new { time=DateTimeOffset.UtcNow,phase="pilot.foley",
                    decoded=effects.Count,played=events.Effects.Count,ducked=events.Ducked.Count,result="ok" }));
            }
            await Js(settings,"document.querySelector('[data-name=interactionVoiceEnabled]').click()");
            await Until(()=>Task.FromResult(!prefs.Current.InteractionVoiceEnabled && voice.Count==0),"unload disabled library");
            Assert.False(prefs.Current.VoiceEnabled);
            Assert.Equal(JsonValueKind.Undefined,channel.Sent.ValueKind);
            Console.WriteLine("V5_PILOT_OK");
        }
        else await PilotGuide(ShortFocus, voice, prefs, () => suppressed, value => manualTrial = value,
            performance,version,pet,letters,desktop,DemoRest,DemoLetter,DemoTodo);
        await plugin.StopAsync(default);
    },smoke ? TimeSpan.FromMinutes(7) : TimeSpan.FromHours(4));

    private static async Task CheckPilot(WebView2CompositionControl pet, WebView2CompositionControl drawer,
        StageR4Desktop desktop, VoiceTrace events, Func<Task> shortFocus, StageInteractionVoice voice, StageVoiceGate gate,
        StagePerformanceRoutes performance, string version, TrialLetters letters,Func<bool,Task> demoTodo)
    {
        async Task Check(string id)
        {
            await Until(()=>Task.FromResult(!events.Opened.IsEmpty),id+" playback");
            Assert.True(events.Opened.TryDequeue(out var actual));
            Assert.Equal(id,actual);
        }
        async Task Idle() => await Until(()=>Bool(pet,"['sit','idle'].includes(pet.dataset.state) && pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='loop'"),"rest");
        var full=version is "1.0.25" or "1.0.26";
        var social=full || version is "1.0.23" or "1.0.24";
        bool turns = social || version is "1.0.20" or "1.0.21" or "1.0.22";
        async Task Turn(string direction)
        {
            if (!turns) return;
            await Until(()=>Bool(pet,$"pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='turn_{direction}'"),direction);
            if (social || version is "1.0.21" or "1.0.22")
            {
                var count = direction == "front" ? 15 : 19;
                Assert.True(await Bool(pet,$"Math.abs(stance.duration-{count}*1000/24)<0.01"),direction+" duration");
                await Until(()=>Bool(pet,$$"""
                    pet.dataset.renderSegment==='turn_{{direction}}' &&
                    player.lastFrameMeta.index>model.clips.sit.segments.turn_{{direction}}.start_frame &&
                    player.lastFrameMeta.index<model.clips.sit.segments.turn_{{direction}}.end_frame
                    """),direction+" intermediate pose");
            }
            Assert.Empty(events.Opened);
        }
        async Task Capture(string name)
        {
            var dir=Path.GetDirectoryName(HandoffPackPath())!;
            using var stream=File.Create(Path.Combine(dir,name+".png"));
            await pet.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        async Task Touch(int px, int py, bool stroke, int pressMs=0)
        {
            var point = JsonSerializer.Deserialize<double[]>(await Js(pet,$$"""
                (()=>{const r=document.querySelector('#petCanvas').getBoundingClientRect();
                  return [r.x+r.width*{{px}}/512,r.y+r.height*{{py}}/512,innerWidth,innerHeight];})()
                """))!;
            var x=point[0];
            var y=point[1];
            var stage = Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow);
            Assert.True(stage.HitTestLocal(new Point(x*stage.ActualWidth/point[2], y*stage.ActualHeight/point[3])),
                $"native hit at {px}, {py}");
            Task Mouse(string type, int buttons) => pet.CoreWebView2.CallDevToolsProtocolMethodAsync(
                "Input.dispatchMouseEvent", JsonSerializer.Serialize(new {type,x,y,button="left",buttons,clickCount=1}));
            await Mouse("mousePressed",1);
            if (pressMs>0) await Task.Delay(pressMs);
            if (stroke)
            {
                x+=20;
                await Mouse("mouseMoved",1);
            }
            await Mouse("mouseReleased",0);
        }
        await Capture("stand");
        if (full)
        {
            performance.LocalAction("peek_side");
            try
            {
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='peek_side' && +pet.dataset.renderIndex<=14"),"looking aside");
                await Touch(250,82,false);
                await Check("M13");
                await Until(()=>Bool(pet,"speaking && pet.dataset.renderClip==='peek_side' && mouth!=='closed'"),"caught glancing");
                await Capture("caught");
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='sit'"),"finished glancing");
            }
            finally { performance.LocalAction(null); }
            await Idle();
        }
        if (social)
        {
            Task Pose(string clip, int first=1) => Until(()=>Bool(pet,
                $"pet.dataset.renderClip==='{clip}' && Number(pet.dataset.renderIndex)>={first}"),clip);
            if (full || version=="1.0.24")
            {
                void Milestone(string phase) => Console.WriteLine(JsonSerializer.Serialize(
                    new { time=DateTimeOffset.UtcNow, phase="rest."+phase, result="drawn" }));
                Assert.True(await Bool(pet,"!!restTrack && !model.images.clips.rest_lower"));
                desktop.Rest.Request(RestGoal.Nap);
                await Pose("tired_enter",40);
                await Capture("yawn");
                await Pose("tired_hold",18);
                await Capture("nap");
                await Pose("tired_hold",90);
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='tired_hold' && +pet.dataset.renderIndex<15"),"nap loop");
                Milestone("nap");
                await Touch(270,132,true);
                await Pose("tired_exit");
                await Idle();
                Assert.Empty(events.Opened);
                desktop.Rest.Request(RestGoal.Seat);
                await Pose("rest_lower",81);
                await Capture("lower");
                await Pose("rest_seat",40);
                await Capture("seated");
                await Task.Delay(2000);
                Assert.True(await Bool(pet,"pet.dataset.renderClip==='rest_seat'"));
                Milestone("seat");
                desktop.Rest.Request(RestGoal.Sleep);
                await Pose("rest_recline",52);
                await Capture("recline");
                await Pose("rest_sleep",48);
                await Capture("sleep");
                await P5CPerform(performance,null,"happy");
                await Task.Delay(3100);
                Assert.True(await Bool(pet,"pet.dataset.renderClip==='rest_sleep' && player.lastFrameMeta.face.pose.blink===1"));
                Assert.Empty(events.Opened);
                Milestone("sleep");
                await Touch(158,311,false);
                await Pose("rest_wake",12);
                await Check("M03");
                await Capture("peek");
                await Pose("rest_sleep");
                Milestone("resumed");
                await Touch(71,335,true);
                await Pose("rest_wake",20);
                await Touch(154,324,false);
                await Pose("rest_rise",42);
                await Capture("rise");
                await Pose("rest_stand",55);
                await Check("M36");
                await Capture("awake");
                await Idle();
                await Until(()=>Task.FromResult(events.Ended.Contains("M36")),"complete wake greeting");
                Assert.True(await Bool(pet,"!model.images.clips.rest_sleep && !model.images.clips.tired_hold"));
                Milestone("awake");
            }
            async Task CloseLetter()
            {
                var sheet=await Web(()=>desktop.PropWindow(DeskPropKind.Letter),"chat-envelope-r4");
                await Command(sheet,"window.close");
                await Until(()=>Task.FromResult(desktop.PropWindow(DeskPropKind.Letter)?.IsVisible!=true),"letter closed");
            }
            // A short spoken briefing can end before the letter reaches the
            // hold. The call must still be suppressed at the later draw cue.
            letters.Reading(true);
            await letters.Invite(narrate:true);
            if (events.Quiet)
                await Until(async()=>voice.Reading && await Bool(pet,"pet.dataset.renderClip==='letter_enter' && !speaking && mouth==='closed'"),"muted narration");
            else
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='letter_enter' && speaking && mouth!=='closed'"),"adapter audio");
            await Pose("holding_letter",18);
            Assert.False(voice.Reading);
            Assert.Empty(events.Opened);
            await Js(pet,"document.querySelector('#bubbleDismiss').click()");
            await Idle();
            letters.Reading(false);
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.narration",result="no_echo"}));
            await letters.Invite(2);
            await Pose("letter_enter",18);
            await Until(()=>Bool(pet,"bubble.hidden && letterTrack?.ending?.offer===false && pet.dataset.renderClip==='letter_enter'"),"expired pickup");
            await Idle();
            Assert.Empty(events.Opened);
            await letters.Invite();
            await Pose("letter_enter",16);
            await Js(pet,"document.querySelector('#bubbleOpen').click()");
            await Until(()=>Bool(pet,"letterTrack?.ending?.offer===false && pet.dataset.renderClip==='letter_enter'"),"early pickup");
            await Idle();
            await CloseLetter();
            Assert.Empty(events.Opened);
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.early",result="retracted"}));
            await letters.Invite();
            await Pose("letter_enter",50);
            await Capture("letter-pickup");
            Assert.Empty(events.Opened);
            await Check("M37");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='holding_letter' && speaking && mouth==='mouth_slight' && player.painter.track.weights[1]>.9"),"shy spoken call");
            await Capture("letter-wait");
            await Task.Delay(3450);
            Assert.True(await Bool(pet,"pet.dataset.renderClip==='holding_letter' && !bubble.hidden && !speaking"));
            Assert.Empty(events.Opened);
            await Js(pet,"document.querySelector('#bubbleOpen').click()");
            await Pose("letter_exit",22);
            await Capture("letter-offer");
            await Idle();
            await CloseLetter();
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.offer",result="opened"}));

            await letters.Question();
            await Pose("letter_enter",26);
            await Check("M40");
            await Until(()=>Bool(pet,"!report.hidden && speaking && mouth!=='closed'"),"question envelope");
            await Js(pet,"document.querySelector('#reportOpen').click()");
            await Pose("letter_exit",12);
            await Idle();
            Assert.False(letters.Answered);
            await CloseLetter();
            await letters.Question(true);
            Assert.Empty(events.Opened);
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.question",result="opened"}));

            using (gate.BeginSpeech())
            {
                await letters.Invite();
                await Pose("holding_letter",18);
                await Js(pet,"document.querySelector('#bubbleDismiss').click()");
                await Pose("letter_enter",70);
                await Capture("letter-retract");
            }
            await Idle();
            Assert.Empty(events.Opened);
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.retract",result="silent"}));
            await P5CPerform(performance,"greet_proactive","happy");
            await Turn("front");
            await Check("M36");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='greeting' && speaking && mouth!=='closed' && player.painter.track.weights[0]>.9"),"greeting envelope");
            await Pose("greeting",12);
            await Capture("wave");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='greeting' && pet.dataset.renderSegment==='exit'"),"wave exit");
            await Turn("back");
            await Idle();
            Assert.Empty(events.Opened);
        }
        if (full)
        {
            // An automatic glance runs inside idle. A normal click spans
            // several paints and must not cancel the glance before release.
            await Until(()=>Bool(pet,"allowFidgets && !speaking && emotion==='neutral'"),"free standing");
            await Js(pet,"""
                (()=>{const now=performance.now();
                  fidgetScheduler.active={clipId:'peek_side',startedAt:now,untilMs:now+4000};
                })()
                """);
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='peek_side' && +pet.dataset.renderIndex<=14"),"automatic glance");
            await Touch(250,82,false,140);
            await Check("M13");
            await Until(()=>Bool(pet,"speaking && pet.dataset.renderClip==='peek_side' && +pet.dataset.renderIndex>=45"),"automatic glance retained");
            await Idle();
            Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.glance",result="retained"}));
        }
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(desktop.PetStageWindow!,out var beforeStroke));
        await Js(pet,"""
          (()=>{
          pet.setPointerCapture=()=>{};
          window.pressHair=()=>{const r=document.querySelector('#petCanvas').getBoundingClientRect();
            pet.onpointerdown({button:0,screenX:100,screenY:100,clientX:r.x+r.width*250/512,clientY:r.y+r.height*58/512,pointerId:1});};
          window.slide=(x,y)=>pet.onpointermove({pointerId:1,buttons:1,screenX:x,screenY:y});
          window.letGo=()=>{pet.onpointerup({type:'pointerup',pointerId:1});pet.onclick({detail:1});};
          pressHair();slide(102,101);letGo();})()
          """);
        await Task.Delay(350);
        Assert.True(await Bool(pet,"pet.dataset.renderClip==='sit' && !authoredGrab"),"a tap is not a stroke");
        Assert.Empty(events.Opened);
        await Js(pet,"pressHair();slide(121,102);slide(80,101);slide(118,98)");
        await Turn("front");
        if (turns) await Capture("turn-front");
        await Check("M01");
        Assert.True(await Bool(pet,"!dragged && !authoredGrab && !!pointer"),"stroke before release");
        await Js(pet,"slide(82,99);letGo()");
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(desktop.PetStageWindow!,out var afterStroke));
        Assert.Equal(beforeStroke,afterStroke);
        if(version is "1.0.18" or "1.0.19" || turns)
        {
            Assert.True(await Bool(pet,"""
                pet.dataset.renderClip==='head_pat' && Number(pet.dataset.renderIndex)>=10 &&
                Number(pet.dataset.renderIndex)<=20 && !model.clips.head_pat.face_overlay?.enabled
                """),"M01 should play with the authored closed-eye smile");
            if (version == "1.0.19" || turns)
            {
                // The two 66-frame takes share timing and a smile. At peak bow
                // the dark closed eyelid is lower in the fixed 512px canvas.
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='head_pat' && Number(pet.dataset.renderIndex)>=15"),"forward bow");
                Assert.True(await Bool(pet,"""
                    (()=>{
                      const px=player.ctx.getImageData(270,172,44,38).data;
                      let count=0,sum=0;
                      for(let i=0;i<px.length;i+=4) if(px[i]<128 && px[i+3]>220){
                        count++;sum+=172+Math.floor(i/176);
                      }
                      return count>40 && sum/count>191 && Number(pet.dataset.renderIndex)<25;
                    })()
                    """),"head tilts down with the smile");
            }
            await Capture("pat-gentle");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='head_pat' && Number(pet.dataset.renderIndex)>=37"),"eyes reopen");
            await Capture("pat-bright");
        }
        await Turn("back");
        if (turns) await Capture("turn-back");
        await Idle();
        Assert.Empty(events.Opened);
        Assert.True(await Bool(pet,"player.painter.track.weights[0]===0"),"no smile after head pat");
        await Command(pet,"proactive.click",new {zone="cheek",side="left"});
        await Turn("front");
        await Check("M08");
        await Turn("back");
        await Idle();
        await Js(pet,"pressHair();slide(101,75);slide(100,-180)");
        await Turn("front");
        await Until(()=>Bool(pet,"pet.dataset.renderClip==='drag_head' && pet.dataset.grabPhase==='hold'"),"held by head");
        if (full)
        {
            await Check("M15");
            await Capture("lift-head");
            await Until(()=>Task.FromResult(!voice.Playing),"single lift");
        }
        await Js(pet,"pet.onpointerup({type:'pointerup'})");
        await Check("M18");
        Assert.True(await Bool(pet,"pet.dataset.grabPhase==='land' && player.lastFrameMeta.alpha_bounds_px[3]>=465"));
        await Idle();
        if (full)
        {
            await Until(()=>Task.FromResult(!voice.Playing),"landed");
            await demoTodo(false);
            await Check("M24");
            await Until(()=>Task.FromResult(!voice.Playing && voice.CanStartAutomatic),"accepted and automatic channel rested");
            await demoTodo(true);
            await Check("M35");
            await Until(()=>Bool(pet,"speaking && emotion==='happy' && mouth!=='closed'"),"task celebration");
            await Until(()=>Task.FromResult(!voice.Playing),"celebrated");
            foreach (var (zone,clip,lift,land) in new[] {
                ("hand","drag_hand","M16","M19"),("collar","drag_collar","M15","M21"),("leg","drag_leg","M16","M21") })
            {
                // Resolve a genuine hit from this standing frame, then exercise the
                // ordinary pointer handlers without moving the system cursor.
                Assert.True(await Bool(pet,$$"""
                    (()=>{
                      const r=document.querySelector('#petCanvas').getBoundingClientRect();
                      for(let y=60;y<470;y+=4)for(let x=120;x<380;x+=4){
                        const hit=PetInteraction.resolveHitZone(interactionConfig,x,y,player.lastFrameMeta,alphaBbox,renderedFacing,'drag');
                        if(hit.id!=='{{zone}}'||hit.tapZoneId==='head')continue;
                        pet.onpointerdown({button:0,screenX:100,screenY:100,clientX:r.x+r.width*x/512,clientY:r.y+r.height*y/512,pointerId:1});
                        slide(100,-180);return authoredGrab?.clipId==='{{clip}}';
                      }return false;
                    })()
                    """),zone+" grab");
                await Until(()=>Bool(pet,$"pet.dataset.renderClip==='{clip}' && pet.dataset.grabPhase==='hold' && !!player.lastFrameMeta.face?.data"),zone+" hold");
                await Check(lift);
                await Capture("lift-"+zone);
                await Until(()=>Task.FromResult(!voice.Playing),zone+" lifted");
                if (zone=="collar")
                {
                    await Js(pet,"[220,0,220,0,220,0].forEach(x=>slide(x,-180))");
                    await Until(()=>Bool(pet,"authoredGrab.shakes>=4 && !!model.images.clips.land_dizzy"),"shake");
                }
                await Js(pet,"letGo()");
                await Check(land);
                if (land=="M21")
                {
                    Assert.True(await Bool(pet,"player.lastFrameMeta.face.pose.dizzy>.2"));
                    await Capture("dizzy-"+zone);
                }
                await Idle();
                await Until(()=>Task.FromResult(!voice.Playing),zone+" settled");
                Assert.True(await Bool(pet,$"!model.images.clips.{clip} && !model.images.clips.land_dizzy"),zone+" released bitmaps");
                Assert.Empty(events.Opened);
                Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.grab",zone,lift,land,result="drawn"}));
            }
        }
        await Task.Delay(500);
        var native=desktop.PetStageWindow!;
        var rects=(Rect[])typeof(StageR4Desktop).GetField("petAttachmentRegions",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(desktop)!;
        var hit=rects.MaxBy(r=>r.Width*r.Height);
        var incoming=Path.Combine(Path.GetDirectoryName(HandoffPackPath())!,"sample.txt");
        if(!File.Exists(incoming)) await File.WriteAllTextAsync(incoming,"Pilot attachment");
        void Route(RoutedEvent type)
        {
            var ctor=typeof(DragEventArgs).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
            var point=native.TranslatePoint(new Point(hit.X+hit.Width/2,hit.Y+hit.Height/2),pet);
            var e=(DragEventArgs)ctor.Invoke(new object[]{new DataObject(DataFormats.FileDrop,new[]{incoming}),
                DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy,pet,point});
            e.RoutedEvent=type;
            pet.RaiseEvent(e);
            Assert.Equal(DragDropEffects.Copy,e.Effects);
        }
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        desktop.BeforeDroppedAttachmentRead=_=>release.Task;
        Route(DragDrop.PreviewDragOverEvent);
        await Until(()=>Bool(pet,"pet.dataset.handoffPhase==='drag'"),"file tracking");
        Route(DragDrop.PreviewDropEvent);
        await Until(()=>Bool(pet,"pet.dataset.handoffPhase==='pending'"),"pending receipt");
        Assert.Empty(events.Opened);
        release.SetResult();
        await Check("M23");
        await Until(()=>Bool(pet,"pet.dataset.handoffPhase==='idle'"),"file accepted");
        await Command(drawer,"focus.command",new {command="start",minutes=5});
        await Until(()=>Bool(pet,"pet.dataset.renderClip==='focus_enter'"),"enter");
        await Command(drawer,"focus.command",new {command="stop"});
        await Idle();
        Assert.Empty(events.Opened);
        if (full)
        {
            await demoTodo(false);
            await Check("M24");
            await Until(()=>Task.FromResult(!voice.Playing),"second assignment");
        }
        await shortFocus();
        if (full) await Check("M29");
        await Check("M32");
        await Until(()=>Bool(pet,"pet.dataset.renderClip==='focus_exit' && speaking && mouth!=='closed'"),"live envelope");
        await Capture("focus-speaking");
        await Idle();
        if (full)
        {
            await demoTodo(true);
            Assert.Empty(events.Opened);
        }
        await Task.Delay(500);
        Assert.True(await Bool(pet,"!model.images.clips.focus_work && !model.images.clips.focus_exit"));
        Assert.Empty(events.Opened);
        Assert.True(await Bool(pet,"!speaking && mouth==='closed'"));
        await shortFocus();
        if (full) await Check("M29");
        await Check("M32");
        await Until(()=>Bool(pet,"speaking && mouth!=='closed'"),"second envelope");
        using (gate.BeginSpeech())
        {
            Assert.False(voice.Playing);
            Assert.False(voice.CanStart);
            await Until(()=>Bool(pet,"!speaking && mouth==='closed'"),"TTS interrupted the original voice");
        }
        await Idle();
        Assert.Empty(events.Opened);
        Assert.True(voice.CanStart);
        if (social || version=="1.0.22")
        {
            await P5CPerform(performance,"nod");
            await Check("M22");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='nod' && speaking && mouth==='mouth_slight'"),"short answer");
            await Capture("daily-nod");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='nod' && Number(pet.dataset.renderIndex)>=91"),"nod beyond intent expiry");
            await Idle();
            if(social)
            {
                var draw=await performance.Expressions.StartAsync("pilot_mood",new("thinking","happy"),_=>null,default);
                Assert.True(draw.Body==true && draw.Face==true,"drawn thinking and happy face");
                await Until(()=>Bool(pet,"pet.dataset.renderClip==='thinking' && player.painter.track.weights[0]>.9"),"mood during thought");
                await Capture("thought-smile");
                Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="pilot.expression",result=draw.Outcome}));
            }
            else await P5CPerform(performance,"thinking");
            await Check("M03");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='thinking' && pet.dataset.renderSegment==='loop'"),"thinking hold");
            await Capture("daily-thinking");
            await Until(()=>Bool(pet,"pet.dataset.renderClip==='thinking' && pet.dataset.renderSegment==='exit'"),"thinking exit");
            await Idle();
            // Restore real capture after the synthetic drag tests. Exercise the
            // native hit mask and browser pointer path, including click routing.
            await Js(pet,"delete pet.setPointerCapture");
            foreach(var take in new[] {"M01","M02","M04"})
            {
                await Touch(250,58,true);
                await Check(take);
                await Idle();
            }
            // Do not insert idle gestures here. They used to hide a shared
            // counter which silenced both cheeks after three full bows.
            foreach(var (side,x,take) in new[] {("left",296,"M08"),("right",231,"M09")})
            {
                await Touch(x,218,false);
                await Turn("front");
                await Check(take);
                Assert.True(await Bool(pet,$"pet.dataset.renderClip==='poke_cheek' && pet.dataset.renderSegment==='{side}'"),side);
                Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="daily.cheek",side,clip=take,result="drawn"}));
                await Turn("back");
                await Idle();
            }
            Assert.Empty(events.Opened);
            if (full)
            {
                await Touch(296,218,false);
                await Check("M10");
                await Idle();
            }
            foreach (var id in new[] {"peek_side","idle_shift","stretch_yawn","idle_tidy"})
            {
                var last = id is "peek_side" or "idle_shift" ? 96 : 120;
                performance.LocalAction(id);
                try
                {
                    await Until(()=>Bool(pet,$"pet.dataset.renderClip==='{id}' && Number(pet.dataset.renderIndex)<=16"),id+" start");
                    await Until(()=>Bool(pet,$"pet.dataset.renderClip==='{id}' && Number(pet.dataset.renderIndex)>={last/2}"),id+" middle");
                    await Capture("daily-"+id);
                    await Until(()=>Bool(pet,$"pet.dataset.renderClip==='{id}' && Number(pet.dataset.renderIndex)>={last-5}"),id+" end");
                    await Until(()=>Bool(pet,"pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='loop'"),id+" settled");
                }
                finally { performance.LocalAction(null); }
                await Idle();
                Console.WriteLine(JsonSerializer.Serialize(new {time=DateTimeOffset.UtcNow,phase="daily.motion",clip=id,result="drawn"}));
            }
            if (full)
            {
                foreach (var (x,y,stroke,line) in new[] { (296,218,false,"M08"),(231,218,false,"M09"),(250,58,true,"M07") })
                {
                    await Touch(x,y,stroke);
                    await Check(line);
                    await Idle();
                }
            }
            Assert.Empty(events.Opened);
        }
        foreach (var (key, index) in new[] { ("happy",0), ("shy",1), ("surprised",2), ("serious",3), ("sleepy",4), ("neutral",-1) })
        {
            await P5CPerform(performance, null, key);
            if (social && index is 0 or 1 or 2)
                await Check(index switch { 0=>"M01", 1=>"M04", _=>"M08" });
            var expected = index < 0 ? "player.painter.track.weights.every(w=>w===0)" :
                $"player.painter.track.weights[{index}]===1";
            await Until(()=>Bool(pet,$"pet.dataset.renderClip==='sit' && emotion==='{key}' && {expected}"),"face "+key);
            await Capture("expression-"+key);
            if(index>=0) await Task.Delay(3100);
        }
        Assert.Empty(events.Opened);
    }

    private static async Task PilotGuide(Func<Task> shortFocus, StageInteractionVoice voice, StageR4PreferenceStore prefs,
        Func<bool> suppressed, Action<bool> setManual, StagePerformanceRoutes performance, string version, WebView2CompositionControl pet,
        TrialLetters letters, StageR4Desktop desktop, Action<RestGoal> demoRest, Func<Task> demoLetter,Func<bool,Task> demoTodo)
    {
        var full=version is "1.0.25" or "1.0.26";
        var sleep=full || version=="1.0.24";
        var social=sleep || version=="1.0.23";
        var daily=social || version=="1.0.22";
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var panel=new StackPanel { Margin=new Thickness(22,18,22,18) };
        var ink=new SolidColorBrush(Color.FromRgb(57,47,78));
        var grape=new SolidColorBrush(Color.FromRgb(101,75,140));
        var title=version=="1.0.26" ? "玛修 · 动作与声音" : full ? "玛修 · 提拎与互动" : sleep ? "玛修 · 休息与睡眠" : social ? "玛修 · 持信与问候" : daily ? "玛修 · 日常动作" : "玛修 · 横擦摸头";
        var guide=new Window { Title=title+"   "+version, Width=social?364:330, SizeToContent=SizeToContent.Height,
            Topmost=true, ResizeMode=ResizeMode.CanMinimize, ShowInTaskbar=true,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,MaxHeight=SystemParameters.WorkArea.Height-20,
            Content=new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto },
            Background=new SolidColorBrush(Color.FromRgb(250,247,253)),Foreground=ink };
        TextBlock Label(string text, double size=14)
        {
            var label=new TextBlock {Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,
                LineHeight=size*1.65,Margin=new Thickness(0,2,0,5)};
            panel.Children.Add(label);
            return label;
        }
        Label("MASH   /   "+version+(version=="1.0.26" ? "     ·     P6" : full ? "     ·     P5" : sleep ? "     ·     P4" : social ? "     ·     P3" : daily ? "     ·     P2" : "     ·     P1"),12).Foreground=grape;
        Label(version=="1.0.26" ? "听听她接过信的声音" : full ? "提起她，再轻轻放下" : sleep ? "前辈，我稍微休息一下…" : social ? "有一封信给前辈" : daily ? "玛修的日常动作" : "和玛修打个招呼",21).FontWeight=FontWeights.SemiBold;
        var manual = new CheckBox { Content="系统忙碌时也允许本次试听", Foreground=grape,
            Margin=new Thickness(0,4,0,8), Visibility=Visibility.Collapsed };
        if (version=="1.0.26")
        {
            Label("横擦头顶、提起再松手，或拉开抽屉试试。把临时文件拖给她，可以听到接住和收好时的两声轻响。",13);
            var sounds=new CheckBox { Content="实物音效", IsChecked=prefs.Current.EffectsEnabled, Foreground=grape };
            sounds.Click+=(_,_)=>prefs.TryUpdate(p=>p with { EffectsEnabled=sounds.IsChecked==true });
            panel.Children.Add(sounds);
            var volume=new Slider { Minimum=0,Maximum=100,Value=prefs.Current.EffectsVolume??65,TickFrequency=1,
                IsSnapToTickEnabled=true,Margin=new Thickness(2,6,0,6) };
            void ShowLevel()=>sounds.Content=$"实物音效     {volume.Value:0}%";
            volume.ValueChanged+=(_,_)=>{prefs.TryUpdate(p=>p with { EffectsVolume=(int)volume.Value });ShowLevel();};
            ShowLevel();
            panel.Children.Add(volume);
        }
        manual.Checked+=(_,_)=>setManual(true);
        manual.Unchecked+=(_,_)=>setManual(false);
        panel.Children.Add(manual);
        var busy = Label("Windows 正在暂停桌宠。退出全屏或勾选上方选项即可试听。",12);
        busy.Foreground=grape;
        var actions = new System.Windows.Controls.Primitives.UniformGrid {Columns=3,Rows=social?3:2};
        var restButtons = new System.Windows.Controls.Primitives.UniformGrid {Columns=3,Rows=2};
        var tasks = new System.Windows.Controls.Primitives.UniformGrid {Columns=2,Rows=1};
        if (full)
        {
            Label("按住头顶向上拉，或从后领、手腕、脚踝提起。等她悬空，再松手看落地。");
            Label("提起后快速左右晃动几次再松手，看看她的眼睛。轻挪、没提稳就松手都不会响。",13).Foreground=grape;
            Label("点「侧望」后马上轻点发顶。也可以连续戳两次脸，再横擦摸头，听听她的反应。",13);
            Label("23 条原声  ·  仅在临时待办中演示委托",12);
            panel.Children.Add(tasks);
            var accept=new Button { Content="委托她记笔记",Margin=new Thickness(2),Padding=new Thickness(4,8,4,8),Background=grape,Foreground=Brushes.White };
            var finish=new Button { Content="完成这件待办",Margin=new Thickness(2),Padding=accept.Padding,Background=Brushes.White,Foreground=grape,IsEnabled=false };
            tasks.Children.Add(accept);
            tasks.Children.Add(finish);
            async Task TaskClick(bool complete)
            {
                tasks.IsEnabled=false;
                try
                {
                    await demoTodo(complete);
                    await Task.Delay(1500);
                    accept.IsEnabled=complete;
                    finish.IsEnabled=!complete;
                }
                catch (Xunit.Sdk.XunitException) { accept.IsEnabled=true; finish.IsEnabled=false; }
                finally { tasks.IsEnabled=true; }
            }
            accept.Click+=async (_,_)=>await TaskClick(false);
            finish.Click+=async (_,_)=>await TaskClick(true);
        }
        if (sleep)
        {
            panel.Children.Add(restButtons);
            var hint=Label("点「侧躺入睡」看完整动作。睡着后点她一下，安静等几秒，或再点一次叫醒她。",13);
            Label("半醒轻声 60 秒内一次，起身问候和挥手共享 15 秒冷却。",12).Foreground=grape;
            foreach (var (label,goal) in new[] { ("站姿小憩",RestGoal.Nap),("坐下休息",RestGoal.Seat),
                ("侧躺入睡",RestGoal.Sleep),("半醒回望",RestGoal.Peek),("继续睡",RestGoal.Sleep),("叫醒她",RestGoal.Stand) })
            {
                var button=new Button { Content=label, Padding=new Thickness(4,8,4,8),Margin=new Thickness(2),
                    Background=goal==RestGoal.Stand ? grape : Brushes.White, Foreground=goal==RestGoal.Stand ? Brushes.White : grape,
                    BorderBrush=grape };
                restButtons.Children.Add(button);
                button.Click+=async (_,_)=>{
                    if (suppressed() && manual.IsChecked!=true) { hint.Text="请先恢复桌面显示。"; return; }
                    var current=desktop.Rest.Goal;
                    if (label=="继续睡" && current!=RestGoal.Peek) {hint.Text="她半醒时，可以让她继续睡。";return;}
                    if (goal==RestGoal.Peek && !await Bool(pet,"pet.dataset.renderClip==='rest_sleep'"))
                    {hint.Text="等她躺好睡稳，再轻轻叫她。";return;}
                    if (goal is RestGoal.Nap or RestGoal.Seat or RestGoal.Sleep && label!="继续睡" &&
                        !(current==RestGoal.Seat && goal==RestGoal.Sleep) &&
                        !await Bool(pet,"pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='loop' && bubble.hidden && report.hidden && !working"))
                    {hint.Text="请先叫醒她，等她站稳后再试。";return;}
                    demoRest(goal);
                    hint.Text=goal switch
                    {
                        RestGoal.Nap=>"她会站着打个盹，稍后自己醒来。轻点也能唤醒。",
                        RestGoal.Seat=>"坐稳后，点「侧躺入睡」或「叫醒她」。",
                        RestGoal.Sleep=>"等她躺好后，轻点她看半醒。再点一次，或点「叫醒她」起身。",
                        RestGoal.Peek=>"过几秒她会重新入睡。趁她睁眼，再点她一次试试。",
                        _=>"等她站稳，再试其他动作。"
                    };
                };
            }
        }
        if (social)
            Label("等她捧稳信，再点气泡或玛修收信。点 × 她会把信放回去。提问前请先收起信笺。",13);
        if (daily)
        {
            panel.Children.Add(actions);
            Label(social ? "试听时，开心、害羞和惊讶会配短声。问候和轻唤各有 15 秒冷却。" :
                "点头时会轻声回应。思考起手时偶尔出声，四个待机动作也会自然出现。",12).Foreground=grape;
        }
        Label("按住鼠标左键，在发顶左右轻擦摸头。\n从发顶向上拉，提起她再轻轻放下。\n轻点脸颊，左右两边都可以试。\n把示例文件拖到她身上，等她接稳。");
        Label(daily ? "等她转回站姿再戳另一侧，能听到第二声。接到的文件只留在临时草稿。" :
            "触摸间隔 2.5 秒。接到的文件只留在临时草稿。",12).Foreground=grape;
        var sample=Path.Combine(Path.GetDirectoryName(HandoffPackPath())!,"sample.txt");
        if(!File.Exists(sample)) await File.WriteAllTextAsync(sample,"Pilot attachment");
        var file=Label("▤    按住这里拖出示例文件   ·   TXT");
        file.Cursor=System.Windows.Input.Cursors.Hand;
        file.Foreground=grape;
        file.MouseLeftButtonDown+=(_,_)=>DragDrop.DoDragDrop(file,new DataObject(DataFormats.FileDrop,new[]{sample}),DragDropEffects.Copy);
        var focus=new Button{Content=full ? "体验专注开始和结束   ·   约 10 秒" : "体验专注结束   ·   约 10 秒",Background=grape,Foreground=Brushes.White,
            BorderThickness=new Thickness(0),Padding=new Thickness(10),Margin=new Thickness(0,10,0,6)};
        panel.Children.Add(focus);
        var status=Label("已载入 "+voice.Count+" 条原声   ·   试听音量 "+prefs.Current.InteractionVoiceVolume+"%",13);
        var expressions = new System.Windows.Controls.Primitives.UniformGrid { Columns=3, Rows=2 };
        panel.Children.Add(expressions);
        if (social)
        {
            foreach (var label in new[]{"送简报","提问","挥手"})
            {
                var button=new Button { Content=label, Padding=new Thickness(4,8,4,8),Margin=new Thickness(2),
                    Background=grape,Foreground=Brushes.White,BorderBrush=grape };
                actions.Children.Add(button);
                button.Click+=async (_,_)=>{
                    if (label=="提问" && desktop.PropWindow(DeskPropKind.Letter)?.IsVisible==true)
                    { status.Text="收起已打开的信笺后，再试提问。"; return; }
                    if (!await Bool(pet,"pet.dataset.renderClip==='sit' && pet.dataset.renderSegment==='loop' && bubble.hidden && report.hidden"))
                    { status.Text="等她回到站姿后再试。"; return; }
                    actions.IsEnabled=expressions.IsEnabled=focus.IsEnabled=false;
                    try
                    {
                        await letters.Question(true);
                        if (label=="挥手") await P5CPerform(performance,"greet_proactive","happy");
                        else if (label=="送简报") await demoLetter();
                        else await letters.Question();
                        status.Text=label=="挥手" ? "她向你挥手时，点一下她回应。" : "等她捧稳信，再收信或点 ×。";
                    }
                    catch (Exception ex) when(ex is Xunit.Sdk.XunitException or InvalidOperationException)
                    { status.Text="这次互动未开始，等她空闲再试。"; }
                    finally { actions.IsEnabled=expressions.IsEnabled=focus.IsEnabled=true; }
                };
            }
        }
        if (daily)
        {
            foreach (var (id,text) in new[] { ("thinking","思考"), ("nod","点头回应"), ("peek_side","侧望"),
                ("idle_shift","换重心"), ("stretch_yawn","伸懒腰"), ("idle_tidy","整理衣服") })
            {
                var button=new Button {Content=text, Padding=new Thickness(4,7,4,7),Margin=new Thickness(2),
                    Background=Brushes.White,Foreground=grape,BorderBrush=grape};
                actions.Children.Add(button);
                button.Click+=async (_,_)=>{
                    var local=id is not ("nod" or "thinking");
                    if (performance.Snapshot.Priority!=FgoPet.Kernel.Presentation.StageAnimationPriority.Idle ||
                        performance.Snapshot.ActionId!=null) {status.Text="等她回到站姿后再试。";return;}
                    actions.IsEnabled=expressions.IsEnabled=focus.IsEnabled=false;
                    try
                    {
                        status.Text="正在体验 · "+text;
                        if(local) performance.LocalAction(id);
                        else await P5CPerform(performance,id);
                        await Until(()=>Bool(pet,$"pet.dataset.renderClip==='{id}'"),"daily start");
                        await Until(()=>Bool(pet,$"pet.dataset.renderClip!=='{id}'"),"daily end");
                        status.Text="可以继续体验其他动作。";
                    }
                    catch(Exception error) when(error is Xunit.Sdk.XunitException or InvalidOperationException)
                    {status.Text="动作被打断，请等她站稳后再试。";}
                    finally
                    {
                        if(local && performance.Snapshot.ActionId==id) performance.LocalAction(null);
                        actions.IsEnabled=expressions.IsEnabled=focus.IsEnabled=true;
                    }
                };
            }
        }
        foreach (var (key, text) in new[] { ("neutral","自然"), ("happy","开心"), ("shy","害羞"),
            ("surprised","惊讶"), ("serious","认真"), ("sleepy","困倦") })
        {
            var button = new Button { Content=text, Padding=new Thickness(5), Margin=new Thickness(2),
                Background=Brushes.White, BorderBrush=grape, Foreground=grape };
            expressions.Children.Add(button);
            button.Click+=async (_,_)=>{
                if (performance.Snapshot.Priority != FgoPet.Kernel.Presentation.StageAnimationPriority.Idle)
                {
                    status.Text="等她回到站姿后再试。";
                    return;
                }
                actions.IsEnabled=focus.IsEnabled=expressions.IsEnabled=false;
                try
                {
                    await P5CPerform(performance,null,key);
                    status.Text="表情 · "+text+"   约 3 秒后恢复";
                    await Task.Delay(3100);
                    status.Text="可以再试一种表情。";
                }
                catch (Xunit.Sdk.XunitException) { status.Text="本次表情未能播放。"; }
                finally { actions.IsEnabled=focus.IsEnabled=expressions.IsEnabled=true; }
            };
        }
        focus.Click+=async (_,_)=>{
            actions.IsEnabled=focus.IsEnabled=expressions.IsEnabled=false;
            status.Text="专注中，已加快本次试听计时。";
            try { await shortFocus(); await Task.Delay(5300); status.Text="可继续互动，或再次体验专注。"; }
            catch (Exception e) when(e is Xunit.Sdk.XunitException or InvalidOperationException or OperationCanceledException)
            { status.Text="本次未能开始，请先结束当前专注或互动。"; }
            finally { actions.IsEnabled=focus.IsEnabled=expressions.IsEnabled=true; }
        };
        Label("本地隔离试听，不连接 Hermes。关闭后回到原环境。",12).Foreground=grape;
        var close=new Button{Content="结束试听",Padding=new Thickness(8),Background=Brushes.White,
            BorderBrush=grape,Foreground=grape,Margin=new Thickness(0,6,0,0)};
        close.Click+=(_,_)=>guide.Close();
        panel.Children.Add(close);
        void Refresh()
        {
            var paused = suppressed();
            manual.Visibility = paused || manual.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            busy.Visibility = paused && manual.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;
            tasks.Visibility = restButtons.Visibility = actions.Visibility = focus.Visibility = expressions.Visibility = busy.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }
        var timer = new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(500) };
        timer.Tick+=(_,_)=>Refresh();
        Refresh();
        timer.Start();
        guide.Closed+=(_,_)=>{ timer.Stop(); done.TrySetResult(); };
        guide.Show();
        Console.WriteLine("V5_PILOT_VISIBLE");
        await done.Task;
    }
}
