using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Xunit.Abstractions;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.App.Focus;
using FgoPet.Core.Focus;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.App.Windowing;
using FgoPet.Plugin.DesktopContext;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.Platform.WindowText;
using FgoPet.StageRpc;
using FgoPet.UiSdk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Windowing;

public sealed partial class StageR4DesktopWebTests(ITestOutputHelper output)
{
    [Fact]
    public void DialogueAttachments_RejectForgedOrSplitInsertionPoints()
    {
        Assert.True(StageR4Desktop.ValidAttachmentOffset("📄文", 2));
        Assert.False(StageR4Desktop.ValidAttachmentOffset("📄文", 1));
        Assert.False(StageR4Desktop.ValidAttachmentOffset("", 1));
        Assert.True(StageR4Desktop.ValidAttachmentOffset("", 0));
    }

    [Fact]
    public void DialogueAttachments_OnlyKnownContentObjectsAreResolvable()
    {
        Assert.Equal("74e3215c659dad713bd8ae2e", StageR4Desktop.InboxScope("official.mash", "letter"));
        Assert.NotEqual(StageR4Desktop.InboxScope("official.mash", "letter"), StageR4Desktop.InboxScope("other", "letter"));
        var digest = new string('a', 64);
        Assert.True(StageR4Desktop.ValidInboxObject(digest + ".pdf"));
        foreach (var name in new[] { "../" + digest + ".pdf", digest + ".exe", digest + ".pdf:extra", digest + ".pdf\\n" })
            Assert.False(StageR4Desktop.ValidInboxObject(name));
    }

    [Fact]
    public async Task DialogueAttachments_SaveCopyCommitsOnlyToNewAuthorizedDestination()
    {
        using var state = new TestState();
        var destination = Path.Combine(state.Root, "copy.txt");
        var bytes = "inert text"u8.ToArray();
        Task Save(string name, bool allowed = true) =>
            StageR4Desktop.SaveAttachmentCopyAsync(name, ".txt", bytes, () => allowed, default);
        await Assert.ThrowsAsync<InvalidDataException>(() => Save(Path.ChangeExtension(destination, ".js")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Save(destination, false));
        Assert.Empty(Directory.EnumerateFiles(state.Root));
        await Save(destination);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
        await File.WriteAllTextAsync(destination, "existing");
        await Assert.ThrowsAsync<IOException>(() => Save(destination));
        Assert.Equal("existing", await File.ReadAllTextAsync(destination));
        Assert.Single(Directory.EnumerateFiles(state.Root));
    }

    [Fact]
    public async Task DialogueAttachments_PdfFirstPagePreservesLandscapeRatio()
    {
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (var obj in new[] { "/Type /Catalog /Pages 2 0 R", "/Type /Pages /Kids [3 0 R] /Count 1",
            "/Type /Page /Parent 2 0 R /MediaBox [0 0 400 200] /Resources << >>" })
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n<< {obj} >>\nendobj\n");
        }
        int start = pdf.Length;
        pdf.Append("xref\n0 4\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await StageR4Desktop.AttachmentPreviewAsync(System.Text.Encoding.ASCII.GetBytes(pdf.ToString()), ".pdf", timeout.Token);
        var image = JsonSerializer.SerializeToElement(result).GetProperty("image").GetString()!;
        var bytes = Convert.FromBase64String(image.Split(',')[1]);
        Assert.Equal(800, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)));
        Assert.Equal(400, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)));
    }

    private sealed class AttachmentChannel : IStageRpcAdapterChannel
    {
        public StageAdapterConnection Adapter { get; } = new("fixture", "Fixture", "1", "hermes", StageAdapterTier.L3,
            new(true, true, true, true, new(true, true), true, true, true, true, null, true, true), null, null);
        public bool IsConnected => true;
        public JsonElement Sent { get; private set; }
        public JsonElement Binding { get; set; }
        public bool TryPublish(string action, object payload)
        {
            if (action == "letter.send") Sent = (JsonElement)payload;
            return true;
        }
        public Task<StageRpcResult> RequestAsync(string action, object payload, CancellationToken cancellationToken = default)
            => Task.FromResult(StageRpcResult.Success(action == "letter.attachment.resolve" ? Binding :
                JsonSerializer.SerializeToElement(new { turns = Array.Empty<object>() })));
    }

    private static string HandoffPackPath() =>
        Environment.GetEnvironmentVariable("FGO_PET_HANDOFF_TEST_PACK") ??
        throw new InvalidOperationException("Set FGO_PET_HANDOFF_TEST_PACK to the generated versioned trial pack.");

    private static string HandoffPackVersion()
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(HandoffPackPath());
        using var stream = zip.GetEntry("package.json")!.Open();
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("package_version").GetString()!;
    }

    internal static Task RunHandoffDemo(bool smoke) => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        var result = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(), default);
        Assert.True(result.Installed, result.Failure?.Message);
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin", "paladin", HandoffPackVersion(), "mash_kyrielight"));
        var desktop = (StageR4Desktop)provider.GetRequiredService<IDesktopAppUi>();
        desktop.ShowPortrait();
        await provider.GetRequiredService<CompanionStageBridge>().OnConnectedAsync(new AttachmentChannel(), default);
        var pet = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'true'"), "P4 preload");
        // This is a real Stage/Dialogue test UI, with a fake local adapter and disposable state.
        var trialName = HandoffPackVersion() == "1.0.12" ? "P4" : HandoffPackVersion() == "1.0.13" ? "P5A" : HandoffPackVersion() == "1.0.16" ? "P5C" : "P5B";
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text=trialName + " 玛修交互 · 隔离验收版\n本轮可测试提头、提领、牵手腕、倒拎脚踝，以及文件拖入。\n不连接真实 Hermes，不改正式存档。", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,16) });
        if(trialName=="P5C")
        {
            var think=new System.Windows.Controls.Button { Content="思考（3秒）", Padding=new Thickness(8), Margin=new Thickness(0,0,0,6) };
            think.Click+=async (_,_)=>await P5CPerform(provider.GetRequiredService<StagePerformanceRoutes>(),"thinking");
            panel.Children.Add(think);
        }
        var exit = new System.Windows.Controls.Button { Content="结束试跑", Padding=new Thickness(12) };
        panel.Children.Add(exit);
        var guide = new Window { Title="Mash " + trialName + " · 本地隔离试跑", Width=370, Height=trialName=="P5C"?280:230, Topmost=true,
            WindowStartupLocation=WindowStartupLocation.CenterScreen, Content=panel };
        exit.Click += (_,_)=>guide.Close();
        guide.Closed += (_,_)=>close.TrySetResult();
        guide.Show();
        if (smoke) { await Task.Delay(300); guide.Close(); Console.WriteLine(trialName + " trial ready"); }
        await close.Task.WaitAsync(TimeSpan.FromMinutes(20));
    }, TimeSpan.FromMinutes(21));

    private sealed class HandoffPackFactAttribute : FactAttribute
    {
        public HandoffPackFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("FGO_PET_HANDOFF_TEST_PACK")))
                Skip = "Requires a generated handoff role pack in FGO_PET_HANDOFF_TEST_PACK.";
        }
    }

    private sealed class HandoffP5PackFactAttribute : FactAttribute
    {
        public HandoffP5PackFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("FGO_PET_HANDOFF_TEST_PACK")) ||
                HandoffPackVersion() == "1.0.12")
                Skip = "Requires a P5 V5-motion role pack.";
        }
    }

    [HandoffP5PackFact]
    public Task HandoffP5_AuthoredIdleTouchAndWavePlayToEnd() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => new DesktopActivity(false, false, false, true));
        await using var provider = services.BuildServiceProvider();
        var result = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(), default);
        Assert.True(result.Installed, result.Failure?.Message);
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin", "paladin", HandoffPackVersion(), "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var pet = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        var drawer = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'true' && document.querySelector('#pet').dataset.renderClip === 'sit'"), "P5 idle");
        Assert.True(await Bool(pet, """
            (()=>{const c=document.querySelector('#petCanvas'), a=c.getContext('2d').getImageData(0,0,512,512).data;
            let x0=512,y0=512,x1=0,y1=0;for(let y=0;y<512;y++)for(let x=0;x<512;x++){if(a[(y*512+x)*4+3]>24){x0=Math.min(x,x0);x1=Math.max(x,x1);y0=Math.min(y,y0);y1=Math.max(y,y1);}}
            return x0>125&&x1<375&&y0>35&&y0<65&&y1>450&&y1<475;})()
            """));
        Assert.True(await Bool(pet, """
            (()=>{let a=PetInteraction.resolveHitZone(interactionConfig,205,220,player.lastFrameMeta,alphaBbox,renderedFacing,'tap');
            let b=PetInteraction.resolveHitZone(interactionConfig,295,220,player.lastFrameMeta,alphaBbox,renderedFacing,'tap');
            return a.tapZoneId==='cheek'&&b.tapZoneId==='cheek'&&a.side==='right'&&b.side==='left';})()
            """));
        async Task Capture(string name) {
            var dir=Path.Combine(AppContext.BaseDirectory,"handoff-review");Directory.CreateDirectory(dir);
            using var stream=File.Create(Path.Combine(dir,name+".png"));
            await pet.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        await Capture("P5-idle");
        async Task WaitFrame(string clip, string segment, int index) =>
            await Until(() => Bool(pet, $"document.querySelector('#pet').dataset.renderClip === '{clip}' && document.querySelector('#pet').dataset.renderSegment === '{segment}' && Number(document.querySelector('#pet').dataset.renderIndex) >= {index}"), clip+" "+segment+" frame "+index);
        async Task Idle() => await Until(() => Bool(pet, "['sit','idle'].includes(document.querySelector('#pet').dataset.state) && document.querySelector('#pet').dataset.renderClip==='sit'"), "returned to idle");
        await Command(pet,"proactive.click",new { zone="head" });
        await WaitFrame("head_pat","once",40);
        await Capture("P5-pat-happy");
        await WaitFrame("head_pat","once",62);
        await Idle();
        foreach (var side in new[]{"right","left","right","left"})
        {
            await Command(pet,"proactive.click",new { zone="cheek",side });
            await WaitFrame("poke_cheek",side,side=="right"?12:45);
            if(side=="right")await Capture("P5-cheek-right");else await Capture("P5-cheek-left");
            await WaitFrame("poke_cheek",side,side=="right"?31:64);
            await Idle();
        }
        await Command(drawer,"character.action",new { id="greet_proactive" });
        await WaitFrame("greeting","loop",11);
        await Command(pet,"proactive.click");
        await WaitFrame("greeting","ack",40);
        await Capture("P5-wave-ack");
        await Idle();
        await Command(drawer,"character.action",new { id="greet_proactive" });
        await WaitFrame("greeting","exit",60);
        await Idle();
        output.WriteLine("P5 idle, pat full take, left/right cheek x2, wave reply/timeout return passed.");
        Assert.True(await Bool(pet,"document.querySelector('#pet').dataset.handoffReady === 'true' && !document.querySelector('#pet').dataset.handoffFailure"));
    }, TimeSpan.FromMinutes(2));

    private static async Task P5CPerform(StagePerformanceRoutes routes, string? action, string? emotion = null)
    {
        var adapter = new StageAdapterConnection("test", "Test", "1.0", "test", StageAdapterTier.L2,
            new(true, true, true, false, null, false, false, false, true, new(true, false, false, false)), null, null);
        var response=await routes.ExecuteAsync(new("stage.perform",JsonSerializer.SerializeToElement(new
        { correlationId=Guid.NewGuid().ToString(),roleId="official.mash.paladin",actionId=action,emotion }),adapter),CancellationToken.None);
        Assert.Null(response.Error);
    }
    private sealed class HandoffP5CPackFactAttribute : FactAttribute
    {
        public HandoffP5CPackFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("FGO_PET_HANDOFF_TEST_PACK")) ||
                !Version.TryParse(HandoffPackVersion(), out var version) || version < new Version(1,0,16))
                Skip = "Requires a P5C activity role pack.";
        }
    }

    [HandoffP5CPackFact]
    public Task HandoffP5C_ThinkingEntersLoopsReturnsAndPreservesStandby() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => new DesktopActivity(false, false, false, true));
        await using var provider = services.BuildServiceProvider();
        var result=await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(),default);
        Assert.True(result.Installed,result.Failure?.Message);
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin","paladin",HandoffPackVersion(),"mash_kyrielight"));
        var desktop=Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var pet=await Web(()=>desktop.PetStageWindow,"pet-stage-r4");
        var animation=provider.GetRequiredService<StagePerformanceRoutes>();
        async Task Check(string js,string desc)=>await Until(()=>Bool(pet,js),desc);
        async Task Capture(string name)
        {
            var dir=Path.Combine(AppContext.BaseDirectory,"handoff-review");Directory.CreateDirectory(dir);
            using var stream=File.Create(Path.Combine(dir,name+".png"));
            await pet.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        await Check("document.querySelector('#pet').dataset.handoffReady==='true' && document.querySelector('#pet').dataset.renderClip==='sit'","P5C standby");
        await P5CPerform(animation,"thinking");
        await Check("document.querySelector('#pet').dataset.renderClip==='thinking' && document.querySelector('#pet').dataset.renderSegment==='entry'","thinking entry");
        await Check("document.querySelector('#pet').dataset.renderClip==='thinking' && document.querySelector('#pet').dataset.renderSegment==='loop' && +document.querySelector('#pet').dataset.renderIndex>=19","thinking hold");
        Assert.True(await Bool(pet,"player.lastFrameMeta.head_anchor.center_px.length===2 && player.lastFrameMeta.prop_sockets.hand_socket_r.px.length===2 && player.lastFrameMeta.prop_sockets.ankle_socket_l.px.length===2"));
        await Capture("P5C-thinking-hold");
        await Check("document.querySelector('#pet').dataset.state==='thinking_exit' && document.querySelector('#pet').dataset.renderSegment==='exit'","thinking authored exit");
        await Check("document.querySelector('#pet').dataset.renderClip==='sit' && document.querySelector('#pet').dataset.state==='sit'","thinking returned");
        await P5CPerform(animation,"thinking");
        await Check("document.querySelector('#pet').dataset.renderClip==='thinking' && document.querySelector('#pet').dataset.renderSegment==='entry' && +document.querySelector('#pet').dataset.renderIndex>=3 && +document.querySelector('#pet').dataset.renderIndex<9","thinking partial entry");
        animation.Physical("dragged");
        animation.Physical(null);
        await Check("document.querySelector('#pet').dataset.state==='thinking_exit' && document.querySelector('#pet').dataset.renderSegment==='entry'","partial return reverses entry");
        await Check("document.querySelector('#pet').dataset.renderClip==='sit'","partial return ended");
        await Task.Delay(3000);
        await P5CPerform(animation,"write_journal");
        await Check("requestedAction==='write_journal' && action==='sit' && document.querySelector('#pet').dataset.renderClip==='sit'","disabled writing remains standby");
        await Task.Delay(3050);
        animation.LocalAction("sleep");
        await Check("requestedAction==='sleep' && action==='sit' && document.querySelector('#pet').dataset.renderClip==='sit'","disabled sleep remains standby");
        animation.LocalAction(null);
        await P5CPerform(animation,"thinking");
        await Check("document.querySelector('#pet').dataset.renderClip==='thinking' && document.querySelector('#pet').dataset.renderSegment==='loop'","thinking before physical preemption");
        var tapTimer=Stopwatch.StartNew();
        await Command(pet,"proactive.click",new { zone="cheek",side="left" });
        await Check("requestedAction==='poke_cheek'","native touch preempts semantic action");
        Assert.True(tapTimer.Elapsed<TimeSpan.FromMilliseconds(1100),"Physical input must not wait for timed semantic action.");
        await Check("document.querySelector('#pet').dataset.renderClip==='poke_cheek' && document.querySelector('#pet').dataset.renderSegment==='left'","cheek preempts thinking");
        await Check("document.querySelector('#pet').dataset.renderClip==='sit' && document.querySelector('#pet').dataset.state==='sit'","cheek returns to standing");
        Assert.True(await Bool(pet,"document.querySelector('#pet').dataset.handoffReady==='true' && !document.querySelector('#pet').dataset.handoffFailure"));
        output.WriteLine("P5C thinking entry/loop/exit, partial reverse, projected anchors and standby aliases passed.");
    }, TimeSpan.FromMinutes(2));

    private sealed class HandoffP5BPackFactAttribute : FactAttribute
    {
        public HandoffP5BPackFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("FGO_PET_HANDOFF_TEST_PACK")) ||
                !Version.TryParse(HandoffPackVersion(), out var version) || version < new Version(1,0,14))
                Skip = "Requires a P5B authored grab role pack.";
        }
    }

    [HandoffP5BPackFact]
    public Task HandoffP5B_GrabZonesPartialHoldLandAndNativeAnchor() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => new DesktopActivity(false, false, false, true));
        await using var provider = services.BuildServiceProvider();
        var result = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(), default);
        Assert.True(result.Installed, result.Failure?.Message);
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin", "paladin", HandoffPackVersion(), "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var pet = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'true' && document.querySelector('#pet').dataset.renderClip === 'sit'"), "P5B idle");
        // Invoke the real page pointer handlers with a deterministic local pointer trace;
        // do not change the user's OS cursor. WPF still receives the normal commands.
        await Js(pet, """
            (()=>{const el=document.querySelector('#pet');
            el.setPointerCapture=()=>{};
            // Native test window follows the real OS cursor; suppress unrelated physical
            // mouse events in this isolated page so they cannot corrupt the synthetic trace.
            for(const type of ['pointerdown','pointermove','pointerup','pointercancel','lostpointercapture','click'])
              el.addEventListener(type,e=>{if(e.isTrusted)e.stopImmediatePropagation()},true);
            window.p5Begin=(x,y)=>{const r=document.querySelector('#petCanvas').getBoundingClientRect();
            el.onpointerdown({button:0,screenX:100,screenY:100,clientX:r.x+r.width*x/512,clientY:r.y+r.height*y/512,pointerId:1});};
            window.p5Move=(x,y)=>el.onpointermove({screenX:x,screenY:y});
            window.p5Release=()=>el.onpointerup({type:'pointerup'});})()
            """);
        async Task Idle() => await Until(() => Bool(pet, "['sit','idle'].includes(document.querySelector('#pet').dataset.state) && document.querySelector('#pet').dataset.renderClip==='sit'"), "P5B return to standby");
        async Task Capture(string name)
        {
            var dir=Path.Combine(AppContext.BaseDirectory,"handoff-review");Directory.CreateDirectory(dir);
            using var stream=File.Create(Path.Combine(dir,name+".png"));
            await pet.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        async Task Begin(string clip, string xy)
        {
            await Js(pet,$"window.p5Begin({xy});");
            if (clip=="drag_head") await Js(pet,"window.p5Move(100,81);");
            Assert.True(await Bool(pet,$"authoredGrab?.clipId==='{clip}'"),"Pointer zone dispatch "+clip);
        }
        await Begin("drag_head","250,85");
        await Until(() => Bool(pet,"document.querySelector('#pet').dataset.renderClip==='drag_head' && document.querySelector('#pet').dataset.grabPhase==='lift'"),"small head movement");
        await Task.Delay(700);
        output.WriteLine(await Js(pet,"JSON.stringify({state:{...document.querySelector('#pet').dataset},pointer,dragged,grab:authoredGrab&&{phase:authoredGrab.phase,index:authoredGrab.index,width:authoredGrab.width,travel:authoredGrab.maxTravel,origin:authoredGrab.origin,last:authoredGrab.last}})"));
        Assert.True(await Bool(pet,"authoredGrab?.phase==='lift' && authoredGrab.index < authoredGrab.spec.tracks.main.lift_end"));
        await Capture("P5B-partial-head");
        await Js(pet,"window.p5Release();");await Idle();
        foreach(var take in new[]{
            (Clip:"drag_head",Xy:"250,85",Track:"main"),
            (Clip:"drag_collar",Xy:"250,265",Track:"up"),
            (Clip:"drag_hand",Xy:"player.lastFrameMeta.prop_sockets.hand_socket_r.px[0],player.lastFrameMeta.prop_sockets.hand_socket_r.px[1]",Track:"right"),
            (Clip:"drag_hand",Xy:"player.lastFrameMeta.prop_sockets.hand_socket_l.px[0],player.lastFrameMeta.prop_sockets.hand_socket_l.px[1]",Track:"left"),
            (Clip:"drag_leg",Xy:"226,442",Track:"main")})
        {
            await Begin(take.Clip,take.Xy);
            await Js(pet,"window.p5Move(100,-180);");
            await Until(() => Bool(pet,$"document.querySelector('#pet').dataset.renderClip==='{take.Clip}' && document.querySelector('#pet').dataset.grabPhase==='hold' && document.querySelector('#pet').dataset.grabTrack==='{take.Track}'"),take.Clip+" suspended");
            var first = int.Parse(await Js(pet,"Number(document.querySelector('#pet').dataset.renderIndex)"));
            await Task.Delay(550);
            Assert.True(await Bool(pet,$"document.querySelector('#pet').dataset.grabPhase==='hold' && Number(document.querySelector('#pet').dataset.renderIndex)!=={first} && document.querySelector('#pet').dataset.grabAnchor"));
            // Freeze one pose briefly to compare a matching native offset and WebView frame.
            await Js(pet,"authoredGrab.tickAt=performance.now()+450");
            await Task.Delay(130);
            var offset=(Vector)typeof(StageR4Desktop).GetField("petGrab",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(desktop)!;
            var anchor=JsonSerializer.Deserialize<double[]>(JsonDocument.Parse(await Js(pet,"document.querySelector('#pet').dataset.grabAnchor")).RootElement.GetString()!)!;
            Assert.True(TransientSurfacePlacement.TryReadNativeBounds(desktop.PetStageWindow!,out var bounds));
            Assert.InRange(Math.Abs(offset.X-(.5-anchor[0])*bounds.Width),0,1.5);
            Assert.InRange(Math.Abs(offset.Y-(.5-anchor[1])*bounds.Height),0,1.5);
            await Js(pet,"authoredGrab.tickAt=performance.now()");
            await Capture("P5B-"+take.Clip+"-"+take.Track);
            if(take.Clip=="drag_collar"){
                foreach(var direction in new[]{(X:-180,Y:-180,Name:"left"),(X:180,Y:-180,Name:"right"),(X:180,Y:180,Name:"down")}){
                    await Task.Delay(200);await Js(pet,$"window.p5Move({direction.X},{direction.Y});");
                    await Until(()=>Bool(pet,$"document.querySelector('#pet').dataset.grabTrack==='{direction.Name}'"),"collar "+direction.Name);
                    await Capture("P5B-collar-"+direction.Name);
                }
            }
            await Js(pet,"window.p5Release();");
            await Until(()=>Bool(pet,"document.querySelector('#pet').dataset.state==='land' && document.querySelector('#pet').dataset.grabPhase==='land'"),take.Clip+" release");
            if(take.Clip=="drag_leg" && Version.Parse(HandoffPackVersion()) >= new Version(1,0,15)){
                await Until(()=>Bool(pet,"player.lastFrameMeta?.approved_fx?.id==='anger_fx' && !!player.assets.images.props.anger_fx"),"ankle anger FX");
                await Capture("P5B-ankle-anger");
            }
            await Until(()=>Bool(pet,"authoredGrab && authoredGrab.releaseFrames && authoredGrab.releasePos >= authoredGrab.releaseFrames.length-2"),take.Clip+" final landing frames");
            await Idle();
            Assert.False((bool)typeof(StageR4Desktop).GetField("authoredPetLanding",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(desktop)!);
        }
        await Begin("drag_head","250,85");
        await Js(pet,"window.p5Move(100,-180);");
        await Until(()=>Bool(pet,"authoredGrab?.phase==='hold' && !!model.images.clips.land_dizzy"),"shake preparation");
        for(int n=0;n<8;n++){
            await Js(pet,$"window.p5Move({(n%2==0?250:-100)},-180);");
            await Task.Delay(75);
        }
        Assert.True(await Bool(pet,"authoredGrab.shakes>=4"));
        await Js(pet,"window.p5Release();");
        await Until(()=>Bool(pet,"document.querySelector('#pet').dataset.renderClip==='land_dizzy' && Number(document.querySelector('#pet').dataset.renderIndex)>=8"),"shake dizziness tail");
        await Capture("P5B-shake-dizzy");
        await Idle();
        Assert.True(await Bool(pet,"document.querySelector('#pet').dataset.handoffReady==='true' && !document.querySelector('#pet').dataset.handoffFailure"));
        output.WriteLine("Partial head, four grab zones, both wrists, four collar directions, hold animation, full landing, anger FX, shake dizziness, and native grip route passed.");
    }, TimeSpan.FromMinutes(3));

    [HandoffPackFact]
    public async Task HandoffP4_InstallerRejectsTamperedData()
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        var copy = Path.Combine(state.Root, "tampered.fgopetpack");
        File.Copy(HandoffPackPath(), copy);
        using (var archive = System.IO.Compression.ZipFile.Open(copy, System.IO.Compression.ZipArchiveMode.Update))
        {
            using var stream = archive.GetEntry("stage/handoff/flows.json")!.Open();
            stream.Position = 0;
            stream.WriteByte((byte)'X');
        }
        var result = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(copy, default);
        Assert.False(result.Installed);
        Assert.False(Directory.Exists(Path.Combine(state.Root,"Packages","official.mash.paladin",HandoffPackVersion())));
    }

    [HandoffPackFact]
    public Task HandoffP4_NativePackDropWaitsForDraftAndPreservesAttachments() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        try
        {
            var suppressed = true;
            var services = new ServiceCollection().AddFgoPet([]);
            services.AddSingleton<Func<DesktopActivity>>(() => new DesktopActivity(suppressed, false, false, true));
            await using var provider = services.BuildServiceProvider();
            var result = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>().InstallAsync(HandoffPackPath(), default);
            Assert.True(result.Installed, result.Failure?.Message);
            provider.GetRequiredService<AppRuntime>().SetActiveRole(new("official.mash.paladin", "paladin", HandoffPackVersion(), "mash_kyrielight"));
            var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
            desktop.ShowPortrait();
            var channel = new AttachmentChannel();
            var bridge = provider.GetRequiredService<CompanionStageBridge>();
            await bridge.OnConnectedAsync(channel, default);
            var pet = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
            await Until(() => Bool(pet, "pauseRendering && !!pet.dataset.handoffDecodedCount"), "suspended preload");
            Assert.False(await Bool(pet, "pet.dataset.handoffReady === 'true'"));
            suppressed = false;
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'true'"), "P4 renderer preload");
            Assert.True(await Bool(pet, "Number(document.querySelector('#pet').dataset.handoffDecodedBytes) <= 72*1024*1024 && Number(document.querySelector('#pet').dataset.handoffDecodedCount) === 1558"));
            Assert.True(await Bool(pet, "Number(document.querySelector('#pet').dataset.handoffFlowBytes) <= 32*1024*1024"));
            // Whitelist rejects undeclared names and stale keys.
            var denied = await pet.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new {
                expression = "(async()=>{let x=await StageHost.call('character.handoff.capability');let a=await fetch('character.bundle?handoff=runtime.js&key='+x.key),b=await fetch('character.bundle?handoff=textures.bin&key='+ '0'.repeat(64));return a.status===404&&b.status===404})()",
                awaitPromise = true, returnByValue = true
            }));
            Assert.True(JsonDocument.Parse(denied).RootElement.GetProperty("result").GetProperty("value").GetBoolean());
            var native = Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow);
            // Test source is a WPF FileDrop data object. Real Explorer drag was accepted in P2.
            var ctor = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
            var rect = JsonDocument.Parse(await Js(pet, "JSON.stringify([document.querySelector('#pet').getBoundingClientRect().x,document.querySelector('#pet').getBoundingClientRect().y,document.querySelector('#pet').getBoundingClientRect().width,document.querySelector('#pet').getBoundingClientRect().height,innerWidth,innerHeight])")).RootElement.GetString()!;
            var g = JsonSerializer.Deserialize<double[]>(rect)!;
            var validRect = new Rect((g[0]+g[2]*30/256)*native.ActualWidth/g[4], (g[1]+g[3]*18/256)*native.ActualHeight/g[5],
                g[2]*196/256*native.ActualWidth/g[4],g[3]*206/256*native.ActualHeight/g[5]);
            var bodyRegions = typeof(StageR4Desktop).GetField("petAttachmentRegions", BindingFlags.Instance|BindingFlags.NonPublic)!;
            Point? HitPoint() => ((Rect[])bodyRegions.GetValue(desktop)!).Select(r=>Rect.Intersect(r,validRect))
                .Where(r=>!r.IsEmpty && r.Width>1 && r.Height>1)
                .OrderByDescending(r=>r.Width*r.Height)
                .Select(r=>(Point?)new Point(r.X+r.Width/2,r.Y+r.Height/2)).FirstOrDefault();
            await Until(() => Task.FromResult(HitPoint() is not null), "actual native body hit");
            var point = HitPoint()!.Value;
            DragEventArgs Route(RoutedEvent evt, string file, Point? p = null)
            {
                var e = (DragEventArgs)ctor.Invoke(new object[] { new DataObject(DataFormats.FileDrop, new[] { file }),
                    DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy, pet, native.TranslatePoint(p ?? point, pet) });
                e.RoutedEvent = evt;
                pet.RaiseEvent(e);
                return e;
            }
            async Task Idle() {
                await Until(() => Bool(pet, "!document.querySelector('#pet').classList.contains('handoff-active')"), "return idle");
                await Task.Delay(125);
            }
            async Task Capture(WebView2CompositionControl web, string name)
            {
                var review = Path.Combine(AppContext.BaseDirectory, "handoff-review");
                Directory.CreateDirectory(review);
                using var stream = File.Create(Path.Combine(review, name + ".png"));
                await web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, stream);
            }
            var existing = Path.Combine(state.Root, "existing.md");
            await File.WriteAllTextAsync(existing, "existing attachment");
            Assert.True(await desktop.ReceiveDroppedAttachmentAsync(existing));
            var letter = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
            await Until(() => Bool(letter, "selectedContexts.length === 1"), "existing attachment");
            await Js(letter, "document.querySelector('#draft').value='retained draft';document.querySelector('#draft').dispatchEvent(new Event('input'));");
            var incoming = Path.Combine(state.Root, "incoming.md");
            await File.WriteAllTextAsync(incoming, "new test attachment");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            desktop.BeforeDroppedAttachmentRead = _ => gate.Task;
            // The old pack's own catch animation changes the active alpha mask. Wait until it settles.
            await Task.Delay(1200);
            await Until(() => Task.FromResult(HitPoint() is not null), "settled native body hit");
            point=HitPoint()!.Value;
            var entered=Route(DragDrop.PreviewDragEnterEvent, incoming);
            if (entered.Effects!=DragDropEffects.Copy)
            {
                foreach (var name in new[]{"HandoffReady","HandoffCanHover","HandoffAvailable"})
                    output.WriteLine("{0}: {1}",name,typeof(StageR4Desktop).GetProperty(name,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(desktop));
                output.WriteLine("Point {0}, region {1}, coords {2}",point,validRect,JsonSerializer.Serialize((Rect[])bodyRegions.GetValue(desktop)!));
            }
            Assert.Equal(DragDropEffects.Copy, entered.Effects);
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'drag'"), "native hover");
            var enteredAt = Stopwatch.StartNew();
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDropEvent, incoming).Effects);
            await Until(() => Bool(pet, "['catch','carry','pending'].includes(document.querySelector('#pet').dataset.handoffPhase)"), "catch immediately");
            output.WriteLine("Catch became observable in {0} ms (file read still blocked)", enteredAt.ElapsedMilliseconds);
            try { await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'pending'"), "hold until attachment result"); }
            catch
            {
                output.WriteLine(await Js(pet, "JSON.stringify({...document.querySelector('#pet').dataset, active:document.querySelector('#pet').classList.contains('handoff-active')})"));
                foreach (var n in new[]{"HandoffReady","HandoffCanHover","HandoffAvailable"})output.WriteLine("{0}: {1}",n,typeof(StageR4Desktop).GetProperty(n,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(desktop));
                foreach (var n in new[]{"handoffActive","handoffPending","handoffCancelled","handoffResultSent"})output.WriteLine("{0}: {1}",n,typeof(StageR4Desktop).GetField(n,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(desktop));
                throw;
            }
            Assert.True(await Bool(letter, "selectedContexts.length === 1 && document.querySelector('#draft').value === 'retained draft'"));
            Assert.Equal(JsonValueKind.Undefined, channel.Sent.ValueKind);
            await Capture(pet, "01-pending");
            gate.SetResult();
            await Until(() => Bool(letter, "selectedContexts.length === 2 && selectedContexts.some(x=>x.text==='new test attachment')"), "actual draft attachment");
            await Capture(letter, "02-draft");
            await Idle();
            Assert.Equal(JsonValueKind.Undefined, channel.Sent.ValueKind);
            Assert.True(await Bool(letter, "document.querySelector('#draft').value === 'retained draft'"));
            desktop.BeforeDroppedAttachmentRead = null;
            // Invalid source fails after release, preserving both earlier entries.
            var absent = Path.Combine(state.Root, "absent.md");
            point=HitPoint()!.Value;
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDragEnterEvent, absent).Effects);
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'drag'"), "invalid fixture hover");
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDropEvent, absent).Effects);
            await Idle();
            Assert.True(await Bool(letter, "selectedContexts.length === 2"));
            // Native leave cancels before any read; no success or new attachment.
            var readStarted = false;
            desktop.BeforeDroppedAttachmentRead = _ => { readStarted = true; return Task.CompletedTask; };
            point=HitPoint()!.Value;
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDragEnterEvent, incoming).Effects);
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'drag'"), "cancel hover");
            Route(DragDrop.PreviewDragLeaveEvent, incoming);
            await Idle();
            Assert.False(readStarted);
            Assert.True(await Bool(letter, "selectedContexts.length === 2"));
            // Intervening removal bumps revision and invalidates an in-flight attachment.
            var staleGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            desktop.BeforeDroppedAttachmentRead = _ => staleGate.Task;
            point=HitPoint()!.Value;
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDragEnterEvent, incoming).Effects);
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'drag'"), "stale hover");
            Assert.Equal(DragDropEffects.Copy, Route(DragDrop.PreviewDropEvent, incoming).Effects);
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffPhase === 'pending'"), "stale pending");
            var id = bridge.GetViewState().ActiveLetterId;
            var selected = JsonDocument.Parse(await Js(letter, "selectedContexts[1].id")).RootElement.GetString()!;
            await Command(letter, "letter.context.remove", new { letterId = id, kind = "file", contextId = selected });
            staleGate.SetResult();
            await Idle();
            var attached = await Command(letter, "letter.attachment.state", new { letterId = id });
            Assert.Single(attached.GetProperty("contexts").EnumerateArray());
            Assert.Equal(JsonValueKind.Undefined, channel.Sent.ValueKind);
            var runtime = provider.GetRequiredService<AppRuntime>();
            runtime.SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'false'"), "unrecognized role falls back");
            runtime.SetActiveRole(new("official.mash.paladin", "paladin", HandoffPackVersion(), "mash_kyrielight"));
            await Until(() => Bool(pet, "document.querySelector('#pet').dataset.handoffReady === 'true'"), "verified role reload");
            output.WriteLine("Native drop, pending, success, missing file, drag leave, stale draft, no automatic send, role switching passed.");
        }
        finally { }
    }, TimeSpan.FromSeconds(75));

    [Fact]
    public Task DialogueAttachments_WebViewSendsTwoSameNameFilesWithoutText() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var channel = new AttachmentChannel();
        var bridge = provider.GetRequiredService<CompanionStageBridge>();
        await bridge.OnConnectedAsync(channel, default);
        var files = new[] { "first", "second" }.Select(folder =>
            Path.Combine(Directory.CreateDirectory(Path.Combine(state.Root, folder)).FullName, "sample.md")).ToArray();
        await File.WriteAllTextAsync(files[0], "first");
        await File.WriteAllTextAsync(files[1], "second");
        Assert.True(await desktop.ReceiveDroppedAttachmentAsync(files[0]));
        var web = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        await Until(() => Bool(web, "selectedContexts.length === 1"), "first attachment");
        var letterId = bridge.GetViewState().ActiveLetterId;
        var scope = StageR4Desktop.InboxScope(Role, letterId);
        var original = System.Text.Encoding.UTF8.GetBytes("synthetic excerpt");
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)).ToLowerInvariant() + ".md";
        var managed = Path.Combine(Directory.CreateDirectory(Path.Combine(state.Root, "hermes-inbox", scope)).FullName, name);
        await File.WriteAllBytesAsync(managed, original);
        channel.Binding = JsonSerializer.SerializeToElement(new { scope, @object = name });
        var preview = await Command(web, "letter.attachment.access", new
            { letterId, turnId = "turn1", attachmentId = "file1", operation = "preview" });
        Assert.Equal("synthetic excerpt", preview.GetProperty("excerpt").GetString());
        Assert.False(preview.TryGetProperty("localPath", out _));
        await File.WriteAllTextAsync(managed, "tampered");
        await Js(web, """
            StageHost.call('letter.attachment.access', {letterId:state.id,turnId:'turn1',attachmentId:'file1',operation:'open'})
                .catch(e=>window.staleAttachment=e.message)
            """);
        await Until(() => Bool(web, "window.staleAttachment === 'ATTACHMENT_EXPIRED'"), "tamper check");
        desktop.PickLetterDocument = _ => files[1];
        await Js(web, "document.querySelector('#chooseLetterFile').click()");
        await Until(() => Bool(web, "selectedContexts.length === 2 && document.querySelector('#additionalLetterFiles button')"), "second attachment");
        await Js(web, "document.querySelector('#additionalLetterFiles button').click()");
        await Until(() => Bool(web, "selectedContexts.length === 1 && selectedContexts[0].text === 'first' && !changingImage"), "remove one");
        await Js(web, "document.querySelector('#chooseLetterFile').click()");
        await Until(() => Bool(web, "selectedContexts.length === 2 && !changingImage && !document.querySelector('#send').disabled"), "ready");
        await Js(web, "send()");
        await Until(() => Task.FromResult(channel.Sent.ValueKind == JsonValueKind.Object), "ordered letter.send");
        Assert.Equal("", channel.Sent.GetProperty("text").GetString());
        var items = channel.Sent.GetProperty("attachments").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.NotEqual(items[0].GetProperty("id").GetString(), items[1].GetProperty("id").GetString());
        Assert.Equal(new[] { "first", "second" }, items.Select(x => File.ReadAllText(x.GetProperty("localPath").GetString()!)));
        Assert.All(items, item => Assert.Equal(0, item.GetProperty("offset").GetInt32()));
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task DialogueAttachments_InlinePreviewsKeepCaptionAndZoomActions() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        await provider.GetRequiredService<CompanionStageBridge>().OnConnectedAsync(new AttachmentChannel(), default);
        var file = Path.Combine(state.Root, "sample.md");
        await File.WriteAllTextAsync(file, "fixture");
        Assert.True(await desktop.ReceiveDroppedAttachmentAsync(file));
        var web = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        await Until(() => Bool(web, """
            current() && state.caps.adapter?.capabilities?.managedAttachments &&
            envelope.dataset.state === 'open' && !changingImage && selectedContexts.length === 1
            """), "adapter and opened letter");
        await Js(web, """
            (() => {
              const canvas = document.createElement('canvas');
              canvas.width = 800; canvas.height = 320;
              const chart = canvas.toDataURL();
              canvas.height = 1132;
              const report = canvas.toDataURL();
              const call = StageHost.call;
              StageHost.call = (name, data, limit) => {
                if (name !== 'letter.attachment.access') return call(name, data, limit);
                window.lastAccess = data;
                const photo = data.attachmentId !== 'report';
                return Promise.resolve({image:photo ? chart : report,photo});
              };
              const article = document.createElement('article');
              article.id = 'previewFixture';
              article.style.cssText = 'position:fixed;top:0;width:440px';
              document.body.append(article);
              for (const id of ['report','chart']) article.append(inlineAttachment(current(), {turnId:'one'},
                {id,managed:true,title:id === 'chart' ? 'chart.png' : 'report.pdf'}));
            })()
            """);
        await Until(() => Bool(web, "document.querySelector('#previewFixture .letter-inline-photo img')?.naturalWidth === 800"), "photo");
        Assert.True(await Bool(web, """
            (() => {
              const photo = document.querySelector('#previewFixture .letter-inline-photo');
              const img = photo.querySelector('img');
              const frame = img.parentElement;
              const style = getComputedStyle(frame);
              const caption = photo.querySelector('.letter-sheet-title');
              return style.paddingLeft === '7px' && style.borderLeftWidth === '0px' && style.transform === 'none' &&
                getComputedStyle(frame, '::before').content !== 'none' && caption.getBoundingClientRect().left === frame.getBoundingClientRect().left &&
                caption.getBoundingClientRect().top >= frame.getBoundingClientRect().bottom &&
                photo.offsetHeight - img.offsetHeight < 50 && img.offsetWidth <= 440 &&
                photo.innerText.includes('chart.png') && document.querySelector('#previewFixture .letter-sheet-title').textContent === 'report.pdf';
            })()
            """));
        Assert.True(await Bool(web, """
            (() => {
              const sheet = document.querySelector('#previewFixture .letter-sheet');
              const page = sheet.querySelector('.letter-sheet-page');
              const pdf = page.querySelector('img');
              if (pdf.offsetWidth < page.clientWidth * .98 || pdf.offsetHeight <= page.clientHeight ||
                  Math.abs(pdf.offsetHeight / pdf.offsetWidth - 1132/800) > .01) return false;
              const grain = getComputedStyle(page, '::before').backgroundImage;
              const seam = getComputedStyle(page, '::after').backgroundImage;
              return grain.includes('grain.svg') && seam.includes('linear-gradient') &&
                page.querySelector('.letter-sheet-fold') && Math.abs(page.offsetWidth/sheet.offsetWidth - .675) < .01 &&
                !document.querySelector('#previewFixture .letter-plate-tag');
            })()
            """));
        await Js(web, """
            (() => {
              const article = document.querySelector('#previewFixture');
              const items = ['photo_1.png', 'screenshot.png'].map((title, index) =>
                ({id:'extra' + index, title, kind:'polaroid', managed:true}));
              for (const item of items) article.append(inlineAttachment(current(), {turnId:'two',attachments:items}, item));
              article.append(inlineAttachment(current(), {turnId:'three',attachments:[items[0]]}, items[0]));
            })()
            """);
        await Until(() => Bool(web, "document.querySelectorAll('#previewFixture .letter-inline-photo img').length === 4"), "multi-photo");
        Assert.True(await Bool(web, """
            (() => {
              const [,a,b,c] = document.querySelectorAll('#previewFixture .letter-plate-frame');
              const first = a.getBoundingClientRect(), second = b.getBoundingClientRect();
              return first.left === second.left && first.bottom < second.top &&
                getComputedStyle(a).transform === 'none' && getComputedStyle(b).transform === 'none' &&
                getComputedStyle(c).transform !== 'none';
            })()
            """));
        await Js(web, "document.querySelector('#previewFixture .letter-inline-photo img').click()");
        await Until(() => Bool(web, """
            document.querySelector('.attachment-viewer:not(.pdf) img')?.naturalWidth === 800 &&
            document.querySelector('.attachment-viewer:not(.pdf) img')?.naturalHeight === 320
            """), "open photo");
        Assert.True(await Bool(web, "lastAccess.operation === 'open' && lastAccess.attachmentId === 'chart'"));
        await Js(web, "closeZoom(); document.querySelector('#previewFixture .letter-sheet').click()");
        await Until(() => Bool(web, """
            document.querySelector('.attachment-viewer.pdf img')?.naturalWidth === 800 &&
            document.querySelector('.attachment-viewer.pdf img')?.naturalHeight === 1132
            """), "PDF viewer");
        Assert.True(await Bool(web, """
            (() => {
              const view = document.querySelector('.attachment-viewer');
              const img = view.querySelector('img');
              return img.offsetWidth === view.clientWidth && view.scrollHeight > view.clientHeight &&
                view.scrollWidth === view.clientWidth && Math.abs(img.offsetHeight / img.offsetWidth - 1132/800) < .01;
            })()
            """));
        await Js(web, "document.querySelector('.attachment-viewer img').click()");
        await Until(() => Bool(web, """
            (() => {
              const view = document.querySelector('.attachment-viewer.pdf');
              const img = view?.querySelector('img.is-enlarged');
              return !!img && img.offsetWidth > view.clientWidth && view.scrollWidth > view.clientWidth;
            })()
            """), "PDF zoom expands beyond viewer width");
        await Js(web, "document.querySelector('.attachment-viewer.pdf img').click()");
        await Until(() => Bool(web, """
            (() => {
              const view = document.querySelector('.attachment-viewer.pdf');
              const img = view?.querySelector('img:not(.is-enlarged)');
              return !!img && img.offsetWidth === view.clientWidth && view.scrollWidth === view.clientWidth;
            })()
            """), "PDF zoom returns to fit");
        await Js(web, "Array.from(document.querySelectorAll('.attachment-actions button')).find(b=>b.textContent==='另存为').click()");
        Assert.True(await Bool(web, "lastAccess.operation === 'save' && lastAccess.attachmentId === 'report'"));
        await Js(web, """
            (() => {
              closeZoom();
              const article = document.getElementById('previewFixture');
              const book = current(), turn = { turnId:'queued' };
              window.previewRequests = [];
              window.previewFinish = [];
              const call = StageHost.call;
              StageHost.call = (name, data, timeout) => {
                if (name === 'letter.attachment.cancel') {
                  window.cancelledView = data.view;
                  return Promise.resolve();
                }
                if (name !== 'letter.attachment.access') return call(name, data, timeout);
                previewRequests.push(data);
                return new Promise(resolve => previewFinish.push(resolve));
              };
              const source = inlineAttachment(book, turn, {id:'code',managed:true,title:'render.js'});
              article.replaceChildren(source);
              for (const id of ['a','b','c']) {
                const item = {id,managed:true,title:id+'.pdf'};
                const file = inlineAttachment(book, turn, item);
                article.append(file);
                if (inlineAttachment(book, turn, item, true) !== file) throw Error('stream redraw');
              }
              window.beforeSwitch = previewRequests.length;
              selectPreviewSession(makeBook('other'));
              previewFinish.forEach(resolve => resolve({excerpt:'stale'}));
            })()
            """);
        Assert.True(await Bool(web, """
            beforeSwitch === 2 && previewRequests.length === 2 && cancelledView === previewRequests[0].view &&
            previewRequests.every(x => x.attachmentId !== 'code') &&
            document.querySelectorAll('#previewFixture .letter-file-link').length === 4 &&
            !document.querySelector('#previewFixture .letter-sheet')
            """));
        await Js(web, """
            (() => {
              const book = current();
              const article = document.getElementById('previewFixture');
              const count = previewRequests.length;
              const previous = state.caps.adapter;
              state.caps.adapter = null;
              selectPreviewSession(book);
              const attachment = {id:'old',kind:'file',managed:true,title:'old.pdf'};
              const link = inlineAttachment(book, {turnId:'archived'}, attachment);
              article.replaceChildren(link);
              link.click();
              window.rollbackVerified = previewRequests.length === count &&
                link.textContent === 'old.pdf' && !document.querySelector('.attachment-actions') &&
                document.querySelector('#zoomModalBody h3').textContent === 'old.pdf';
              closeZoom();
              state.caps.adapter = previous;
              selectPreviewSession(book);
              book.fileDelivery = {phase:'processing',runId:'retry-run',followup:{turn:'archived',id:'old',title:'old.pdf'},
                text:'retry the same question'};
              state.runId = 'retry-run';
              renderEvent('turn.failed', {data:{roleId:state.roleId,letterId:state.id,runId:'retry-run'}});
            })()
            """);
        Assert.True(await Bool(web, "rollbackVerified && current().followup.id === 'old' && current().draft === 'retry the same question'"));
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task DialogueAttachments_ReadingMatrix() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        await provider.GetRequiredService<CompanionStageBridge>().OnConnectedAsync(new AttachmentChannel(), default);
        var file = Path.Combine(state.Root, "sample.md");
        await File.WriteAllTextAsync(file, "fixture");
        Assert.True(await desktop.ReceiveDroppedAttachmentAsync(file));
        var web = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        await Until(() => Bool(web, "current() && !changingImage && envelope.dataset.state === 'open' && selectedContexts.length === 1"), "open");
        var window = desktop.PropWindow(DeskPropKind.Letter)!;
        var folder = Environment.GetEnvironmentVariable("FGOPET_DIALOGUE_CAPTURE");
        await Js(web, """
            (() => {
              const call = StageHost.call;
              StageHost.call = (name, data, timeout) => {
                if (name !== 'letter.attachment.access') return call(name, data, timeout);
                if (data.attachmentId === 'missing') return Promise.reject(Error('ATTACHMENT_EXPIRED'));
                if (data.attachmentId === 'fallback') return Promise.reject(Error('PREVIEW_UNAVAILABLE'));
                const canvas = document.createElement('canvas');
                canvas.width = 800;
                canvas.height = data.attachmentId === 'portrait' ? 1132 : 380;
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = '#fff'; ctx.fillRect(0,0,800,canvas.height);
                ctx.fillStyle = '#50382f'; ctx.font = '32px Georgia'; ctx.fillText('Reading report',90,80);
                ['#a25951','#568475','#4f6784'].forEach((color,i)=>{
                  ctx.fillStyle=color;ctx.fillRect(90,135+i*60,560-i*90,34);
                });
                return Promise.resolve({image:canvas.toDataURL(),photo:data.attachmentId==='photo'});
              };
              const blocks = [], attachments = [];
              function line(text) { blocks.push({type:'text',text}); }
              function attach(id,title) {
                attachments.push({id,title,kind:id==='photo'?'polaroid':'file',managed:true});
                blocks.push({type:'file',ref:id});
              }
              line('第一段。源码见 '); attach('code','render.js'); line('，下方是报告。');
              attach('portrait','report.pdf');
              line('第二段。横向报告如下。');
              attach('wide','long-'.repeat(11)+'file.pdf');
              line('第三段。下方是图表。');
              attach('photo','chart.png');
              line('第四段。预览不可用时请查看 '); attach('fallback','fallback.pdf');
              line('，失效的附件为 '); attach('missing','missing.pdf'); line('。');
              StageTips?.hideLocal?.();
              selectedContexts = [];
              current().turns = [{id:'proof',turnId:'proof',role:'assistant',attachments,blocks,
                text:blocks.map(b=>b.text||'').join('')}];
              draw({reset:true});
            })()
            """);
        await Until(() => Bool(web, """
            document.querySelectorAll('#letterBody .letter-sheet').length === 2 &&
            document.querySelector('#letterBody .letter-inline-photo img')?.naturalWidth === 800 &&
            document.querySelector('#letterBody .letter-file-link:disabled')
            """), "preview fallback");
        foreach (var (width,height) in new[] { (1120,780), (860,640), (680,540) })
        foreach (var theme in new[] { "light", "dark" })
        {
            window.Width = width;
            window.Height = height;
            // CI work areas and DPI vary. Specify the CSS viewport directly so each reading layout is exercised.
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                JsonSerializer.Serialize(new { width, height, deviceScaleFactor = 1, mobile = false }));
            await Js(web, $"document.documentElement.dataset.theme='{theme}';pageEl.scrollTop=0");
            await Until(() => Bool(web, $"Math.abs(innerWidth-{width})<=1 && Math.abs(innerHeight-{height})<=1"), "size");
            await Task.Delay(120);
            var metrics = await Js(web, """
                (() => {
                  const body = document.querySelector('#letterBody .turn-body');
                  const lines = Array.from(body.querySelectorAll(':scope > p')).filter(x=>/第.段/.test(x.textContent));
                  const ys = lines.map(node=>{const r=document.createRange();r.selectNodeContents(node);return r.getBoundingClientRect().top;});
                  const drift = ys.map(y=>Math.abs((y-ys[0])/scale-Math.round((y-ys[0])/scale/30)*30));
                  const fallback = Array.from(body.querySelectorAll('.letter-file-link')).find(x=>x.textContent==='fallback.pdf');
                  const sheet=body.querySelector('.letter-sheet'), rect=sheet.getBoundingClientRect();
                  const hit=(x,y)=>document.elementFromPoint(rect.left+rect.width*x,rect.top+rect.height*y)?.closest('.letter-sheet')===sheet;
                  return {font:parseFloat(getComputedStyle(body).fontSize)*scale,drift,
                    hit:hit(.65,.45)&&!hit(.05,.8), fallback:!!fallback&&!fallback.disabled,
                    overflow:pageEl.scrollWidth-pageEl.clientWidth};
                })()
                """);
            output.WriteLine($"{width}x{height} {theme} {metrics}");
            using var doc = JsonDocument.Parse(metrics);
            var m = doc.RootElement;
            Assert.True(m.GetProperty("fallback").GetBoolean());
            Assert.True(m.GetProperty("hit").GetBoolean());
            Assert.Equal(0, m.GetProperty("overflow").GetInt32());
            Assert.Equal(4, m.GetProperty("drift").GetArrayLength());
            Assert.All(m.GetProperty("drift").EnumerateArray(), value => Assert.InRange(value.GetDouble(), 0, .5));
            if (!string.IsNullOrWhiteSpace(folder))
            {
                foreach (var side in new[] { "top", "bottom" })
                {
                    if (side == "bottom") await Js(web, "pageEl.scrollTop=pageEl.scrollHeight");
                    await Task.Delay(150);
                    await using var png = File.Open(Path.Combine(folder, $"{width}-{theme}-{side}.png"), FileMode.CreateNew);
                    await web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, png);
                }
            }
        }
    }, TimeSpan.FromSeconds(60));

    private const string Role = "official.mash";
    private const string Channel = "main:official.mash";

    private static string LocalMashPack => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FgoPet", "Packages", Role, "1.2.0");

    private sealed class LocalMashPackFactAttribute : FactAttribute
    {
        public LocalMashPackFactAttribute()
        {
            if (!File.Exists(Path.Combine(LocalMashPack, "stage", "chibi.json")))
                Skip = "Requires the local official.mash 1.2.0 Stage pack.";
        }
    }

    private static string? FindPaladinPackArchive()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "artifacts", "releases", "external-test-20261207", "input",
                "official.mash.paladin-1.0.0.fgopetpack");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private sealed class PaladinPackFactAttribute : FactAttribute
    {
        public PaladinPackFactAttribute()
        {
            if (FindPaladinPackArchive() is null)
                Skip = "Requires official.mash.paladin-1.0.0.fgopetpack in artifacts/releases/external-test-20261207/input.";
        }
    }

    [PaladinPackFact]
    public Task Stage_installs_activates_paladin_pack_and_drives_greeting_branches_and_tap() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var activity = new DesktopActivity(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        var stage = await Web(() => desktop.PetStageWindow, "pet-stage-r4");

        var archive = FindPaladinPackArchive()!;
        var installation = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>()
            .InstallAsync(archive, CancellationToken.None);
        Assert.True(installation.Installed, installation.Failure?.Message ?? installation.Failure?.Code.ToString());
        await provider.GetRequiredService<FgoPet.Core.Packs.IArtPackageRepository>().ScanAsync(CancellationToken.None);

        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        var list = await Command(settings, "settings.pack.list");
        Assert.Contains(list.EnumerateArray(), item => item.GetProperty("id").GetString() == "official.mash.paladin");

        await Command(settings, "settings.pack.activate", new
        {
            id = "official.mash.paladin",
            appearanceId = "paladin",
            version = "1.0.0",
        });
        await Until(() => Bool(stage, """
            (() => {
                const pet = document.querySelector('#pet');
                if (!pet.classList.contains('chibi-live') || pet.hidden) return false;
                const canvas = pet.querySelector('canvas');
                return canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height)
                    .data.some((alpha, i) => i % 4 === 3 && alpha > 0);
            })()
            """), "paladin pack renders pixels");

        await Command(desk, "character.action", new { id = "greet_proactive" });
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'greet_proactive'"), "greet_proactive active");
        await Command(stage, "proactive.click");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'greet_ack'"), "click switches greeting to ack branch");
        await Until(() => Bool(stage, "['sit', 'sleep'].includes(document.querySelector('#pet').dataset.state)"), "ack settles back to idle");

        await Command(stage, "proactive.click");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'react_touch'"), "idle click triggers react_touch");
    }, TimeSpan.FromSeconds(75));

    [LocalMashPackFact]
    public Task Stage_switches_to_local_1_2_0_renders_pixels_and_returns_prop() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var activity = new DesktopActivity(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        var runtime = provider.GetRequiredService<AppRuntime>();
        runtime.SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        desktop.ShowPortrait();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        Assert.True(await Bool(desk, "!document.querySelector('#pet')"));
        var stage = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        var petWindow = Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow);
        await Js(desk, "document.querySelector('#ear').click()");
        await Until(() => Bool(desk, "document.querySelector('#drawer').hidden"), "collapsed drawer");
        Assert.True(petWindow.IsVisible);
        await Js(desk, "document.querySelector('#ear').click()");

        await Until(() => Bool(stage, """
            !document.querySelector('#pet').hidden && !document.querySelector('#pet').classList.contains('chibi-live') &&
                document.querySelector('#portrait').naturalWidth > 0
            """), "static portrait without a bundle");
        var archive = Path.Combine(state.Root, "mash.fgopetpack");
        System.IO.Compression.ZipFile.CreateFromDirectory(LocalMashPack, archive);
        var installation = await provider.GetRequiredService<FgoPet.Core.Packs.IPackInstaller>()
            .InstallAsync(archive, CancellationToken.None);
        Assert.True(installation.Installed, installation.Failure?.Code.ToString());
        await provider.GetRequiredService<FgoPet.Core.Packs.IArtPackageRepository>().ScanAsync(CancellationToken.None);

        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Command(settings, "settings.pack.activate", new { id = Role, appearanceId = "casual", version = "1.2.0" });
        await Until(() => Bool(stage, """
            (() => {
                const pet = document.querySelector('#pet');
                if (!pet.classList.contains('chibi-live') || pet.hidden) return false;
                const canvas = pet.querySelector('canvas');
                return canvas.toDataURL().startsWith('data:image/png') &&
                    canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height)
                        .data.some((alpha, i) => i % 4 === 3 && alpha > 0);
            })()
            """), "verified 1.2.0 canvas pixels");

        var timing = await Js(stage, "performance.getEntriesByName('character.bundle').at(-1)?.duration");
        Assert.InRange(double.Parse(timing, System.Globalization.CultureInfo.InvariantCulture), 0, 2000);
        output.WriteLine($"Verified bundle to WebView2 round trip: {timing} ms");
        await MeasureBundleTransport(stage);
        await Js(stage, """
            fetch('character.bundle', { method: 'POST' }).then(r => window.bundlePost = r.status)
            """);
        await Until(() => Bool(stage, "window.bundlePost === 403"), "bundle endpoint rejects writes");
        await Js(desk, """
            fetch('https://pet-stage-r4.fgopet.invalid/pet-stage-r4/character.bundle')
                .then(r => window.bundleDenied = !r.ok, () => window.bundleDenied = true)
            """);
        await Until(() => Bool(desk, "window.bundleDenied === true"), "drawer cannot fetch character bundle");
        await Js(stage, """
            Promise.all([
                fetch('character.bundle?clip=run').then(r => r.ok ? r.json() : null),
                fetch('character.bundle?clip=%2F').then(r => r.status),
                fetch('character.bundle?clip=unknown').then(r => r.status),
                fetch('character.bundle?clip=run', { method:'POST' }).then(r => r.status)
            ]).then(([frames, malformed, unknown, write]) => {
                window.clipChecks = Object.values(frames || {}).some(uri => uri.startsWith('data:image/png;base64,')) &&
                    malformed === 404 && unknown === 404 && write === 403;
            }, () => { window.clipChecks = false; });
            """);
        await Until(() => Bool(stage, "window.clipChecks === true"), "clip resources are verified, scoped and read-only");
        await Js(stage, """
            (() => {
                const render = ChibiCanvasPlayer.prototype.render;
                const started = performance.now();
                let frames = 0;
                window.observedActions = {};
                ChibiCanvasPlayer.prototype.render = function (...args) {
                    frames++;
                    const action = document.querySelector('#pet').dataset.state;
                    window.observedActions[action] = (window.observedActions[action] || 0) + 1;
                    return render.apply(this, args);
                };
                setTimeout(() => {
                    ChibiCanvasPlayer.prototype.render = render;
                    window.observedFps = frames * 1000 / (performance.now() - started);
                }, 2000);
            })()
            """);
        await Until(() => Bool(stage, "Number.isFinite(window.observedFps)"), "render cadence");
        var fps = await Js(stage, "window.observedFps");
        output.WriteLine(await Js(stage, "JSON.stringify(window.observedActions)"));
        Assert.InRange(double.Parse(fps, System.Globalization.CultureInfo.InvariantCulture), 4.5, 6.5);
        output.WriteLine($"Canvas renderer idle cadence: {fps} fps");

        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(petWindow, out var home));
        await Open(desk, "focus");
        var focus = await Web(() => desktop.PropWindow(DeskPropKind.Focus), "focus-timer-r4");
        await Until(() => Bool(desk, "document.querySelector('[data-kind=focus]').classList.contains('taken')"), "occupied slot");
        await Command(focus, "prop.stow");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'catch'"), "pet catches prop");
        await Until(() => Bool(stage, "['sit', 'sleep'].includes(document.querySelector('#pet').dataset.state)"), "pet back at rest");
        await Until(() => Bool(desk, "!document.querySelector('[data-kind=focus]').classList.contains('taken')"), "restored slot");
        Assert.False(desktop.PropWindow(DeskPropKind.Focus)!.IsVisible);
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(petWindow, out var returned));
        Assert.Equal(home, returned);

        await Open(desk, "focus");
        await Until(() => Bool(desk, "document.querySelector('[data-kind=focus]').classList.contains('taken')"), "reopened focus");
        await Command(focus, "prop.stow");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'run'"), "pet runs to prop");
        await Command(stage, "character.grab");
        await Command(stage, "character.release");
        Assert.False(desktop.PropWindow(DeskPropKind.Focus)!.IsVisible);
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(petWindow, out returned));
        Assert.Equal(home, returned);
        await Until(() => Bool(desk, "!document.querySelector('[data-kind=focus]').classList.contains('taken')"), "restored slot after interrupt");

        activity = new DesktopActivity(false, true, false, true);
        var proactive = provider.GetRequiredService<StageProactiveRoutes>();
        await Until(() => Task.FromResult(proactive.RecentlyUsedDesktop), "recent desktop input");
        await Open(desk, "focus");
        await Until(() => Bool(desk, "document.querySelector('[data-kind=focus]').classList.contains('taken')"), "opened focus during recent input");
        await Command(focus, "prop.stow");
        await Until(() => Task.FromResult(desktop.PropWindow(DeskPropKind.Focus)?.IsVisible == false), "direct stow during recent input");
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(petWindow, out returned));
        Assert.Equal(home, returned);
    }, TimeSpan.FromSeconds(75));

    private async Task MeasureBundleTransport(WebView2CompositionControl stage)
    {
        var hooks = stage.Dispatcher.Hooks;
        var operations = new Dictionary<DispatcherOperation, long>();
        var longest = 0d;
        void Started(object? sender, DispatcherHookEventArgs e) => operations[e.Operation] = Stopwatch.GetTimestamp();
        void Completed(object? sender, DispatcherHookEventArgs e)
        {
            if (operations.Remove(e.Operation, out var started))
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        hooks.OperationStarted += Started;
        hooks.OperationCompleted += Completed;
        try
        {
            await Js(stage, """
                (async () => {
                    window.bundleTransport = [];
                    for (let i = 0; i < 3; i++) {
                        const start = performance.now();
                        const response = await fetch('character.bundle', { mode:'same-origin', cache:'no-store' });
                        const bundle = await response.json();
                        window.bundleTransport.push({
                            ms: performance.now() - start,
                            ok: response.ok && response.headers.get('Cache-Control') === 'no-store' &&
                                bundle?.clipIds?.length === 7 && !Object.hasOwn(bundle, 'clipPngUris')
                        });
                    }
                })().catch(() => { window.bundleTransportFailed = true; })
                """);
            await Until(() => Bool(stage, "window.bundleTransport?.length === 3 || window.bundleTransportFailed"), "repeated bundle transport");
            Assert.True(await Bool(stage, "window.bundleTransport.length === 3 && window.bundleTransport.every(x => x.ok)"));
            output.WriteLine($"Verified cached bundle round trips: {await Js(stage, "window.bundleTransport.map(x => x.ms)")} ms");
        }
        finally
        {
            hooks.OperationStarted -= Started;
            hooks.OperationCompleted -= Completed;
        }
        output.WriteLine($"Longest WPF dispatcher operation during bundle transfers: {longest:F1} ms");
    }

    [Theory]
    [InlineData(DeskPropKind.Settings, "settings-folio-r4", ".tabrail")]
    [InlineData(DeskPropKind.Todo, "todo-clipboard-r4", ".empty-title-input", "#pencil-hit", "#spring-hit")]
    [InlineData(DeskPropKind.Journal, "journal-diary-v5", "#page-left", "#clasp-close-hit")]
    [InlineData(DeskPropKind.Letter, "chat-envelope-r4", "#flap")]
    public Task Stage_native_hit_test_accepts_visible_prop_controls(
        DeskPropKind kind, string folder, params string[] selectors) => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, kind.ToString().ToLowerInvariant());
        var web = await Web(() => desktop.PropWindow(kind), folder);
        var window = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(kind));

        foreach (var selector in selectors)
        {
            await Until(async () =>
            {
                var result = await Js(web, $$"""
                    (() => {
                        const root = document.querySelector('#todo-overview:not([hidden])')?.shadowRoot ?? document;
                        const selector = {{JsonSerializer.Serialize(selector)}};
                        const rect = (root.querySelector(selector) ?? document.querySelector(selector))?.getBoundingClientRect();
                        return rect?.width > 0 && rect.height > 0 ? [rect.x + rect.width / 2, rect.y + rect.height / 2] : null;
                    })()
                    """);
                var center = JsonSerializer.Deserialize<double[]>(result);
                return center is [var x, var y] && window.HitTestLocal(new System.Windows.Point(x, y));
            }, $"{folder} native hit for {selector}");
        }
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task Stage_focus_hit_test_follows_shutter_and_accepts_ruby() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        // An onboarding overlay has its own native input region. Test the shutter in isolation.
        Assert.True(provider.GetRequiredService<StageR4PreferenceStore>()
            .TryUpdate(current => current with { SeenTips = ["focus.shutter"] }));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "focus");
        var web = await Web(() => desktop.PropWindow(DeskPropKind.Focus), "focus-timer-r4");
        var window = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(DeskPropKind.Focus));
        var ruby = new System.Windows.Point(385, 87);
        var closedEdge = new System.Windows.Point(230, 304);
        var belowClosedShutter = new System.Windows.Point(230, 365);
        await provider.GetRequiredService<FocusDesktopPlugin>().StartAsync(CancellationToken.None);

        await Until(() => Task.FromResult(window.HitTestLocal(ruby)), "ruby native hit");
        Assert.False(window.HitTestLocal(closedEdge));
        Assert.False(window.HitTestLocal(belowClosedShutter));
        Assert.True(await Bool(web, "!document.querySelector('#rigBar')"));
        await Until(() => Bool(web, """
            (() => {
                const layers = [...document.querySelectorAll('[data-layer] img')];
                return layers.length === 26 && layers.every(image => image.complete && image.naturalWidth === 825);
            })()
            """), "all 26 cel layers decoded");

        Task Mouse(object input) => web.CoreWebView2.CallDevToolsProtocolMethodAsync(
            "Input.dispatchMouseEvent", JsonSerializer.Serialize(input));
        await Mouse(new { type = "mousePressed", x = 445, y = 165, button = "left", buttons = 1, clickCount = 1 });
        await Mouse(new { type = "mouseMoved", x = 445, y = 232.2, button = "left", buttons = 1 });
        await Until(() => Bool(web, """
            Math.abs(document.querySelector('[data-layer="13-shutter"]').getBoundingClientRect().top - 198.8) < 1
            """), "shutter follows 67.2 DIP drag over 120 logical pixels");
        await Until(() => Task.FromResult(window.HitTestLocal(closedEdge)), "dragged shutter native hit");
        await Mouse(new { type = "mouseReleased", x = 445, y = 232.2, button = "left", clickCount = 1 });

        await Js(web, "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))");
        await Until(() => Task.FromResult(!window.HitTestLocal(closedEdge)), "closed shutter click-through");
        await Js(web, "document.querySelector('#shutterLatch').click()");
        await Until(() => Task.FromResult(window.HitTestLocal(belowClosedShutter)), "open shutter native hit");
        Assert.True(window.HitTestLocal(ruby));

        await Until(() => Bool(web, "!document.querySelector('#ruby').disabled"), "focus state ready");
        const string slider = "document.querySelector('#presetSlider')";
        Assert.True(await Bool(web, $"!{slider}.hidden"));
        await Js(web, $"{slider}.dispatchEvent(new KeyboardEvent('keydown', {{ key: 'End' }}))");
        await Until(() => Bool(web, "document.querySelector('#M10').getAttribute('aria-valuenow') === '5'"), "50 minute detent");
        await Js(web, $"{slider}.dispatchEvent(new KeyboardEvent('keydown', {{ key: 'ArrowLeft' }}))");
        await Until(() => Bool(web, "document.querySelector('#M10').getAttribute('aria-valuenow') === '2'"), "25 minute detent");
        await Mouse(new { type = "mouseWheel", x = 154, y = 84, deltaX = 0, deltaY = -48 });
        await Until(() => Bool(web, "document.querySelector('#M1').getAttribute('aria-valuenow') === '6'"), "minute wheel");
        await Js(web, "document.querySelector('#ruby').click()");
        await Until(() => Bool(web, "document.querySelector('#ruby').getAttribute('aria-label') === '暂停专注'"), "start");
        Assert.Equal(26, (await Command(web, "focus.state")).GetProperty("presetMinutes").GetInt32());
        Assert.True(await Bool(web, $"{slider}.getAttribute('aria-disabled') === 'true'"));
        await Js(web, $"{slider}.dispatchEvent(new KeyboardEvent('keydown', {{ key: 'End' }}))");
        await Until(() => Bool(web, "document.querySelector('#M1').getAttribute('aria-valuenow') === '5'"), "countdown borrows a minute");
        await Js(web, "document.querySelector('#ruby').click()");
        await Until(() => Bool(web, "document.querySelector('#ruby').getAttribute('aria-label') === '继续专注'"), "pause");
        await Until(() => Bool(web, """
            new DOMMatrix(getComputedStyle(document.querySelector('[data-layer="07b-pawl-brake"]')).transform).b > .069
            """), "paused pawl locks at four degrees");
        await Js(web, "document.querySelector('#ruby').click()");
        await Until(() => Bool(web, "document.querySelector('#ruby').getAttribute('aria-label') === '暂停专注'"), "resume");
        await Js(web, "document.querySelector('#reset').click()");
        await Until(() => Bool(web, "document.querySelector('#ruby').getAttribute('aria-label') === '开始专注'"), "reset");
        Assert.Equal("idle", (await Command(web, "focus.state")).GetProperty("status").GetString());
        await Until(() => Bool(web, "document.querySelector('#M1').textContent === '6'"), "reset settles on preset");
        Assert.True(await Bool(web, $"{slider}.getAttribute('aria-disabled') === 'false'"));

        await Js(web, "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))");
        await Until(() => Bool(web, "!document.querySelector('#stow').hidden"), "closed bottom catch");
        Assert.True(await Bool(web, $"{slider}.hidden"));
        await Js(web, "document.querySelector('#stow').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
        await Until(() => Task.FromResult(!window.IsVisible), "stow from bottom catch");
    }, TimeSpan.FromSeconds(75));

    [Fact]
    public Task Stage_slot_click_places_folded_props_and_wpf_double_click_stows_them() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        (DeskPropKind Kind, string Folder, string Shell, string Folded)[] props =
        [
            (DeskPropKind.Focus, "focus-timer-r4", "#stage", "document.querySelector('#stage').getBoundingClientRect().width <= 265"),
            (DeskPropKind.Todo, "todo-clipboard-r4", ".board-grip", "document.querySelector('#frame').dataset.state === 'folded'"),
            (DeskPropKind.Letter, "chat-envelope-r4", "#closedFootprint", "document.querySelector('#envelope').dataset.state === 'folded'"),
            (DeskPropKind.Journal, "journal-diary-v5", "#cover-open-hit", "document.querySelector('#book-stage').dataset.mode === 'closed' && document.documentElement.dataset.readerStatus === 'empty'"),
            (DeskPropKind.Settings, "settings-folio-r4", "#closed-folio", "document.querySelector('#desk').dataset.state === 'folded'"),
        ];
        foreach (var (kind, folder, shell, folded) in props)
        {
            var slot = $"document.querySelector('[data-kind={kind.ToString().ToLowerInvariant()}]')";
            await Js(desk, slot + ".click()");
            var web = await Web(() => desktop.PropWindow(kind), folder);
            var window = desktop.PropWindow(kind)!;
            await Until(() => Bool(web, folded), $"folded {kind}");
            var point = JsonSerializer.Deserialize<double[]>(await Js(web, $$"""
                (() => {
                    const r = document.querySelector({{JsonSerializer.Serialize(shell)}}).getBoundingClientRect();
                    return [r.x + .28 * r.width, r.y + .65 * r.height];
                })()
                """))!;
            await Until(() => Task.FromResult(window.HitTestLocal(new Point(point[0], point[1]))), $"{kind} native shell hit");

            // Invoke the same callbacks as WPF without moving the user's cursor. CDP bypasses the duplicate native forwarding.
            var adapter = typeof(WebView2CompositionControl);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var toDevice = PresentationSource.FromVisual(web).CompositionTarget.TransformToDevice;
            adapter.GetField("_mouselocation", flags)!.SetValue(web,
                new System.Drawing.Point((int)(point[0] * toDevice.M11), (int)(point[1] * toDevice.M22)));
            void Forward(string method, RoutedEvent route)
            {
                var input = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = route,
                    Source = web,
                };
                adapter.GetMethod(method, flags)!.Invoke(web, [input]);
            }
            Forward("OnMouseDown", Mouse.MouseDownEvent);
            Forward("OnMouseUp", Mouse.MouseUpEvent);
            await Task.Delay(80);
            Forward("OnMouseDoubleClick", System.Windows.Controls.Control.MouseDoubleClickEvent);
            Forward("OnMouseDown", Mouse.MouseDownEvent);
            Forward("OnMouseUp", Mouse.MouseUpEvent);

            await Until(() => Task.FromResult(!window.IsVisible), $"stowed {kind}");
            await Until(() => Bool(desk, $"!{slot}.classList.contains('taken')"), $"restored {kind} slot");
        }
    }, TimeSpan.FromSeconds(100));

    [Fact]
    public Task Stage_prop_state_preserves_occupancy_until_stowed_and_open_sources_send_initial_state() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        var window = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(DeskPropKind.Settings));
        const string taken = "document.querySelector('[data-kind=settings]').classList.contains('taken')";
        await Until(() => Bool(desk, taken), "occupied settings slot");
        await Js(settings, "StageHost.on('prop.open', event => window.lastInitialState = event.initialState)");
        await Js(settings, "StageHost.on('prop.attention', () => window.slotRecall = true)");
        await Js(desk, "document.querySelector('[data-kind=settings]').click()");
        await Until(() => Bool(settings, "window.slotRecall === true"), "occupied slot recalls its window");
        Assert.Equal("null", await Js(settings, "window.lastInitialState ?? null"));

        await Command(settings, "prop.state", new { state = "folded" });
        Assert.True(window.IsVisible);
        Assert.True(await Bool(desk, taken));
        await Open(desk, "settings");
        await Until(() => Bool(settings, "window.lastInitialState === 'open'"), "initial state from explicit open command");

        await Command(settings, "prop.stow");
        await Until(() => Task.FromResult(!window.IsVisible), "stowed settings window");
        await Until(() => Bool(desk, $"!({taken})"), "available settings slot");

        var previous = System.Windows.Forms.Cursor.Position;
        try
        {
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            Assert.True(SetCursorPos(area.Left + area.Width / 2, area.Top + area.Height / 2));
            await Command(desk, "drawer.drag.start", new { kind = "settings" });
            await Until(() => Bool(desk, taken), "occupied slot while dragging");
            await Command(desk, "drawer.drag.end", new { kind = "settings", outside = false });
            await Until(() => Bool(desk, $"!({taken})"), "restored slot after drag cancel");
            await Command(desk, "drawer.drag.start", new { kind = "settings" });
            await Command(desk, "drawer.drag.end", new { kind = "settings", outside = true });
            await Until(() => Bool(settings, "window.lastInitialState === 'folded'"), "folded initial state from drawer drag");
            await Until(() => Bool(desk, taken), "occupied folded settings slot");
            Assert.True(window.IsVisible);

            var native = ((TransparentPropWindow)desktop.DrawerWindow!).PointToScreen(new Point(25, 75));
            Assert.True(SetCursorPos((int)native.X, (int)native.Y));
            await Command(settings, "window.drop", new { cancelled = true });
            Assert.True(window.IsVisible);
            await Command(settings, "window.drop", new { cancelled = false });
            await Until(() => Task.FromResult(!window.IsVisible), "manual return hides prop");
            await Until(() => Bool(desk, $"!({taken})"), "manual return restores slot");
        }
        finally { SetCursorPos(previous.X, previous.Y); }
    }, TimeSpan.FromSeconds(45));


    private sealed class LiveJournalFactAttribute : FactAttribute
    {
        public LiveJournalFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FGOPET_LIVE_JOURNAL_PROFILE")))
                Skip = "Opt-in isolated Hermes generation profile required";
        }
    }

    [LiveJournalFact]
    public Task Journal_v5_live_Hermes_writes_supplements_and_reads_offline() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        var bridge = provider.GetRequiredService<CompanionStageBridge>();
        await using var rpc = await StageRpcHost.StartAsync(state.Root, bridge, CancellationToken.None);
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "FgoPet.sln"))) repo = repo.Parent;
        Assert.NotNull(repo);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("FGOPET_JOURNAL_PYTHON") ?? "python")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-B", Path.Combine(repo.FullName, "adapters", "hermes-mash", "tests", "live_journal_reader.py") }
        };
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(100));
        await stderr;
        var digest = (await stdout).Trim();
        if (child.ExitCode != 0)
        {
            var code = digest.StartsWith("{") ? JsonDocument.Parse(digest).RootElement.GetProperty("code").GetString() : "NO_RESULT";
            Assert.Fail("Live journal failed: " + code);
        }
        Assert.Matches("^[0-9a-f]{64}$", digest);
        await Until(() => Task.FromResult(!bridge.IsConnected), "Hermes detached");
        var page = Assert.Single(bridge.ReadPrivateDiary());
        var body = page.GetProperty("bodyMarkdown").GetString()!;
        Assert.Equal(digest, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(body))), ignoreCase: true);
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow as TransparentPropWindow, "desk-drawer-r4");
        await Open(desk, "journal");
        var book = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        await Until(() => Bool(book, "document.documentElement.dataset.readerStatus==='loaded'"), "offline diary");
        Assert.True(await Js(book, "[...document.querySelectorAll('#stage-canvas .entry-prose')].map(e=>e.textContent).join('')") ==
            await Js(book, JsonSerializer.Serialize(body)));
    }, TimeSpan.FromSeconds(145));

    [Fact]
    public Task Journal_v5_large_archive_mounts_only_the_visible_spread() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var store = new StageOfflineMirrors(state.Root);
        var date = new DateTimeOffset(2028, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(0, 500).Select(i => JsonSerializer.SerializeToElement(new
        {
            id = $"diary_{date.AddDays(-i):yyyy-MM-dd}", roleId = Role, chapter = "diary", title = $"Note {i}",
            bodyMarkdown = string.Concat(Enumerable.Repeat("窗边的薄荷 mint 与下午的阳光。", 8)), updatedAtUtc = date.AddDays(-i)
        })).ToArray();
        store.ReplaceJournal(Role, rows[..50]);
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow as TransparentPropWindow, "desk-drawer-r4");
        await Open(desk, "journal");
        var clock = Stopwatch.StartNew();
        var book = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        await Until(() => Bool(book, "document.querySelector('#stage-canvas').dataset.entryCount==='50'"), "50 entries");
        output.WriteLine($"Cold open with 50 entries: {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        store.ReplaceJournal(Role, rows);
        await Until(() => Bool(book, "document.querySelector('#stage-canvas').dataset.entryCount==='500'"), "500 entries");
        output.WriteLine($"Expand to 500 including poll: {clock.ElapsedMilliseconds} ms");
        Assert.True(await Bool(book, "document.querySelectorAll('.entry-block').length<10 && document.querySelector('#page-left').innerText.includes('Note 0')"));
        await Js(book, "document.querySelector('#open-rib-reading-hit').click()");
        await Until(() => Bool(book, "document.querySelector('#book-stage').dataset.mode==='open' && document.querySelector('[data-cal-month=\"2028-02\"]')"), "March calendar");
        await Js(book, "document.querySelector('[data-cal-month=\"2028-02\"]').click()");
        Assert.True(await Bool(book, "document.querySelector('[data-cal-date=\"2028-02-29\"]').dataset.calHasMarker==='1'"));
        await Js(book, "document.querySelector('[data-cal-date=\"2028-02-29\"]').click()");
        await Until(() => Bool(book, "document.querySelector('#book-stage').dataset.mode==='open' && document.querySelector('#stage-canvas').innerText.includes('Note 1')"), "leap day anchor");
        await Js(book, "document.querySelector('#clasp-close-hit').click()");
        await Until(() => Task.FromResult(desktop.PropWindow(DeskPropKind.Journal)?.IsVisible != true), "close large archive");
    }, TimeSpan.FromSeconds(50));

    [Fact]
    public Task Journal_v5_reads_current_diary_directly_and_returns_to_desktop() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var mirrors = new StageOfflineMirrors(state.Root);
        var first = DateTimeOffset.UtcNow.AddDays(-1);
        var second = DateTimeOffset.UtcNow;
        void Put(string id, string chapter, string title, string body, DateTimeOffset date) =>
            mirrors.UpdateJournal(Role, JsonSerializer.SerializeToElement(new
            {
                id, roleId = Role, chapter, title, bodyMarkdown = body, createdAtUtc = date, updatedAtUtc = date,
            }));
        Put("diary_2027-02-04", "diary", "V5 older entry", "V5 earlier text", first);
        Put("diary_2027-03-10", "diary", "V5 latest entry", "V5 live bridge <b>literal</b>", second);
        Put("memo_v5_boundary", "memo", "V5 must not show memo", "Only in old notebook", second);
        Put("topic_v5_boundary", "topics", "V5 must not show topic", "Only in old notebook", second);

        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        provider.GetRequiredService<FgoPet.App.Bootstrap.IRuntimeDatabaseMigrator>().Migrate();
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow as TransparentPropWindow, "desk-drawer-r4");
        await Js(desk, "document.querySelector('[data-kind=journal]').click()");
        var book = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        await Until(() => Bool(book, "document.documentElement.dataset.readerStatus === 'loaded' && document.querySelector('#book-stage').dataset.mode === 'closed' && !document.querySelector('#closed-cover-img').hidden"), "drawer places closed journal");
        Assert.True(mirrors.HasUnreadJournal(Role, "diary"));
        Assert.True(await Bool(book, "!document.querySelector('.hit[title]') && [...document.querySelectorAll('button.hit')].every(b=>b.hasAttribute('aria-label'))"));
        Assert.False(await Bool(book, "!!document.querySelector('.stage-tip-card:popover-open')"));
        async Task AssertClearHover(string id)
        {
            var point = await Js(book, $$"""
                (() => {
                  const r = document.getElementById('{{id}}').getBoundingClientRect();
                  return {type:'mouseMoved', x:r.left+r.width/2, y:r.top+r.height/2};
                })()
                """);
            await book.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", point);
            await Until(() => Bool(book, $"document.getElementById('{id}').matches(':hover')"), $"hover {id}");
            await Js(book, $"document.getElementById('{id}').getAnimations().forEach(a=>a.finish())");
            Assert.True(await Bool(book, $$"""
                (() => {
                  const css = getComputedStyle(document.getElementById('{{id}}'));
                  return css.backgroundColor === 'rgba(0, 0, 0, 0)' && css.boxShadow === 'none' && css.borderWidth === '0px';
                })()
                """), $"Visible hover box on {id}");
        }
        await AssertClearHover("clasp-open-hit");
        await Js(book, """
            (() => {
              const call = StageHost.call;
              StageHost.call = async (name, data, timeout) => {
                const result = await call(name, data, timeout);
                if (name === 'tips.trigger' && data.id === 'journal.reader' && !data.manual)
                  window.autoJournalTip = result;
                return result;
              };
              document.querySelector('#clasp-open-hit').click();
            })()
            """);
        await Until(() => Bool(book, "!!window.autoJournalTip"), "journal ribbon guidance decision");
        if (await Bool(book, "autoJournalTip.shown"))
        {
            await Until(() => Bool(book, "document.querySelector('.stage-tip-card:popover-open')?.innerText.includes('香槟金')"), "journal ribbon guidance");
            await Js(book, "document.querySelector('.stage-tip-close').click()");
            await Until(() => Task.FromResult(new StageR4PreferenceStore(state.Root).Current.SeenTips?.Contains("journal.reader") == true), "automatic journal guidance seen");
        }
        else
        {
            // A fullscreen desktop or focus session suppresses automatic tips, but not requested help.
            Assert.True(await Bool(book, "autoJournalTip.reason === 'suppressed' && !document.querySelector('.stage-tip-card:popover-open')"));
        }
        await Js(book, "document.querySelector('.stage-tip-help').click()");
        await Until(() => Bool(book, "document.querySelector('.stage-tip-card:popover-open')?.innerText.includes('香槟金')"), "manual journal ribbon guidance");
        await Js(book, "document.querySelector('.stage-tip-close').click()");
        await Until(() => Task.FromResult(new StageR4PreferenceStore(state.Root).Current.SeenTips?.Contains("journal.reader") == true), "journal guidance seen");
        foreach (var hit in new[] { "clasp-close-hit", "prev-page-hit", "next-page-hit", "open-rib-index-hit", "open-rib-reading-hit" })
            await AssertClearHover(hit);
        await Until(() => Bool(book, "document.querySelector('#page-left').innerText.includes('V5 live bridge <b>literal</b>')"), "latest real-bridge entry");
        Assert.True(await Bool(book, "document.documentElement.dataset.readerStatus === 'loaded' && !document.querySelector('[data-edit-entry],[data-del-entry],[data-start-compose]')"));
        Assert.True(await Bool(book, "!document.body.innerText.includes('V5 must not show')"));
        Assert.True(await Bool(book, "getComputedStyle(document.body).backgroundImage === 'none' && getComputedStyle(document.body).backgroundColor === 'rgba(0, 0, 0, 0)' && !document.querySelector('.sidebar')"));
        var trial = desktop.PropWindow(DeskPropKind.Journal)!;
        await Until(() => Task.FromResult(trial.HitTestLocal(new Point(trial.ActualWidth / 2, trial.ActualHeight / 2))), "paper accepts input");
        Assert.False(trial.HitTestLocal(new Point(1, 1)));
        await Js(book, "document.querySelector('#open-rib-reading-hit').click()");
        await Until(() => Bool(book, "document.querySelector('#book-stage').dataset.mode === 'open' && !!document.querySelector('[data-cal-month=\"2027-02\"]')"), "dynamic month and completed turn");
        await Js(book, "document.querySelector('[data-cal-month=\"2027-02\"]').click(); document.querySelector('[data-cal-date=\"2027-02-04\"]').click()");
        await Until(() => Bool(book, "document.querySelector('#page-left').innerText.includes('V5 earlier text')"), "exact date entry");
        Assert.True(await Bool(book, "location.hash.length === 0 && !document.querySelector('#reader-toolbar,#reader-refresh,#reader-close,[data-pin-reading]') && !document.body.innerText.includes('麦金丝带已标记')"));
        mirrors.UpdateJournal(Role, JsonSerializer.SerializeToElement(new {
            id = "diary_2027-02-04", roleId = Role, chapter = "diary", title = "V5 older entry",
            bodyMarkdown = "V5 earlier text with automatic supplement", createdAtUtc = first, updatedAtUtc = second.AddSeconds(1),
        }));
        await Until(() => Bool(book, "document.querySelector('#page-left').innerText.includes('automatic supplement')"), "quiet auto-refresh preserves reading date");
        Put("week_2027-02-04", "diary", "Not private", "filtered weekly", second.AddSeconds(2));
        Put("pro_fixture", "diary", "Not private", "filtered silent", second.AddSeconds(3));
        Put("diary_2027-02-03", "diary", "Long", string.Concat(Enumerable.Repeat("分页 mixed 👩‍💻 日记。", 240)), first);
        await Until(() => Bool(book, "document.querySelector('#page-right .entry-prose') && document.querySelector('#stage-canvas').innerText.includes('automatic supplement')"), "long body crosses pages");
        Assert.True(await Bool(book, "!document.body.innerText.includes('filtered') && [...document.querySelectorAll('.page-plane .page-body')].every(p=>p.scrollHeight<=p.clientHeight+1 && getComputedStyle(p).overflowY!=='auto')"));
        const string visibleLong = "[...document.querySelectorAll('#stage-canvas [data-entry-id=diary_2027-02-03] .entry-prose')].map(p=>p.textContent).join('')";
        var firstPart = JsonSerializer.Deserialize<string>(await Js(book, visibleLong))!;
        await Js(book, "document.querySelector('#next-page-hit').click()");
        await Until(() => Bool(book, "Number(document.querySelector('#page-left [data-offset]')?.dataset.offset)>0 && document.querySelector('#book-stage').dataset.mode==='open'"), "continued text");
        var offset = await Js(book, "Number(document.querySelector('#page-left [data-offset]').dataset.offset)");
        await Js(book, "document.querySelector('#clasp-close-hit').click()");
        await Until(() => Task.FromResult(desktop.PropWindow(DeskPropKind.Journal)?.IsVisible != true), "close before resume");
        Assert.Equal(int.Parse(offset), provider.GetRequiredService<CompanionStageBridge>().ReadDiaryPosition()?.Offset);
        // Recreate the WebView so the saved continuation cannot come from its in-memory anchor.
        trial.Close();
        await Open(desk, "journal");
        book = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        Assert.NotSame(trial, desktop.PropWindow(DeskPropKind.Journal));
        await Until(() => Bool(book, $"document.querySelector('#page-left [data-offset]')?.dataset.offset === '{offset}'"), "stable anchor after reader recreation");
        Assert.False(await Bool(book, "!!document.querySelector('.stage-tip-card:popover-open')"));
        await Js(book, "document.querySelector('#open-rib-reading-hit').click()");
        await Until(() => Bool(book, "document.querySelector('.cal-grid-right') && document.querySelector('#book-stage').dataset.mode==='open'"), "calendar from gold ribbon");
        Assert.True(await Bool(book, "document.querySelectorAll('.cal-cell').length===42 && Math.abs(document.querySelector('.cal-grid-left').getBoundingClientRect().top-document.querySelector('.cal-grid-right').getBoundingClientRect().top)<1"));
        await Js(book, "document.querySelector('#open-rib-index-hit').click()");
        await Until(() => Bool(book, $"document.querySelector('#page-left [data-offset]')?.dataset.offset === '{offset}' && document.querySelector('#book-stage').dataset.mode==='open'"), "rose restores the continued page");
        var full = firstPart;
        var expected = string.Concat(Enumerable.Repeat("分页 mixed 👩‍💻 日记。", 240));
        for (var n = 0; n < 16; n++)
        {
            Assert.True(await Bool(book, "[...document.querySelectorAll('#stage-canvas .flow')].every(p=>p.scrollHeight<=p.clientHeight+1)"));
            full += JsonSerializer.Deserialize<string>(await Js(book, visibleLong));
            if (full.Length >= expected.Length) break;
            var previous = await Js(book, "Number(document.querySelector('#page-left [data-offset]').dataset.offset)");
            await Js(book, "document.querySelector('#next-page-hit').click()");
            await Until(() => Bool(book, $"Number(document.querySelector('#page-left [data-offset]')?.dataset.offset)>{previous} && document.querySelector('#book-stage').dataset.mode==='open'"), "next continuation");
        }
        Assert.Equal(expected, full);
        const string nextAtCenter = """
            (() => {
              const next = document.querySelector('#next-page-hit');
              const r = next.getBoundingClientRect(), clasp = document.querySelector('#clasp-close-hit').getBoundingClientRect();
              const target = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2);
              if (target?.closest('button') !== next || r.right > clasp.left) return false;
              target.click();
              return true;
            })()
            """;
        Assert.True(await Bool(book, nextAtCenter), "right page edge must not hit the clasp");
        await Until(() => Bool(book, "document.querySelector('#book-stage').dataset.mode==='open' && !document.querySelector('#stage-canvas [data-entry-id]') && document.querySelector('#next-page-hit').disabled"), "blank final spread");
        Assert.True(desktop.PropWindow(DeskPropKind.Journal)!.IsVisible);
        await Js(book, "document.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight'}))");
        Assert.True(await Bool(book, "document.querySelector('#next-page-hit').disabled && !document.querySelector('#stage-canvas [data-entry-id]')"));
        await Js(book, "document.querySelector('#open-rib-index-hit').click()");
        await Until(() => Bool(book, "document.querySelector('#book-stage').dataset.mode==='open' && Number(document.querySelector('#page-left [data-offset]')?.dataset.offset)>0"), "rose returns from blank spread");
        var endOffset = await Js(book, "Number(document.querySelector('#page-left [data-offset]').dataset.offset)");
        Put("diary_2027-03-06", "diary", "Newer", new string('x', 1700), second.AddMinutes(1));
        await Until(() => Bool(book, $"document.querySelector('#stage-canvas [data-entry-id=diary_2027-02-03]') && [...document.querySelectorAll('#stage-canvas [data-entry-id=diary_2027-02-03]')].some(e=>Number(e.dataset.offset)<={endOffset} && Number(e.dataset.offset)+e.querySelector('p').textContent.length>{endOffset}) && document.querySelector('#stage-canvas').dataset.entryCount==='4'"), "newer insert preserves the historical text anchor");
        Assert.False(await Bool(book, "document.querySelector('#stage-canvas').innerText.includes('Newer')"));
        await Js(book, "document.querySelector('#clasp-close-hit').click()");
        await Until(() => Task.FromResult(desktop.PropWindow(DeskPropKind.Journal)?.IsVisible != true), "return to desktop");
        Assert.DoesNotContain("journal-book-r4", book.CoreWebView2.Source);
        Assert.True(mirrors.HasUnreadJournal(Role, "topics"));
        Assert.True(mirrors.HasUnreadJournal(Role, "diary")); // Unseen insertion stayed off-screen.
        Assert.Equal(6, provider.GetRequiredService<CompanionStageBridge>().ReadJournal("diary").Count);
    }, TimeSpan.FromSeconds(45));



    [Fact]
    public Task Journal_v5_settings_opens_topics_and_memo_without_consuming_diary() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var mirrors = new StageOfflineMirrors(state.Root);
        var now = DateTimeOffset.UtcNow;
        foreach (var chapter in new[] { "topics", "memo", "diary" })
            mirrors.UpdateJournal(Role, JsonSerializer.SerializeToElement(new
            {
                id = chapter == "diary" ? "diary_2027-03-10" : chapter + "_fixture", roleId = Role, chapter,
                title = "Fixture " + chapter, bodyMarkdown = "未读正文 · 搜索摘录",
                source = new { platform = "web", url = "https://example.org/article" },
                createdAtUtc = now, updatedAtUtc = now,
            }));
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Until(() => Bool(settings, "!!document.querySelector('[data-chapter=topics]')"), "settings topics link");
        await Js(settings, "document.querySelector('[data-chapter=topics]').click()");
        var archive = await Web(() => desktop.PropWindow(DeskPropKind.JournalArchive), "journal-book-r4");
        await Until(() => Bool(archive, "!!document.querySelector('#tabs [data-chapter=topics][aria-current=true]') && !document.querySelector('.next').disabled"), "topics index");
        Assert.True(mirrors.HasUnreadJournal(Role, "topics"));
        Assert.Null(desktop.PropWindow(DeskPropKind.Journal));
        await Js(archive, "document.querySelector('.next').click()");
        await Until(() => Bool(archive, "document.querySelector('#book .topic-entry')?.innerText.includes('未读正文') && document.querySelector('#book .topic-entry').innerText.includes('example.org')"), "topic provenance");
        await Until(() => Task.FromResult(!mirrors.HasUnreadJournal(Role, "topics")), "only displayed topic acknowledged");
        await Open(desk, "settings");
        await Js(settings, "document.querySelector('[data-chapter=memo]').click()");
        await Until(() => Bool(archive, "document.querySelector('#book').innerText.includes('Fixture memo')"), "memo link");
        Assert.False(await Bool(archive, "!!document.querySelector('#tabs [data-chapter=diary]')"));
        Assert.True(mirrors.HasUnreadJournal(Role, "diary"));
    }, TimeSpan.FromSeconds(60));

    [Fact]
    public Task Journal_v5_shows_only_registered_process_images_and_opens_the_original() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var mirrors = new StageOfflineMirrors(state.Root);
        var cache = Path.Combine(state.Root, "journal-assets", Role);
        Directory.CreateDirectory(cache);
        var supplied = Environment.GetEnvironmentVariable("FGOPET_JOURNAL_PROCESS_IMAGE_TEST");
        var source = File.Exists(supplied) ? supplied! :
            Path.Combine(AppContext.BaseDirectory, "Stage", "Web", "journal-diary-v5", "layers", "open-spread.png");
        var bytes = File.ReadAllBytes(source);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(cache, sha + ".png"), bytes);

        var tamperedSha = new string('a', 64);
        File.WriteAllBytes(Path.Combine(cache, tamperedSha + ".png"), bytes);
        var now = DateTimeOffset.UtcNow;
        mirrors.UpdateJournal(Role, JsonSerializer.SerializeToElement(new
        {
            id = "diary_2027-03-10", roleId = Role, chapter = "diary", title = "留下原来的笔",
            bodyMarkdown = "外壳和笔还是用原版。后面我们对了一下袋口盖住纸片的关系。", createdAtUtc = now, updatedAtUtc = now,
            attachments = new[] {
                new { id = "todo-pocket", kind = "image", contentType = "image/png", title = "Todo 袋口实图", sha256 = sha },
                new { id = "gone", kind = "image", contentType = "image/png", title = "已缺失的旧图", sha256 = new string('b', 64) },
                new { id = "tampered", kind = "image", contentType = "image/png", title = "哈希不匹配", sha256 = tamperedSha },
            },
        }));

        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        provider.GetRequiredService<FgoPet.App.Bootstrap.IRuntimeDatabaseMigrator>().Migrate();
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow as TransparentPropWindow, "desk-drawer-r4");
        await Open(desk, "journal");
        var book = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        await Until(() => Bool(book, "document.querySelector('[data-process-asset=todo-pocket] img')?.naturalWidth > 0"), "registered process image");
        Assert.True(await Bool(book, "document.querySelector('.entry-prose').textContent.includes('袋口盖住纸片')"));
        await Js(book, "document.querySelector('[data-process-asset=todo-pocket] button').click()");
        await Until(() => Bool(book, "document.querySelector('#card-lightbox').open && document.querySelector('#lightbox-body img')?.naturalWidth > 0"), "original image opens");
        Assert.True(await Bool(book, "document.querySelector('#lightbox-body img').src === document.querySelector('[data-process-asset=todo-pocket] img').src"));
        Assert.True(await Bool(book, """
            (() => {
                const b=document.querySelector('[data-process-asset=todo-pocket] button');
                return b.classList.contains('is-mounted') && getComputedStyle(b).transform !== 'none' &&
                    getComputedStyle(b,'::before').content !== 'none';
            })()
            """));
        Assert.True(await Bool(book, "!document.querySelector('#reader-toolbar,[data-pin-reading]')"));
        var paperEvidence = Environment.GetEnvironmentVariable("FGOPET_JOURNAL_PASTED_CAPTURE");
        if (!string.IsNullOrEmpty(paperEvidence))
        {
            await Js(book, "document.querySelector('#card-lightbox').close(); document.querySelectorAll('[data-process-asset=gone],[data-process-asset=tampered]').forEach(e=>e.hidden=true)");
            await Task.Delay(180);
            using (var paper = File.Create(paperEvidence))
                await book.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, paper);
            await Js(book, "document.querySelectorAll('[data-process-asset=gone],[data-process-asset=tampered]').forEach(e=>e.hidden=false);document.querySelector('[data-process-asset=todo-pocket] button').click()");
        }
        var evidence = Environment.GetEnvironmentVariable("FGOPET_JOURNAL_PROCESS_CAPTURE");
        if (!string.IsNullOrEmpty(evidence))
        {
            using var screenshot = File.Create(evidence);
            await book.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, screenshot);
        }
        await Js(book, "document.querySelector('#card-lightbox').close()");
        await Until(() => Bool(book, "['gone','tampered'].every(id=>document.querySelector('[data-process-asset='+id+'] button')?.textContent.includes('暂不可用'))"), "missing and tampered files stay unavailable");
        Assert.Single(provider.GetRequiredService<CompanionStageBridge>().ReadJournal("diary"));
        await Js(book, "document.querySelector('#clasp-close-hit').click()");
        await Until(() => Task.FromResult(desktop.PropWindow(DeskPropKind.Journal)?.IsVisible != true), "return from read-only diary");
    }, TimeSpan.FromSeconds(55));


    [Fact]
    public Task Stage_desktop_opens_all_five_production_surfaces_and_preserves_local_data() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var mirrors = new StageOfflineMirrors(state.Root);
        var now = DateTimeOffset.UtcNow;
        mirrors.UpdateJournal(Role, JsonSerializer.SerializeToElement(new
        {
            id = "memo_r4", roleId = Role, chapter = "memo", title = "R4 memo",
            bodyMarkdown = "Original fixture fact", createdAtUtc = now, updatedAtUtc = now,
        }));
        Assert.True(mirrors.ReplaceLetters(Role, new("fixture", Channel, 1,
            [new("ltr_r4", "R4 archived letter", "Fixture", "sealed", now, 1, Turns:
                [JsonSerializer.SerializeToElement(new { turnId = "turn_r4", role = "assistant", text = "R4 cached reply" })])])));

        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        provider.GetRequiredService<FgoPet.App.Bootstrap.IRuntimeDatabaseMigrator>().Migrate();
        desktop.ShowLibrary();
        var drawer = Assert.IsType<DeskDrawerWindow>(desktop.DrawerWindow);
        var desk = await Web(() => drawer, "desk-drawer-r4");
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(drawer, out var left));
        Assert.Equal(System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Left, left.Left);
        await Js(desk, "document.querySelector('#ear').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true })); document.querySelector('#earMenu [data-act=side]')?.click()");
        await Until(async () => await Bool(desk, "document.documentElement.dataset.side === 'right'"), "right dock");
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(drawer, out var right));
        Assert.Equal(System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Right, right.Right);
        Assert.False(await Bool(desk, "!!document.querySelector('iframe, #whisper')"));
        await Until(() => Bool(desk, "document.querySelectorAll('.layer').length === 11 && [...document.querySelectorAll('.layer')].every(i => i.complete && i.naturalWidth > 0)"),
            "all eleven V-Design layers");

        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Until(() => Bool(settings, "document.querySelectorAll('.tabrail .tab').length === 5"), "five folio tabs");
        await Js(settings, "document.querySelector('[data-page=WindowSenses]').click()");
        Assert.False(await Bool(settings, "document.querySelector('#desk').innerText.includes('undefined')"));
        await Js(settings, "document.querySelector('[data-field-name=proactiveRemind][data-value=silent]').click()");
        await Until(() => Task.FromResult(new StageR4PreferenceStore(state.Root).Current.ProactiveRemind == "silent"),
            "persisted silent setting");

        await Open(desk, "letter");
        var letter = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        var letterWindow = desktop.PropWindow(DeskPropKind.Letter);
        Assert.NotNull(letterWindow);
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(drawer, out var drawerBounds));
        Assert.True(TransientSurfacePlacement.TryReadNativeBounds(letterWindow, out var letterBounds));
        Assert.True(drawerBounds.Left >= letterBounds.Right || drawerBounds.Right <= letterBounds.Left ||
            drawerBounds.Top >= letterBounds.Bottom || drawerBounds.Bottom <= letterBounds.Top);
        await Until(() => Bool(letter, "document.querySelector('#send').disabled"), "offline send gate");
        Assert.True(await Bool(letter, "document.querySelector('#imageTray').hidden && !document.querySelector('#carriers,#carrierPreview')"));
        Assert.False(await Bool(letter, "!!document.querySelector('#tear,#paperhead,#whisper,pre')"));
        await Until(() => Bool(letter, "!document.querySelector('#prevLetterBtn').disabled"), "offline letter list");
        await Js(letter, "document.querySelector('#prevLetterBtn').click()");
        await Until(() => Bool(letter, "!document.querySelector('#sealedBar').hidden && document.querySelector('#letterTitle').textContent.includes('R4 archived letter')"), "sealed letter");
        Assert.True(await Bool(letter, "document.querySelector('#continueLetterBtn').disabled"));
        await Js(letter, "document.querySelector('#flap').click()");
        await Until(() => Bool(letter, "document.querySelector('#envelope').dataset.state === 'folded'"), "folded envelope on desk");
        Assert.True(letterWindow.IsVisible);
        await Js(letter, "document.querySelector('#backClasp').click()");
        await Until(() => Task.FromResult(letterWindow?.IsVisible == false), "stowed envelope hide");

        await Command(settings, "drawer.open", new { kind = "journal", chapter = "memo" });
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.JournalArchive), "journal-book-r4");
        Assert.Equal("2", await Js(journal, "document.querySelectorAll('#tabs button').length"));
        await Js(journal, "document.querySelector('#tabs [data-chapter=memo]').click()");
        await Until(() => Bool(journal, "document.querySelector('#book').textContent.includes('R4 memo')"), "offline memo");
        var entries = await Command(journal, "journal.correct", new { id = "memo_r4", correctedFact = "Revised fixture fact" });
        Assert.Contains(entries.EnumerateArray(), item => item.GetProperty("bodyMarkdown").GetString() == "Revised fixture fact");
        Assert.Equal("pending_sync", Assert.Single(provider.GetRequiredService<CompanionStageBridge>().GetViewState()
            .Profile.MemoryCorrections).SyncState);

        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        await Until(() => Bool(todo, "!!document.querySelector('#todo-overview:not([hidden])')"), "Todo overview");
        const string root = "document.querySelector('#todo-overview').shadowRoot";
        await Js(todo, "document.querySelector('#pencil-hit').click()");
        await Until(() => Bool(todo, root + ".activeElement?.classList.contains('empty-title-input')"), "new paper focused");
        await Js(todo, root + ".activeElement.value='R4 Todo';" + root + ".activeElement.dispatchEvent(new KeyboardEvent('keydown', {key:'Enter',bubbles:true}))");
        await Until(() => Bool(todo, root + ".querySelector('#stack').textContent.includes('R4 Todo')"), "saved Todo display");
        await Js(todo, root + ".querySelector('#stack .paper').click()");
        await Until(() => Bool(todo, root + ".querySelector('.detail-title')"), "new Todo detail");
        await Js(todo, root + ".querySelector('[data-ear=mark]').click();" + root + ".querySelector('[data-mark=urgent]').click();");
        await Until(async () => Assert.Single((await Command(todo, "todo.list")).EnumerateArray()).GetProperty("priority").GetString() == "high", "priority saved on paper");
        await Js(todo, root + ".querySelector('[data-ear=ddl]').click();" + root + ".querySelector('[data-due=\"0\"]').click();");
        await Until(async () => Assert.Single((await Command(todo, "todo.list")).EnumerateArray()).GetProperty("dueAtUtc").ValueKind != JsonValueKind.Null, "deadline saved on paper");
        var item = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
        Assert.Equal("high", item.GetProperty("priority").GetString());
        Assert.NotEqual(JsonValueKind.Null, item.GetProperty("dueAtUtc").ValueKind);
        var completed = await Command(todo, "todo.completion", new
        {
            id = item.GetProperty("id").GetString(), expectedEtag = item.GetProperty("etag").GetString(), completed = true,
        });
        Assert.Equal("completed", completed.GetProperty("status").GetString());
        var focus = await Command(desk, "focus.state");
        Assert.Equal("idle", focus.GetProperty("status").GetString());
    }, TimeSpan.FromSeconds(75));

    [Fact]
    public Task Todo_original_clip_and_pen_keep_the_same_shell_across_fold_and_paper_creation() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        await Until(() => Bool(todo, "document.querySelector('#frame').dataset.state === 'open'"), "Todo opens");
        await Js(todo, "window.testTodoBoard=document.querySelector('#backboard-top');document.querySelector('#spring-hit').click()");
        await Until(() => Bool(todo, "document.querySelector('#frame').dataset.state === 'folded'"), "original clip folds");
        Assert.True(await Bool(todo, """
            (()=>{const h=document.querySelector('#todo-overview');
            return !h.hidden && h.parentElement.id==='frame' && h.shadowRoot.querySelector('.shell')===null &&
            document.querySelector('#clip-jaw-grooved').src.endsWith('/art/layers/clip-jaw-grooved.png') &&
            document.querySelector('#brass-pencil').src.endsWith('/art/layers/brass-pencil.png')})()
            """));
        await Js(todo, "document.querySelector('#pencil-hit').click()");
        await Until(() => Bool(todo, """
            (()=>{const h=document.querySelector('#todo-overview');
            return document.querySelector('#frame').dataset.state==='open' &&
            document.querySelector('#backboard-top')===window.testTodoBoard &&
            !h.hidden && h.shadowRoot.activeElement?.matches('.empty-title-input') &&
            document.querySelector('#frame .editor')===null})()
            """), "original pen opens the new paper without switching shells");
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task Todo_open_by_id_returns_to_the_target_paper_beyond_the_first_stack() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        for (int i = 0; i < 6; i++)
            await Command(todo, "todo.create", new { title = $"Paper {i}", priority = "low", steps = Array.Empty<string>() });
        var target = (await Command(todo, "todo.list"))[5];
        var id = target.GetProperty("id").GetString();
        const string root = "document.querySelector('#todo-overview').shadowRoot";
        await Command(desk, "drawer.open", new { kind = "todo", id });
        await Until(() => Bool(todo, root + ".querySelector('.detail-title')"), "linked paper");
        Assert.Equal(target.GetProperty("title").GetRawText(), await Js(todo, root + ".querySelector('.detail-title').value"));
        await Js(todo, root + ".querySelector('.detail-return-ink').click()");
        await Until(() => Bool(todo, root + ".activeElement?.dataset.id === " + JsonSerializer.Serialize(id)), "linked paper focus");
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task Todo_detail_saves_the_existing_step_and_preserves_deadline_across_pages() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        var due = DateTimeOffset.UtcNow.AddDays(2);
        var item = await Command(todo, "todo.create", new
        {
            title = "Paper", priority = "high", dueAtUtc = due, steps = new[] { "Read" },
        });
        const string root = "document.querySelector('#todo-overview').shadowRoot";
        await Until(() => Bool(todo, root + ".querySelector('#stack .paper')"), "Todo paper");
        await Js(todo, root + ".querySelector('#stack .paper').click()");
        await Until(() => Bool(todo, root + ".querySelector('.detail-title')"), "Todo detail");
        await Js(todo, """
            (() => {
                const r = document.querySelector('#todo-overview').shadowRoot;
                r.querySelector('.detail-step .check').click();
                const notes = r.querySelector('.detail-notes');
                notes.value = '复习'.repeat(350);
                notes.dispatchEvent(new Event('input', {bubbles:true}));
                r.querySelector('.dogear-btn').click();
            })()
            """);
        Assert.True(await Bool(todo, root + ".querySelector('.cont-head')"));
        await Until(async () =>
        {
            var saved = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
            return saved.GetProperty("steps")[0].GetProperty("isCompleted").GetBoolean();
        }, "autosaved step");
        await Js(todo, root + ".querySelector('.detail-return-ink').click()");
        await Until(() => Bool(todo, root + ".querySelector('#detail').hidden"), "return after save");
        var result = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
        Assert.Equal(item.GetProperty("steps")[0].GetProperty("id").GetString(), result.GetProperty("steps")[0].GetProperty("id").GetString());
        Assert.Equal(string.Concat(Enumerable.Repeat("复习", 350)), result.GetProperty("description").GetString());
        Assert.Equal("high", result.GetProperty("priority").GetString());
        Assert.Equal(due, result.GetProperty("dueAtUtc").GetDateTimeOffset());
        await Js(todo, root + ".querySelector('#stack .paper').click()");
        await Until(() => Bool(todo, root + ".querySelector('.detail-title')"), "reopened paper");
        await Js(todo, root + ".querySelector('.detail-return-ink').click()");
        await Until(() => Bool(todo, root + ".activeElement?.matches('#stack .paper.selected')"), "focus returns to the paper");
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task Todo_slips_keep_the_reminder_when_the_deadline_is_peeled() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        var window = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(DeskPropKind.Todo));
        await Command(todo, "todo.create", new { title = "Slips", dueAtUtc = DateTimeOffset.UtcNow.AddDays(3) });
        const string root = "document.querySelector('#todo-overview').shadowRoot";
        await Until(() => Bool(todo, root + ".querySelector('#stack .paper')"), "Todo paper");
        await Js(todo, root + ".querySelector('#stack .paper').click()");
        await Js(todo, """
            (() => {
                const r = document.querySelector('#todo-overview').shadowRoot;
                r.querySelector('[data-ear=mark]').click();
                r.querySelector('[data-mark=urgent]').click();
                r.querySelector('[data-ear=reminder]').click();
                r.querySelector('#btnRemCal').click();
            })()
            """);
        var center = JsonSerializer.Deserialize<double[]>(await Js(todo, """
            (() => {
                const r = document.querySelector('#todo-overview').shadowRoot.querySelector('#miniCal').getBoundingClientRect();
                return [r.x+r.width/2, r.y+r.height/2];
            })()
            """))!;
        var point = new Point(center[0], center[1]);
        await Until(() => Task.FromResult(window.HitTestLocal(point)), "calendar hit");
        await Js(todo, root + ".querySelector('.cal-foot button:last-child').click()");
        await Until(() => Task.FromResult(!window.HitTestLocal(point)), "calendar click-through");
        await Js(todo, root + ".querySelector('.rem-chip-btn').click()");
        await Until(async () =>
        {
            var item = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
            return item.GetProperty("remindAtUtc").ValueKind == JsonValueKind.String;
        }, "saved reminder");
        var before = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
        await Js(todo, root + ".querySelector('.detail-date-sticker .peel-corner-hit').click()");
        await Until(async () =>
        {
            var item = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
            return item.GetProperty("dueAtUtc").ValueKind == JsonValueKind.Null;
        }, "peeled deadline");
        var after = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
        Assert.Equal("high", after.GetProperty("priority").GetString());
        Assert.Equal(before.GetProperty("remindAtUtc").GetDateTimeOffset(), after.GetProperty("remindAtUtc").GetDateTimeOffset());
    }, TimeSpan.FromSeconds(45));

    [Fact]
    public Task Stage_quick_todo_creates_one_local_item_without_opening_editor() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        await Until(() => Bool(todo, "!!document.querySelector('#todo-overview:not([hidden])')?.shadowRoot.querySelector('.empty-title-input')"), "visible quick entry");
        await Js(todo, "const input=document.querySelector('#todo-overview').shadowRoot.querySelector('.empty-title-input');input.value='  下载发票  ';input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
        await Until(() => Bool(todo, "document.querySelector('#todo-overview').shadowRoot.querySelector('#stack').textContent.includes('下载发票')"), "quick Todo on paper");
        Assert.False(await Bool(todo, "!!document.querySelector('.title-input')"));
        var item = Assert.Single((await Command(todo, "todo.list")).EnumerateArray());
        Assert.Equal("下载发票", item.GetProperty("title").GetString());
    }, TimeSpan.FromSeconds(30));

    [Fact]
    public Task Stage_rpc_proposal_queues_during_dnd_and_click_and_dismiss_cross_the_real_web_bridge() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(65));
        var token = timeout.Token;
        DesktopActivity activity = new(true, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        services.AddSingleton<IWindowTextReader, FixtureWindowReader>();
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var stage = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        var application = provider.GetRequiredService<CompanionStageBridge>();
        await using var rpc = await StageRpcHost.StartAsync(state.Root, application, token);
        using var endpoint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(state.Root, "runtime", "stage-endpoint.json"), token));
        var bearer = new AuthenticationHeaderValue("Bearer", endpoint.RootElement.GetProperty("token").GetString());
        using var http = new HttpClient { BaseAddress = rpc.BaseUri, DefaultRequestHeaders = { Authorization = bearer } };
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", new
        {
            adapterId = "r4-fixture", adapterName = "Fixture", adapterVersion = "1.0.0", harnessKind = "hermes",
            supportedProtocolVersions = new[] { "1.0" }, adapterTier = "L2",
            capabilities = new { stageControl = true, streamingChat = true, attachments = true, approvalBridge = true },
        }, token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", bearer.ToString());
        await socket.ConnectAsync(rpc.EventsUri, token);
        await Until(() => Task.FromResult(application.IsConnected), "adapter connected");

        async Task<string?> Propose(string id, string text)
        {
            using var result = await http.PostAsJsonAsync("v1/stage/propose-proactive",
                new { proactiveId = id, roleId = Role, text, ttlSeconds = 60 }, token);
            result.EnsureSuccessStatusCode();
            using var reply = await result.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: token);
            return reply!.RootElement.GetProperty("data").GetProperty("outcome").GetString();
        }

        Assert.Equal("queued_cue", await Propose("pro_r4_1", "R4 queued cue"));
        Assert.Equal("queued_cue", (await Event(socket, "ambient.proactive_ack", token)).GetProperty("outcome").GetString());
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'pending_cue'"), "pending cue");
        Assert.True(await Bool(stage, "document.querySelector('#proactiveBubble').hidden"));
        Assert.Null(desktop.PropWindow(DeskPropKind.Letter));

        activity = new(false, true, false, true);
        await Command(stage, "proactive.click");
        Assert.Equal("cue_clicked", (await Event(socket, "ambient.pulse", token)).GetProperty("trigger").GetString());
        Assert.Equal("spoken", (await Event(socket, "ambient.proactive_ack", token)).GetProperty("outcome").GetString());
        await Until(() => Bool(stage, "!document.querySelector('#proactiveBubble').hidden && document.querySelector('#bubbleOpen').textContent === 'R4 queued cue'"),
            "visible proactive bubble");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'holding_letter'"), "letter held for delivery");
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        await Open(desk, "focus");
        var focus = await Web(() => desktop.PropWindow(DeskPropKind.Focus), "focus-timer-r4");
        await Command(focus, "prop.stow");
        Assert.True(desktop.PropWindow(DeskPropKind.Focus)!.IsVisible);
        Assert.True(await Bool(stage, "document.querySelector('#pet').dataset.state === 'holding_letter'"));
        Assert.False(await Bool(stage, "!!document.querySelector('#proactiveBubble input,#proactiveBubble textarea')"));
        await Js(stage, "document.querySelector('#bubbleOpen').click()");
        var letter = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        await Until(() => Bool(letter, "state.books.get(state.id)?.turns.some(t => t.text === 'R4 queued cue')"), "proactive letter expanded");
        await Until(() => Task.FromResult(!desktop.PropWindow(DeskPropKind.Focus)!.IsVisible), "stow after accepting report");

        var activeLetter = application.GetViewState().ActiveLetterId;
        async Task Turn(string command, string runId, object fields)
        {
            var body = JsonSerializer.SerializeToNode(fields)!.AsObject();
            body["roleId"] = Role;
            body["letterId"] = activeLetter;
            body["runId"] = runId;
            using var result = await http.PostAsJsonAsync("v1/commands/" + command, body, token);
            result.EnsureSuccessStatusCode();
        }

        Task Receipt(string runId, string id, string status, string summary) => Turn("turn.tool", runId,
            new { toolCallId = id, name = id, visibility = "companion_receipt", status, summary });

        await Turn("turn.started", "run_receipt", new { messageId = "msg_receipt", mainChannelId = Channel });
        await Receipt("run_receipt", "tool_a", "running", "A in progress");
        await Turn("turn.delta", "run_receipt", new { messageId = "msg_receipt", channel = "text", delta = "partial" });
        await Receipt("run_receipt", "tool_b", "failed", "B failed");
        await Receipt("run_receipt", "tool_a", "succeeded", "A complete");
        await Js(letter, "state.stickers.set('verbena', { label: 'Sticker fixture' })");
        await Turn("turn.completed", "run_receipt", new { messageId = "msg_receipt", finalText = "Reply body", stickerId = "verbena" });
        await Until(() => Bool(letter, """
            JSON.stringify([...document.querySelectorAll('[data-turn=run_receipt]')].slice(0, 3).map(x => x.textContent))
                === JSON.stringify(['A complete', 'B failed', 'Reply body']) &&
            document.querySelector('[data-turn=run_receipt].signoff')?.textContent.includes('Sticker fixture')
            """), "receipts in first seen order above final reply");

        await Turn("turn.started", "run_stopped", new { messageId = "msg_stopped", mainChannelId = Channel });
        await Receipt("run_stopped", "tool_pending", "running", "Waiting");
        await Turn("turn.failed", "run_stopped", new { errorCode = "TURN_CANCELLED" });
        await Turn("turn.started", "run_retry", new { messageId = "msg_retry", mainChannelId = Channel });
        await Receipt("run_stopped", "tool_pending", "succeeded", "Late receipt");
        await Turn("turn.completed", "run_retry", new { messageId = "msg_retry", finalText = "Retry reply" });
        await Until(() => Bool(letter, """
            (() => {
                const blocks = blocksFor(current());
                return blocks.some(x => x.matches('[data-turn=msg_retry].reply-p') && x.textContent === 'Retry reply') &&
                    blocks.some(x => x.matches('[data-turn=run_stopped].tool-receipt') && x.textContent === 'Waiting（未确认完成）') &&
                    !blocks.some(x => x.matches('[data-turn=msg_retry].tool-receipt'));
            })()
            """), "stopped receipt and retry stay on separate replies");

        var imagePath = Path.Combine(state.Root, "selected-fixture.png");
        var pixel = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(pixel));
        using (var imageFile = File.Create(imagePath)) encoder.Save(imageFile);
        desktop.PickLetterImage = _ => imagePath;
        await Until(() => Bool(letter, "!document.querySelector('#imageTray').hidden"), "connected image tray");
        Assert.True(await Bool(letter, "[...document.querySelectorAll('#imageTray .carrier-tab')].length === 3"));
        var letterWindow = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(DeskPropKind.Letter));
        await Until(async () =>
        {
            var center = JsonSerializer.Deserialize<double[]>(await Js(letter, """
                (() => {
                    const r = document.querySelector('#chooseLetterImage').getBoundingClientRect();
                    return [r.left + r.width / 2, r.top + r.height / 2];
                })()
                """));
            return center is [var x, var y] && letterWindow.HitTestLocal(new System.Windows.Point(x, y));
        }, "native hit for image picker");
        await Js(letter, "document.querySelector('#chooseLetterImage').click()");
        await Until(() => Bool(letter, "document.querySelector('#letterImageThumb').naturalWidth === 1"), "local image preview");
        var staging = Path.Combine(state.Root, "runtime", "staged");
        Assert.False(Directory.Exists(staging));
        await Js(letter, "document.querySelector('#removeLetterImage').click()");
        await Until(() => Bool(letter, "document.querySelector('#letterImagePreview').hidden"), "removed preview");
        Assert.False(Directory.Exists(staging));
        var invalidImage = Path.Combine(state.Root, "invalid-fixture.png");
        await File.WriteAllTextAsync(invalidImage, "This is not a PNG.", token);
        desktop.PickLetterImage = _ => invalidImage;
        await Js(letter, "document.querySelector('#chooseLetterImage').click()");
        await Until(() => Bool(letter, "document.querySelector('#notice').textContent.includes('可读取的 PNG')"), "invalid image rejected");
        Assert.False(Directory.Exists(staging));
        desktop.PickLetterImage = _ => imagePath;
        await Js(letter, "document.querySelector('#chooseLetterImage').click()");
        await Until(() => Bool(letter, "document.querySelector('#letterImageThumb').naturalWidth === 1"), "reselected preview");
        await Js(letter, """
            const input = document.querySelector('#draft');
            input.value = 'Image fixture on explicit send';
            input.dispatchEvent(new Event('input'));
            document.querySelector('#send').click();
            """);
        var outbound = await Event(socket, "letter.send", token);
        Assert.Equal("Image fixture on explicit send", outbound.GetProperty("text").GetString());
        var attachment = Assert.Single(outbound.GetProperty("attachments").EnumerateArray());
        Assert.Equal("image", attachment.GetProperty("kind").GetString());
        Assert.Equal("image/png", attachment.GetProperty("mime").GetString());
        var staged = Assert.Single(Directory.GetFiles(staging));
        Assert.Equal(staged, attachment.GetProperty("localPath").GetString());
        Assert.True((await File.ReadAllBytesAsync(staged, token)).AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }));
        await Until(() => Bool(letter, "document.querySelector('#letterImagePreview').hidden"), "sent preview cleared");
        await Turn("turn.started", "run_image", new { messageId = "msg_image", mainChannelId = Channel });
        await Turn("turn.completed", "run_image", new { messageId = "msg_image", finalText = "Image reply" });
        await Until(() => Task.FromResult(!File.Exists(staged)), "staged copy cleared");
        await Until(() => Bool(letter, "state.runId === null"), "image reply finalized");
        await Until(() => Bool(stage, "document.querySelector('#pet').dataset.state === 'sit'"), "prior character action settled");

        Assert.True(Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow).AllowDrop);
        await Js(letter, """
            state.books.set('fixture_archive', makeBook('fixture_archive', 'Archived fixture'));
            state.viewing = 'fixture_archive';
            draw({ reset: true });
            """);
        var markdown = Path.Combine(state.Root, "fixture.md");
        await File.WriteAllTextAsync(markdown, "Markdown attachment fixture", token);
        var receive = desktop.ReceiveDroppedAttachmentAsync(markdown);
        await Until(() => Bool(stage, """
            document.querySelector('#pet').dataset.state === 'catch' &&
            document.querySelector('#pet').dataset.held === 'carrier'
            """), "pet catches the dropped carrier");
        Assert.True(await receive);
        await Until(() => Bool(letter, """
            !state.viewing && !document.querySelector('#imageTray').hidden &&
            document.querySelector('#letterFilePreview .context-excerpt').textContent === 'Markdown attachment fixture'
            """),
            "dropped Markdown collected in letter tray");
        Assert.Empty(Directory.GetFiles(staging));

        var docx = Path.Combine(state.Root, "fixture.docx");
        using (var archive = System.IO.Compression.ZipFile.Open(docx, System.IO.Compression.ZipArchiveMode.Create))
        using (var document = new StreamWriter(archive.CreateEntry("word/document.xml").Open()))
            document.Write("""
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p><w:r><w:t>Word attachment fixture</w:t></w:r></w:p></w:body>
                </w:document>
                """);
        desktop.PickLetterDocument = _ => docx;
        // This RPC fixture negotiates L2, which deliberately retains the single-file
        // attachment contract. The ordered L3 queue has its own multi-file acceptance test.
        Assert.False(await Bool(letter, "state.caps.adapter.capabilities.orderedAttachments"));
        await Js(letter, """
            (() => {
              const call = StageHost.call;
              StageHost.call = async (name, data, timeout) => {
                if (name !== 'letter.context.choose' || data.kind !== 'file') return call(name, data, timeout);
                try { return await call(name, data, timeout); }
                catch (error) { window.legacyDocumentError = error.message; throw error; }
                finally { StageHost.call = call; }
              };
              document.querySelector('#chooseLetterFile').click();
            })()
            """);
        try
        {
            await Until(() => Bool(letter, """
                !changingImage && window.legacyDocumentError === 'LETTER_ATTACHMENT_LIMIT' &&
                selectedContexts.filter(x => x.kind === 'file').length === 1 &&
                selectedContexts.some(x => x.fileType === 'md') &&
                !document.querySelector('#additionalLetterFiles button') &&
                document.querySelector('#letterFilePreview .context-excerpt').textContent === 'Markdown attachment fixture' &&
                document.querySelector('#documentTypeStamp').textContent === 'MD'
                """), "L2 rejects a second document without losing Markdown");
            Assert.Empty(Directory.GetFiles(staging));
            await Js(letter, "document.querySelector('#removeLetterFile').click()");
            await Until(() => Bool(letter, "!changingImage && selectedContexts.length === 0 && document.querySelector('#documentTypePreview').hidden"),
                "Markdown removed explicitly");
            await Js(letter, "document.querySelector('#chooseLetterFile').click()");
            await Until(() => Bool(letter, """
                !changingImage && selectedContexts.filter(x => x.kind === 'file').length === 1 &&
                selectedContexts.some(x => x.fileType === 'docx' && !x.text) &&
                !document.querySelector('#documentTypePreview').hidden &&
                document.querySelector('#documentTypeStamp').textContent === 'DOCX' &&
                getComputedStyle(document.querySelector('.file-type-art')).backgroundImage.includes('card-file.svg') &&
                document.querySelector('#letterFilePreview .context-excerpt').hidden
                """), "DOCX renders a type preview without reading text locally");
        }
        catch
        {
            output.WriteLine(await Js(letter, """
                ({
                  ordered: state.caps.adapter?.capabilities?.orderedAttachments, changingImage,
                  error: window.legacyDocumentError, selected: selectedContexts.map(({kind,title,fileType,text})=>
                    ({kind,title,fileType,hasText:!!text})),
                  primary: document.querySelector('#letterFilePreview strong')?.textContent,
                  excerptVisible: !document.querySelector('#letterFilePreview .context-excerpt')?.hidden,
                  stamp: document.querySelector('#documentTypeStamp')?.textContent,
                  additional: [...document.querySelectorAll('#additionalLetterFiles strong')].map(x=>x.textContent)
                })
                """));
            throw;
        }
        await Js(letter, "document.querySelector('#removeLetterFile').click()");
        await Until(() => Bool(letter, "document.querySelector('#documentTypePreview').hidden"), "DOCX removed");
        Assert.Empty(Directory.GetFiles(staging));
        desktop.PickLetterWindow = (_, candidates) => Assert.Single(candidates);
        await Js(letter, "document.querySelector('#chooseLetterWindow').click()");
        await Until(() => Bool(letter, "document.querySelector('#letterWindowPreview .context-excerpt').textContent === 'Selected window fixture'"),
            "window excerpt preview");
        await Js(letter, """
            (() => {
                const input = document.querySelector('#draft');
                input.value = 'Window fixture on explicit send';
                input.dispatchEvent(new Event('input'));
                document.querySelector('#send').click();
            })()
            """);
        var windowOutbound = await Event(socket, "letter.send", token);
        var windowAttachment = Assert.Single(windowOutbound.GetProperty("attachments").EnumerateArray());
        Assert.Equal("window", windowAttachment.GetProperty("kind").GetString());
        Assert.Equal("Selected window fixture", windowAttachment.GetProperty("textExcerpt").GetString());
        Assert.False(windowAttachment.TryGetProperty("localPath", out _));
        await Turn("turn.started", "run_window", new { messageId = "msg_window", mainChannelId = Channel });
        await Turn("turn.completed", "run_window", new { messageId = "msg_window", finalText = "Window reply" });
        await Until(() => Bool(letter, "state.runId === null && document.querySelector('#documentTypePreview').hidden"),
            "window excerpt completes without the dismissed document");

        var pdf = Path.Combine(state.Root, "fixture.pdf");
        await File.WriteAllBytesAsync(pdf, CreateLetterPdf(), token);
        desktop.PickLetterDocument = _ => pdf;
        await Js(letter, "document.querySelector('#chooseLetterFile').click()");
        await Until(() => Bool(letter, "!document.querySelector('#documentTypePreview').hidden && document.querySelector('#documentTypeStamp').textContent === 'PDF'"),
            "PDF renders a type preview without reading text locally");
        Assert.Empty(Directory.GetFiles(staging));
        await Js(letter, """
            (() => {
                const input = document.querySelector('#draft');
                input.value = 'Document fixture on explicit send';
                input.dispatchEvent(new Event('input'));
                document.querySelector('#send').click();
            })()
            """);
        var documentOutbound = await Event(socket, "letter.send", token);
        var documentAttachment = Assert.Single(documentOutbound.GetProperty("attachments").EnumerateArray());
        Assert.Equal("file", documentAttachment.GetProperty("kind").GetString());
        Assert.Equal("application/pdf", documentAttachment.GetProperty("mime").GetString());
        Assert.Equal("fixture.pdf", documentAttachment.GetProperty("title").GetString());
        Assert.False(documentAttachment.TryGetProperty("textExcerpt", out _));
        var stagedPdf = documentAttachment.GetProperty("localPath").GetString()!;
        Assert.Equal(staging, Path.GetDirectoryName(stagedPdf));
        Assert.Equal(await File.ReadAllBytesAsync(pdf, token), await File.ReadAllBytesAsync(stagedPdf, token));
        await Turn("turn.started", "run_document", new { messageId = "msg_document", mainChannelId = Channel });
        await Turn("turn.completed", "run_document", new { messageId = "msg_document", finalText = "Document reply" });
        await Until(() => Task.FromResult(!File.Exists(stagedPdf)), "PDF staging removed after completion");

        Assert.Equal("queued_cue", await Propose("pro_r4_2", "R4 dismiss cue"));
        Assert.Equal("queued_cue", (await Event(socket, "ambient.proactive_ack", token)).GetProperty("outcome").GetString());
        await Command(stage, "proactive.click");
        await Event(socket, "ambient.pulse", token);
        await Event(socket, "ambient.proactive_ack", token);
        await Until(() => Bool(stage, "!document.querySelector('#proactiveBubble').hidden && document.querySelector('#bubbleOpen').textContent === 'R4 dismiss cue'"),
            "dismissable bubble");
        await Js(stage, "document.querySelector('#bubbleDismiss').click()");
        var ignored = await Event(socket, "ambient.proactive_ack", token);
        Assert.Equal("pro_r4_2", ignored.GetProperty("proactiveId").GetString());
        Assert.Equal("ignored", ignored.GetProperty("outcome").GetString());
        await Until(() => Bool(stage, "document.querySelector('#proactiveBubble').hidden"), "bubble dismissed");
    }, TimeSpan.FromSeconds(80));

    [Fact]
    public Task Stage_publishes_focus_completion_and_idle_resume_without_a_pending_cue() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        var clock = new PulseClock();
        DesktopActivity activity = new(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new(Role, "casual", "1.0.0", "mash_kyrielight"));
        var bridge = provider.GetRequiredService<CompanionStageBridge>();
        var routes = provider.GetRequiredService<StageProactiveRoutes>();
        var focus = provider.GetRequiredService<IFocusSessionService>();
        await using var rpc = await StageRpcHost.StartAsync(state.Root, bridge, token);
        using var endpoint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(state.Root, "runtime", "stage-endpoint.json"), token));
        var bearer = new AuthenticationHeaderValue("Bearer", endpoint.RootElement.GetProperty("token").GetString());
        using var http = new HttpClient { BaseAddress = rpc.BaseUri, DefaultRequestHeaders = { Authorization = bearer } };
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", new
        {
            adapterId = "pulse-fixture", adapterName = "Pulse fixture", adapterVersion = "1.0.0", harnessKind = "fixture",
            supportedProtocolVersions = new[] { "1.0" }, adapterTier = "L1", capabilities = new { stageControl = true },
        }, token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", bearer.ToString());
        await socket.ConnectAsync(rpc.EventsUri, token);
        await Until(() => Task.FromResult(bridge.IsConnected), "pulse adapter connected");

        await provider.GetRequiredService<FocusDesktopPlugin>().StartAsync(token);
        focus.Start(FocusPreset.Create(5, 1, 1), "mash_kyrielight");
        routes.Tick();
        clock.Advance(TimeSpan.FromMinutes(5));
        focus.Tick();
        routes.Tick();
        routes.Tick();
        var completed = await Event(socket, "ambient.pulse", token);
        Assert.Equal("focus_done", completed.GetProperty("trigger").GetString());
        Assert.Equal(5, completed.GetProperty("context").GetProperty("focusMinutesCompleted").GetInt32());

        activity = new(false, true, true, true);
        routes.Tick();
        routes.Tick();
        var resumed = await Event(socket, "ambient.pulse", token);
        Assert.Equal("idle_resumed", resumed.GetProperty("trigger").GetString());
        Assert.Empty(resumed.GetProperty("context").EnumerateObject());
    }, TimeSpan.FromSeconds(20));

    [Fact]
    public Task Stage_focus_displays_visible_hard_reminder_while_suppressing_proactive_bubble() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        DesktopActivity activity = new(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        await provider.GetRequiredService<FocusDesktopPlugin>().StartAsync(CancellationToken.None);
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        var bridge = provider.GetRequiredService<CompanionStageBridge>();
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");
        var stage = await Web(() => desktop.PetStageWindow, "pet-stage-r4");
        var petWindow = Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow);

        await using var rpc = await StageRpcHost.StartAsync(state.Root, bridge, token);
        using var endpoint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(state.Root, "runtime", "stage-endpoint.json"), token));
        var bearer = new AuthenticationHeaderValue("Bearer", endpoint.RootElement.GetProperty("token").GetString());
        using var http = new HttpClient { BaseAddress = rpc.BaseUri, DefaultRequestHeaders = { Authorization = bearer } };
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", new
        {
            adapterId = "focus-reminder-fixture", adapterName = "Fixture", adapterVersion = "1.0.0", harnessKind = "hermes",
            supportedProtocolVersions = new[] { "1.0" }, adapterTier = "L1",
            capabilities = new { stageControl = true },
        }, token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", bearer.ToString());
        await socket.ConnectAsync(rpc.EventsUri, token);
        await Until(() => Task.FromResult(bridge.IsConnected), "adapter connected");

        var started = await Command(desk, "focus.command", new { command = "start", minutes = 10 });
        Assert.Equal("running", started.GetProperty("status").GetString());
        try
        {
            using var proposal = await http.PostAsJsonAsync("v1/stage/propose-proactive", new
            {
                proactiveId = "focus_silence_fixture", roleId = Role,
                text = "Focus suppressed chatter", ttlSeconds = 60,
            }, token);
            proposal.EnsureSuccessStatusCode();
            using var proposalReply = await proposal.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: token);
            Assert.NotEqual("spoken", proposalReply!.RootElement.GetProperty("data").GetProperty("outcome").GetString());
            Assert.True(await Bool(stage, "document.querySelector('#proactiveBubble').hidden"));

            await Open(desk, "todo");
            var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
            var created = await Command(todo, "todo.create", new { title = "Focus Hard Reminder Test" });
            var taskId = created.GetProperty("id").GetString()!;
            var dueAt = DateTimeOffset.UtcNow.AddSeconds(2);
            await Command(todo, "todo.reminder.set", new { id = taskId, remindAtUtc = dueAt.ToString("o") });

            await Until(async () =>
            {
                var read = await Command(todo, "todo.reminder.read", new { id = taskId });
                return read.GetProperty("remindAtUtc").ValueKind == JsonValueKind.Null;
            }, "scheduled todo reminder consumed");

            await Until(() => Bool(stage, """
                (() => {
                    const el = document.querySelector('#hardReminder');
                    const btn = document.querySelector('#reminderOpen');
                    const rect = el ? el.getBoundingClientRect() : { width: 0, height: 0 };
                    return Boolean(el && !el.hidden && rect.width > 0 && rect.height > 0 &&
                        btn?.textContent?.includes('Focus Hard Reminder Test'));
                })()
                """), "visible desktop hard reminder banner");

            var center = JsonSerializer.Deserialize<double[]>(await Js(stage, """
                (() => {
                    const r = document.querySelector('#hardReminder').getBoundingClientRect();
                    return [r.x + r.width / 2, r.y + r.height / 2];
                })()
                """))!;
            await Until(() => Task.FromResult(petWindow.HitTestLocal(new Point(center[0], center[1]))),
                "hard reminder banner native hit region");

            Assert.True(await Bool(stage, "document.querySelector('#proactiveBubble').hidden"));
            var focusState = await Command(desk, "focus.state");
            Assert.Equal("running", focusState.GetProperty("status").GetString());

            await Js(stage, "document.querySelector('#reminderDismiss').click()");
            await Until(() => Bool(stage, "document.querySelector('#hardReminder').hidden"), "hard reminder dismissed");
        }
        finally
        {
            await Command(desk, "focus.command", new { command = "stop" });
        }
    }, TimeSpan.FromSeconds(50));

    [Fact]
    public Task Stage_tips_coordinate_across_surfaces_preserve_focus_and_reset_from_settings() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        DesktopActivity activity = new(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        await provider.GetRequiredService<FocusDesktopPlugin>().StartAsync(CancellationToken.None);
        var focusService = provider.GetRequiredService<IFocusSessionService>();
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");

        // 1. Opening todo shows todo.quick with hit region and without stealing focus from the backing paper.
        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        var todoWindow = Assert.IsType<TransparentPropWindow>(desktop.PropWindow(DeskPropKind.Todo));
        await Js(todo, "document.querySelector('#todo-overview').shadowRoot.querySelector('.empty-title-input').focus()");
        await Until(() => Bool(todo, """
            (() => {
                const card = document.querySelector('.stage-tip-card');
                return card?.matches(':popover-open') && card.dataset.stageTipHit === 'true' &&
                    card.textContent.includes('亚麻待办夹');
            })()
            """), "todo.quick tip opens");
        Assert.True(await Bool(todo, "document.querySelector('#todo-overview').shadowRoot.activeElement === document.querySelector('#todo-overview').shadowRoot.querySelector('.empty-title-input')"));
        await Until(async () =>
        {
            var center = JsonSerializer.Deserialize<double[]>(await Js(todo, """
                (() => {
                    const r = document.querySelector('.stage-tip-card').getBoundingClientRect();
                    return [r.x + r.width / 2, r.y + r.height / 2];
                })()
                """))!;
            return todoWindow.HitTestLocal(new System.Windows.Point(center[0], center[1]));
        }, "todo.quick tip native hit region");

        // 2. Opening journal shows journal.memo and automatically displaces todo.quick (max 1 tip across desktop).
        await Open(desk, "settings");
        var folio = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Command(folio, "drawer.open", new { kind = "journal", chapter = "memo" });
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.JournalArchive), "journal-book-r4");
        await Until(() => Bool(journal, "document.querySelector('.stage-tip-card')?.matches(':popover-open') && document.querySelector('.stage-tip-card').textContent.includes('玛修的手记')"),
            "journal.memo tip opens");
        await Until(() => Bool(todo, "!document.querySelector('.stage-tip-card')?.matches(':popover-open')"),
            "todo.quick tip displaced");

        // 3. Closing journal.memo persists seen state; auto-trigger is blocked while '?' manual help still works.
        await Js(journal, "document.querySelector('.stage-tip-close').click()");
        await Until(() => Bool(journal, "!document.querySelector('.stage-tip-card')?.matches(':popover-open')"), "journal.memo closed");
        await Until(() => Task.FromResult(new StageR4PreferenceStore(state.Root).Current.SeenTips?.Contains("journal.memo") == true),
            "journal.memo persisted as seen");
        await Js(journal, "window._tipAuto = null; StageTips.trigger('journal.memo').then(r => window._tipAuto = r)");
        await Until(() => Bool(journal, "window._tipAuto === false"), "seen tip blocked on auto-trigger");
        await Js(journal, "document.querySelector('.stage-tip-help').click()");
        await Until(() => Bool(journal, "document.querySelector('.stage-tip-card')?.matches(':popover-open')"),
            "manual ? reopens journal.memo");
        await Js(journal, "document.querySelector('.stage-tip-close').click()");

        // 4. While focusing, auto-trigger is suppressed while manual ? still opens.
        focusService.Start(FocusPreset.Create(5, 1, 1), "mash_kyrielight");
        await Js(todo, "window._tipSuppressed = null; StageTips.trigger('todo.quick').then(r => window._tipSuppressed = r)");
        await Until(() => Bool(todo, "window._tipSuppressed === false"), "focus suppresses auto tip");
        await Js(todo, "document.querySelector('.stage-tip-help').click()");
        await Until(() => Bool(todo, "document.querySelector('.stage-tip-card')?.matches(':popover-open')"),
            "manual ? works during focus");
        await Js(todo, """
            (() => {
              StageHost.on('tips.state', event => {
                if (event.seenTips?.includes('todo.quick')) window._todoTipDismissed = true;
              });
              document.querySelector('.stage-tip-close').click();
            })()
            """);
        await Until(() => Bool(todo, "window._todoTipDismissed === true"), "todo dismissal acknowledged by host");
        focusService.Stop();

        // 5. Resetting tips from Settings Guiding clears seenTips and re-enables first-trigger auto tips.
        // Wait for the actual WebView broadcast as well as persistence; the local tip
        // cache may still contain seen ids when the preferences file is already empty.
        await Js(journal, """
            StageHost.on('tips.state', event => {
              if (Array.isArray(event.seenTips) && event.seenTips.length === 0)
                window._tipResetDelivered = true;
            })
            """);
        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Js(settings, "document.querySelector('[data-page=Guiding]').click()");
        await Until(() => Bool(settings, "!!document.querySelector('[data-act=reset-tips]')"), "reset tips button visible");
        await Js(settings, "document.querySelector('[data-act=reset-tips]').click()");
        await Until(() => Task.FromResult((new StageR4PreferenceStore(state.Root).Current.SeenTips?.Length ?? 0) == 0),
            "seenTips cleared by settings reset");
        await Until(() => Bool(journal, "window._tipResetDelivered === true"), "reset propagated to journal WebView");
        await Js(journal, "window._tipResetAuto = null; StageTips.trigger('journal.memo').then(r => window._tipResetAuto = r)");
        await Until(() => Bool(journal, """
            window._tipResetAuto === true &&
            document.querySelector('.stage-tip-card')?.matches(':popover-open')
            """), "journal.memo auto-triggers after reset");
    }, TimeSpan.FromSeconds(60));

    [Fact]
    public Task Stage_desk_props_polish_unfold_drag_theme_fold_and_tips_contracts() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        DesktopActivity activity = new(false, false, false, true);
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => activity);
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimeDatabaseMigrator>().Migrate();
        await provider.GetRequiredService<FocusDesktopPlugin>().StartAsync(CancellationToken.None);
        var desktop = Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowLibrary();
        var desk = await Web(() => desktop.DrawerWindow, "desk-drawer-r4");

        // 1. Focus unfolds smoothly from folded slot click and stays open after shutter closes.
        await Js(desk, "document.querySelector('[data-kind=focus]').click()");
        var focus = await Web(() => desktop.PropWindow(DeskPropKind.Focus), "focus-timer-r4");
        await Until(() => Bool(focus, "document.querySelector('#stage').getBoundingClientRect().width <= 265"), "focus starts folded");
        await Js(focus, "document.querySelector('#ruby').click()");
        await Until(() => Bool(focus, "document.querySelector('#stage').dataset.state === 'open' && document.querySelector('#stage').getBoundingClientRect().width > 440"),
            "focus unfolds to full size");
        await Js(focus, "document.querySelector('#shutterLatch').click()");
        await Until(() => Bool(focus, "Number(getComputedStyle(document.querySelector('[data-layer=\"13-shutter\"]')).transform.split(',')[5]) > 100 || document.querySelector('#shutterLatch').getAttribute('aria-expanded') === 'true'"),
            "focus shutter opens");
        await Js(focus, "document.querySelector('#shutterLatch').click()");
        await Until(() => Bool(focus, "document.querySelector('#shutterLatch').getAttribute('aria-expanded') === 'false'"), "focus shutter closes");
        Assert.True(await Bool(focus, "document.querySelector('#stage').dataset.state === 'open' && document.querySelector('#stage').getBoundingClientRect().width > 440"));
        Assert.True(await Bool(focus, "document.querySelector('#focusSessionActions') === null"));

        // 2. Chat Envelope: #wax dblclick opens without stowing, open header drags, typing preserves #letterBody DOM, tips reach letter.compose.
        await Js(desk, "document.querySelector('[data-kind=letter]').click()");
        var letter = await Web(() => desktop.PropWindow(DeskPropKind.Letter), "chat-envelope-r4");
        await Until(() => Bool(letter, "document.querySelector('#envelope').dataset.state === 'folded'"), "letter starts folded");
        await Js(letter, "document.querySelector('#wax').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
        await Until(() => Bool(letter, "document.querySelector('#envelope').dataset.state === 'open'"), "wax dblclick unfolds letter");
        Assert.True(desktop.PropWindow(DeskPropKind.Letter)!.IsVisible);
        Assert.True(await Bool(letter, "document.querySelector('.letter-head')?.dataset.gesture === 'move'"));
        await Until(() => Bool(letter, "document.querySelector('.stage-tip-card')?.matches(':popover-open') && document.querySelector('.stage-tip-card').textContent.includes('私人信笺')"),
            "letter.compose tip opens");
        await Js(letter, "window._bodySentinel = document.createElement('span'); document.querySelector('#letterBody').append(window._bodySentinel); const f = document.querySelector('#draft'); f.value = 'Draft keystroke'; f.dispatchEvent(new Event('input', { bubbles: true }));");
        Assert.True(await Bool(letter, "window._bodySentinel.isConnected === true"), "typing does not rebuild letterBody");

        // 3. Settings Folio: topicSearch confirmation dialog opens cleanly without error + dirty guard on prop.fold.
        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Js(settings, "window._jsErrors = 0; addEventListener('error', () => window._jsErrors++)");
        await Js(settings, "saved.MashProfile.topicSearch = false; actions('toggle', { dataset: { name: 'topicSearch' } })");
        await Until(() => Bool(settings, "document.querySelector('dialog')?.open === true"), "topicSearch dialog opens");
        Assert.Equal("0", await Js(settings, "window._jsErrors"));
        await Js(settings, "document.querySelector('dialog button')?.click()");

        // 4. Live theme sync updates Chat Envelope & Journal Book.
        await Open(desk, "journal");
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-diary-v5");
        await Until(() => Bool(journal, "document.querySelector('#book-stage').dataset.mode === 'open'"), "journal open");
        await Command(settings, "settings.preferences", new { theme = "dark", fold = true });
        await Until(() => Bool(letter, "document.documentElement.dataset.theme === 'dark'"), "letter dark theme sync");
        await Until(() => Bool(journal, "document.documentElement.dataset.theme === 'dark'"), "journal dark theme sync");

        // 5. Fold-in-place via prop.fold keeps window visible in folded state and respects dirty state.
        await Js(settings, "const n = document.querySelector('[data-nick=role]'); if (n) { n.value = 'Unsaved'; n.dispatchEvent(new Event('input', { bubbles: true })); }");
        var settingsHost = Assert.IsType<WebView2SurfaceHost>(desktop.PropWindow(DeskPropKind.Settings)!.Content);
        var journalHost = Assert.IsType<WebView2SurfaceHost>(desktop.PropWindow(DeskPropKind.Journal)!.Content);
        settingsHost.PostEvent(new { type = "prop.fold", reason = "blur" });
        journalHost.PostEvent(new { type = "prop.fold", reason = "blur" });
        await Until(() => Bool(journal, "document.querySelector('#book-stage').dataset.mode === 'closed'"), "journal folds in place");
        Assert.True(desktop.PropWindow(DeskPropKind.Journal)!.IsVisible);
        Assert.True(await Bool(settings, "document.querySelector('#desk').dataset.state === 'open'"), "dirty settings stays open");
    }, TimeSpan.FromSeconds(75));

    private static byte[] CreateLetterPdf()
    {
        var content = "BT /F1 12 Tf 30 100 Td (PDF attachment fixture) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        ];
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append("xref\n0 6\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return System.Text.Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private sealed class FixtureWindowReader : IWindowTextReader
    {
        public IReadOnlyList<WindowTextCandidate> ListCandidates() => [new("fixture", "Window fixture", "Test")];
        public Task<WindowTextSnapshot> ReadAsync(string candidateToken, CancellationToken cancellationToken)
        {
            Assert.Equal("fixture", candidateToken);
            return Task.FromResult(new WindowTextSnapshot("Window fixture", "Test", "Selected window fixture",
                DateTimeOffset.UtcNow, WindowTextReadStatus.Complete));
        }
    }

    private sealed class PulseClock : TimeProvider
    {
        private TimeSpan elapsed;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + elapsed;
        public override long GetTimestamp() => elapsed.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        internal void Advance(TimeSpan amount) => elapsed += amount;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    private static Task Open(WebView2CompositionControl desk, string kind) =>
        Command(desk, "drawer.open", new { kind });

    private static async Task<WebView2CompositionControl> Web(Func<TransparentPropWindow?> readWindow, string folder)
    {
        await Until(() => Task.FromResult(readWindow() is not null), folder + " window");
        var window = readWindow();
        Assert.NotNull(window);
        var host = Assert.IsType<WebView2SurfaceHost>(window.Content);
        await Until(() => Task.FromResult(host.State is WebSurfaceState.Ready or WebSurfaceState.Failed), folder);
        Assert.True(host.State == WebSurfaceState.Ready, $"{folder} initialization failed ({host.ErrorCode})");
        var web = Assert.Single(host.Children.OfType<WebView2CompositionControl>());
        var origin = folder == "pet-stage-r4" ? "pet-stage-r4.fgopet.invalid" : "stage-r4.fgopet.invalid";
        Assert.Equal($"https://{origin}/{folder}/index.html", web.CoreWebView2.Source);
        return web;
    }

    private static Task<string> Js(WebView2CompositionControl web, string script) =>
        web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<bool> Bool(WebView2CompositionControl web, string script) => await Js(web, $"Boolean({script})") == "true";

    private static async Task<JsonElement> Command(WebView2CompositionControl web, string command, object? payload = null)
    {
        var key = "r4_" + Guid.NewGuid().ToString("N");
        await Js(web, $"StageHost.call({JsonSerializer.Serialize(command)}, {JsonSerializer.Serialize(payload ?? new { })})" +
            $".then(payload => window.{key} = {{ ok: true, payload }}, error => window.{key} = {{ ok: false, error: error.message }})");
        await Until(() => Bool(web, $"window.{key}"), command);
        using var json = JsonDocument.Parse(await Js(web, $"window.{key}"));
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean(), json.RootElement.GetRawText());
        return json.RootElement.TryGetProperty("payload", out var result) ? result.Clone() : default;
    }

    private static async Task Until(Func<Task<bool>> condition, string stage)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!limit.IsCancellationRequested)
        {
            if (await condition()) return;
            await Task.Delay(40);
        }
        Assert.Fail($"Stage R4 acceptance did not reach {stage}.");
    }

    private static async Task<JsonElement> Event(ClientWebSocket socket, string type, CancellationToken token)
    {
        var buffer = new byte[16384];
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            Assert.True(result.EndOfMessage);
            using var message = JsonDocument.Parse(buffer.AsMemory(0, result.Count));
            if (message.RootElement.GetProperty("type").GetString() == type)
                return message.RootElement.GetProperty("payload").Clone();
        }
    }

    private sealed class TestState : IDisposable
    {
        private readonly string? oldState = Environment.GetEnvironmentVariable("FGO_PET_STATE_ROOT");
        private readonly string? oldStage = Environment.GetEnvironmentVariable("FGO_PET_STAGE_ROOT");
        internal string Root { get; } = Directory.CreateTempSubdirectory("fgopet-stage-r4-test-").FullName;

        public TestState()
        {
            Environment.SetEnvironmentVariable("FGO_PET_STATE_ROOT", Root);
            Environment.SetEnvironmentVariable("FGO_PET_STAGE_ROOT", Root);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("FGO_PET_STATE_ROOT", oldState);
            Environment.SetEnvironmentVariable("FGO_PET_STAGE_ROOT", oldStage);
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { } // The WebView2 process can release its profile files after the window closes.
            catch (UnauthorizedAccessException) { }
        }
    }
}
