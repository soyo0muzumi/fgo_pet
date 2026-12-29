using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FgoPet.App.Bootstrap;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.App.Windowing;
using FgoPet.Character.Settings;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Plugin.DesktopContext;
using FgoPet.UiSdk;
using FgoPet.StageRpc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Windowing;

public sealed partial class StageR4DesktopWebTests
{
    private sealed class WardrobeP4FactAttribute : FactAttribute
    {
        public WardrobeP4FactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("FGO_PET_WARDROBE_PALADIN")) ||
                !File.Exists(Environment.GetEnvironmentVariable("FGO_PET_WARDROBE_VOYAGER")))
                Skip = "Requires both locally generated wardrobe packs.";
        }
    }

    [WardrobeP4Fact]
    public Task WardrobeP4_RealWebViewSwitchAndNativeFileDrop() => StaRunner.RunAsync(async () =>
    {
        using var state = new TestState();
        var services = new ServiceCollection().AddFgoPet([]);
        services.AddSingleton<Func<DesktopActivity>>(() => new DesktopActivity(false, false, false, true));
        await using var provider = services.BuildServiceProvider();
        var installer = provider.GetRequiredService<IPackInstaller>();
        foreach (var key in new[]{"FGO_PET_WARDROBE_PALADIN","FGO_PET_WARDROBE_VOYAGER"})
        {
            var result=await installer.InstallAsync(Environment.GetEnvironmentVariable(key)!,default);
            Assert.True(result.Installed,result.Failure?.Message ?? result.Failure?.Code.ToString());
        }
        var catalog=provider.GetRequiredService<IArtPackageRepository>();
        var identity=Assert.Single((await catalog.ListServantsAsync(default)).Where(s=>s.PackageId=="official.mash.paladin"));
        Assert.Equal("mash_kyrielight",identity.ServantId);
        Assert.Contains(identity.Appearances,a=>a.AppearanceId=="paladin" && a.PackageVersion=="1.0.26");
        Assert.Contains(identity.Appearances,a=>a.AppearanceId=="voyager" && a.PackageVersion=="1.0.27");

        var runtime=provider.GetRequiredService<AppRuntime>(); var pref=provider.GetRequiredService<ICharacterSettingsStore>();
        var old=new PortraitSelection("official.mash.paladin","paladin","1.0.26");
        var next=new PortraitSelection("official.mash.paladin","voyager","1.0.27");
        pref.Save(pref.Load() with { Selection=old });
        runtime.SetActiveRole(new(old.PackageId,old.AppearanceId,"1.0.26","mash_kyrielight"));
        var desktop=Assert.IsType<StageR4Desktop>(provider.GetRequiredService<IDesktopAppUi>());
        desktop.ShowPortrait();
        var channel=new AttachmentChannel();
        var bridge=provider.GetRequiredService<CompanionStageBridge>(); await bridge.OnConnectedAsync(channel,default);
        var pet=await Web(()=>desktop.PetStageWindow,"pet-stage-r4");
        var drawer=await Web(()=>desktop.DrawerWindow,"desk-drawer-r4");
        var native=Assert.IsType<TransparentPropWindow>(desktop.PetStageWindow);
        async Task UntilLong(Func<Task<bool>> test,string name)
        {
            var limit=DateTime.UtcNow.AddSeconds(65);
            while(DateTime.UtcNow<limit){ if(await test())return; await Task.Delay(70); }
            output.WriteLine(await Js(pet,"JSON.stringify({...document.querySelector('#pet').dataset})"));
            Assert.Fail($"Wardrobe P4 failed: {name}");
        }
        Task<bool> Ready()=>Bool(pet,"pet.dataset.handoffReady==='true' && pet.classList.contains('chibi-live') && pet.dataset.renderClip==='sit'");
        await UntilLong(Ready,"initial Paladin");
        var pos=new Point(native.Left,native.Top);
        string outputDir=Environment.GetEnvironmentVariable("FGO_PET_WARDROBE_EVIDENCE")??Path.Combine(state.Root,"review");
        Directory.CreateDirectory(outputDir);
        async Task Capture(WebView2CompositionControl web,string name)
        {
            using var stream=File.Create(Path.Combine(outputDir,name+".png"));
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        await Capture(pet,"01-paladin");
        var roleBefore=bridge.GetViewState().RoleId;
        var letterBefore=bridge.GetViewState().ActiveLetterId;
        await Open(drawer,"settings");
        var settings=await Web(()=>desktop.PropWindow(DeskPropKind.Settings),"settings-folio-r4");
        await Js(settings,"document.querySelector('#mini-clasp').click()");
        Task<bool> Selected(string id) => Bool(settings,
            $"document.querySelectorAll('[data-act=outfit][aria-pressed=true]').length===1 && document.querySelector('[data-act=outfit][aria-pressed=true]').dataset.outfit==='{id}'");
        await Until(()=>Selected("paladin"),"initial wardrobe check");
        await Until(()=>Bool(settings,"""
            !document.querySelector('#desk').dataset.motion &&
            [...document.querySelectorAll('[data-act=outfit]')].map(b=>b.textContent.trim()).join('/')==='帕拉丁礼装/轻旅装' &&
            [...document.querySelectorAll('[data-act=outfit] img')].filter(i=>i.naturalWidth===512 && i.naturalHeight===512).length===2
            """),"both package portraits");
        await Capture(settings,"06-profile-paladin");

        // Real trusted Chromium right-button input. Select the native WPF menu item.
        var rect=JsonSerializer.Deserialize<double[]>(JsonDocument.Parse(await Js(pet,"JSON.stringify([pet.getBoundingClientRect().x,pet.getBoundingClientRect().y,pet.getBoundingClientRect().width,pet.getBoundingClientRect().height,innerWidth,innerHeight])")).RootElement.GetString()!)!;
        var menuField=typeof(StageR4Desktop).GetField("wardrobeMenu",BindingFlags.Instance|BindingFlags.NonPublic)!;
        async Task<ContextMenu> RightClick()
        {
            foreach(var type in new[]{"mousePressed","mouseReleased"})
                await pet.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new {type,x=rect[0]+rect[2]*.50,y=rect[1]+rect[3]*.35,button="right",buttons=type=="mousePressed"?2:0,clickCount=1}));
            await UntilLong(()=>Task.FromResult(menuField.GetValue(desktop) is ContextMenu m && m.IsOpen),"native right-click wardrobe menu");
            return Assert.IsType<ContextMenu>(menuField.GetValue(desktop));
        }
        var menu=await RightClick();
        Assert.Equal("切换衣装",Assert.IsType<MenuItem>(menu.Items[0]).Header);
        var choices=menu.Items.OfType<MenuItem>().Where(x=>x.IsCheckable).ToArray();
        Assert.Equal(2,choices.Length); Assert.Single(choices.Where(x=>x.IsChecked));
        Assert.Equal("帕拉丁礼装",choices.Single(x=>x.IsChecked).Header);
        var voyager=Assert.Single(choices.Where(x=>!x.IsChecked));
        voyager.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,voyager));menu.IsOpen=false;
        await UntilLong(()=>Bool(pet,"pet.querySelector('.wardrobe-pose')?.getBoundingClientRect().width > 0"),"hold old pose while loading");
        Assert.True(await Selected("paladin"));
        await UntilLong(async ()=>runtime.ActiveRole?.AppearanceId=="voyager" && pref.Load().Selection==next && await Ready(),"Voyager committed after visual and handoff ready");
        await Until(()=>Bool(pet,"!pet.querySelector('.wardrobe-pose') && !pet.classList.contains('wardrobe-changing')"),"reveal new pose");
        Assert.Equal(roleBefore,bridge.GetViewState().RoleId);
        Assert.Equal(pos.X,native.Left,2);Assert.Equal(pos.Y,native.Top,2);
        await Capture(pet,"02-voyager");
        var standBottom=JsonDocument.Parse(await Js(pet,"""
            (()=>{let a=document.querySelector('#petCanvas').getContext('2d').getImageData(0,0,512,512).data;for(let y=511;y>=0;y--)for(let x=0;x<512;x++)if(a[(y*512+x)*4+3]>24)return y;return 0;})()
            """)).RootElement.GetInt32();
        Assert.True(await Bool(pet,"Number(pet.dataset.handoffDecodedBytes)<=72*1024*1024 && Number(pet.dataset.handoffFlowBytes)<=32*1024*1024 && !pet.dataset.handoffFailure"));
        await Until(()=>Selected("voyager"),"menu updated open profile");
        await Capture(settings,"07-profile-voyager");
        var list=await Command(settings,"settings.pack.list");
        Assert.Contains(list.EnumerateArray(),x=>x.GetProperty("id").GetString()=="official.mash.paladin");

        // Inert synthetic file, no transmission to Hermes or external application.
        var seed=Path.Combine(state.Root,"seed.md"); await File.WriteAllTextAsync(seed,"existing");
        Assert.True(await desktop.ReceiveDroppedAttachmentAsync(seed));
        var letter=await Web(()=>desktop.PropWindow(DeskPropKind.Letter),"chat-envelope-r4");
        await UntilLong(()=>Bool(letter,"selectedContexts.length===1"),"seed attachment");
        await Js(letter,"document.querySelector('#draft').value='keep this draft';document.querySelector('#draft').dispatchEvent(new Event('input'));");
        var path=Path.Combine(state.Root,"voyager.md"); await File.WriteAllTextAsync(path,"synthetic Voyager test");
        await Task.Delay(1500);
        var bodyRegions=typeof(StageR4Desktop).GetField("petAttachmentRegions",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var ctor=typeof(DragEventArgs).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        Point? HitPoint()
        {
            var g=rect; var valid=new Rect((g[0]+g[2]*30/256)*native.ActualWidth/g[4],(g[1]+g[3]*18/256)*native.ActualHeight/g[5],g[2]*196/256*native.ActualWidth/g[4],g[3]*206/256*native.ActualHeight/g[5]);
            return ((Rect[])bodyRegions.GetValue(desktop)!).Select(r=>Rect.Intersect(r,valid)).Where(r=>!r.IsEmpty&&r.Width>1&&r.Height>1)
                .OrderByDescending(r=>r.Width*r.Height).Select(r=>(Point?)new Point(r.X+r.Width/2,r.Y+r.Height/2)).FirstOrDefault();
        }
        await UntilLong(()=>Task.FromResult(HitPoint()!=null),"native body hit region");
        var point=HitPoint()!.Value;
        DragEventArgs Route(RoutedEvent evt,Point? at=null)
        {
            var e=(DragEventArgs)ctor.Invoke(new object[]{new DataObject(DataFormats.FileDrop,new[]{path}),DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy,pet,native.TranslatePoint(at??point,pet)});
            e.RoutedEvent=evt;pet.RaiseEvent(e);return e;
        }
        Task<bool> Phase(string name)=>Bool(pet,$"pet.dataset.handoffPhase==='{name}'");
        Task<bool> Idle()=>Bool(pet,"!pet.classList.contains('handoff-active')");
        Assert.Equal(DragDropEffects.Copy,Route(DragDrop.PreviewDragEnterEvent).Effects);
        await UntilLong(()=>Phase("drag"),"drag hover");
        Route(DragDrop.PreviewDragLeaveEvent);
        await UntilLong(Idle,"cancelled hover");
        Assert.True(await Bool(letter,"selectedContexts.length===1 && document.querySelector('#draft').value==='keep this draft'"));
        Assert.Equal(JsonValueKind.Undefined,channel.Sent.ValueKind);

        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        desktop.BeforeDroppedAttachmentRead=_=>gate.Task;
        try
        {
            point=HitPoint()!.Value;
            Assert.Equal(DragDropEffects.Copy,Route(DragDrop.PreviewDragEnterEvent).Effects);
            await UntilLong(()=>Phase("drag"),"second drag");
            Assert.Equal(DragDropEffects.Copy,Route(DragDrop.PreviewDropEvent).Effects);
            await UntilLong(()=>Phase("pending"),"handoff pending");
            await Capture(pet,"03-voyager-pending");
            // Verify actual layer registration, not just state-machine success.
            // The renderer uses 512 physical pixels while pointer/IK is 256 logical.
            Assert.True(await Bool(pet,"""
                (()=>{let c=document.querySelector('#handoffCanvas'),a=c.getContext('2d').getImageData(0,0,512,512).data;
                let x0=512,y0=512,x1=0,y1=0,center=0;for(let y=0;y<512;y++)for(let x=0;x<512;x++)if(a[(y*512+x)*4+3]>24){x0=Math.min(x0,x);x1=Math.max(x1,x);y0=Math.min(y0,y);y1=Math.max(y1,y);if(x>205&&x<305&&y>200&&y<340)center++;}
                return x0>80&&x1<430&&y0<90&&y1>400&&y1<510&&center>4000;})()
                """));
            var catchBottom=JsonDocument.Parse(await Js(pet,"""
                (()=>{let c=document.querySelector('#handoffCanvas'),a=c.getContext('2d').getImageData(0,0,512,512).data,r=c.getBoundingClientRect(),p=pet.getBoundingClientRect();for(let y=511;y>=0;y--)for(let x=0;x<512;x++)if(a[(y*512+x)*4+3]>24)return (r.y-p.y)*512/p.height+y*r.height/p.height;return 0;})()
                """)).RootElement.GetDouble();
            Assert.InRange(Math.Abs(catchBottom-standBottom),0,12);
            Assert.True(await Bool(letter,"selectedContexts.length===1 && document.querySelector('#draft').value==='keep this draft'"));
            await Js(settings,"document.querySelector('[data-outfit=paladin]').click()");
            await Until(()=>Bool(settings,"document.querySelector('.photos')?.getAttribute('aria-busy')==='true'"),"card switch queued");
            await Task.Delay(350);
            Assert.True(await Selected("voyager"));
            Assert.Equal("voyager",runtime.ActiveRole?.AppearanceId);Assert.Equal(next,pref.Load().Selection);
            gate.SetResult();
            await UntilLong(()=>Bool(letter,"selectedContexts.length===2 && selectedContexts.some(x=>x.text==='synthetic Voyager test')"),"one new attachment");
            await Capture(letter,"04-draft");
            await UntilLong(async ()=>runtime.ActiveRole?.AppearanceId=="paladin" && pref.Load().Selection==old && await Ready(),"deferred switch back");
            await Capture(pet,"05-paladin-returned");
            await Until(()=>Selected("paladin"),"card committed");
            var returned=await RightClick();
            Assert.Equal("帕拉丁礼装",Assert.Single(returned.Items.OfType<MenuItem>().Where(x=>x.IsChecked)).Header);
            returned.IsOpen=false;
            Assert.Equal(roleBefore,bridge.GetViewState().RoleId);
            Assert.Equal(pos.X,native.Left,2); Assert.Equal(pos.Y,native.Top,2);
            Assert.True(await Bool(letter,"selectedContexts.length===2 && document.querySelector('#draft').value==='keep this draft'"));
            Assert.Equal(JsonValueKind.Undefined,channel.Sent.ValueKind);
        }
        finally { gate.TrySetResult(); desktop.BeforeDroppedAttachmentRead=null; }
        // Deny one renderer read in the isolated installation, without changing any pack bytes.
        using (File.Open(Path.Combine(state.Root, "Packages", next.PackageId, next.PackageVersion!, "stage", "clips", "sit.json"),
            FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Js(settings,"document.querySelector('[data-outfit=voyager]').click()");
            await UntilLong(()=>Bool(settings,"!document.querySelector('#notice').hidden && document.querySelector('#notice').textContent.includes('保留原衣装')"),"failed wardrobe notice");
            await UntilLong(async ()=>await Ready() && await Bool(pet,"!pet.querySelector('.wardrobe-pose') && !pet.classList.contains('wardrobe-changing')"),"rollback visibility");
            Assert.True(await Selected("paladin"));
            Assert.Equal("paladin",runtime.ActiveRole?.AppearanceId);
            Assert.Equal(old,pref.Load().Selection);
            Assert.Equal(letterBefore,bridge.GetViewState().ActiveLetterId);
        }
        output.WriteLine("Wardrobe: native menu, both visual/texture-ready switches, cancel/drop, preserved draft and no send.");
    },TimeSpan.FromMinutes(6));
}
