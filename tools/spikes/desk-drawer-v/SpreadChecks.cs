using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace DeskDrawerPreview;

internal static class SpreadChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pixel(int X,int Y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Pixel point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint handle,uint flags);
    private static bool HitsWindow(Window win,double x,double y)
    {
        var point=win.PointToScreen(new Point(x,y));
        return GetAncestor(WindowFromPoint(new Pixel((int)Math.Round(point.X),(int)Math.Round(point.Y))),2)==new WindowInteropHelper(win).Handle;
    }
    internal static async Task Run(Drawer drawer,string directory)
    {
        var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new InvalidDataException(name);checks.Add(name);}
        static async Task Wait(Func<bool> match,string name)
        {
            var watch=Stopwatch.StartNew();
            while(!match()){if(watch.Elapsed.TotalSeconds>32)throw new TimeoutException(name);await Task.Delay(40);}
        }
        static async Task<JsonElement> Eval(CoreWebView2 core,string js)
        {using var doc=JsonDocument.Parse(await core.ExecuteScriptAsync(js));return doc.RootElement.Clone();}
        static async Task Click(CoreWebView2 core,string selector,Func<bool>? closed=null)
        {
            var pos=await Eval(core,"""
              (selector=>{
                const el=document.querySelector(selector);if(!el)return null;
                const r=el.getBoundingClientRect();
                for(const v of [.5,.2,.8,.06,.94])for(const u of [.5,.2,.8,.06,.94]){
                  const x=r.left+u*r.width,y=r.top+v*r.height;
                  if(el.contains(document.elementFromPoint(x,y)))return {x,y};
                }
                return null;
              })(
              """+JsonSerializer.Serialize(selector)+")");
            if(pos.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("HIT "+selector);
            double x=pos.GetProperty("x").GetDouble(),y=pos.GetProperty("y").GetDouble();
            foreach(string kind in new[]{"mouseMoved","mousePressed","mouseReleased"}){
                var delivered=core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new
                    {type=kind,x,y,button=kind=="mouseMoved"?"none":"left",buttons=kind=="mousePressed"?1:0,clickCount=1}));
                // A successfully returned prop disposes its target before CDP can acknowledge mouseReleased.
                if(kind=="mouseReleased" && closed!=null)await Wait(closed,"return acknowledgement");
                else await delivered.WaitAsync(TimeSpan.FromSeconds(5));
            }
            await Task.Delay(55);
        }
        async Task Do(ExpandableProp win,string selector,string assertion,string name)
        {
            await Click(win.Core!,selector);
            for(int i=0;i<30;i++){
                if((await Eval(win.Core!,assertion)).ValueKind==JsonValueKind.True){Check(true,name);return;}
                await Task.Delay(45);
            }
            Check(false,name);
        }
        async Task Capture(ExpandableProp win,string name)
        {
            using var png=File.Create(Path.Combine(directory,name+".png"));
            await win.Core!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        async Task CheckCoverGesture(ExpandableProp win,string id)
        {
            var core=win.Core!;
            var chat=id=="chat";
            var start=id=="settings"?.18:chat?.35:0;
            async Task<double> Progress()=>(await Eval(core,"propPage.snapshot().progress")).GetDouble();
            async Task WaitForPose(double pose)
            {
                var timer=Stopwatch.StartNew();
                while(await Progress()!=pose)
                {
                    if(timer.Elapsed.TotalSeconds>5)throw new TimeoutException($"POSE {id} {pose}");
                    await Task.Delay(40);
                }
            }
            async Task Send(string type,double x,double y,bool pressed)
            {
                var point=await Eval(core,$$"""
                    (()=>{
                        const p=new DOMPoint({{x}},{{y}}).matrixTransform(document.querySelector('svg.stage').getScreenCTM());
                        return {x:p.x,y:p.y};
                    })()
                    """);
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new
                {
                    type, x=point.GetProperty("x").GetDouble(), y=point.GetProperty("y").GetDouble(),
                    button=type=="mouseMoved"?"none":"left",buttons=pressed?1:0,clickCount=1
                }));
            }
            if(id=="settings")
            {
                core.PostWebMessageAsJson("""{"type":"prop.pose","progress":0}""");
                await WaitForPose(0);
                await Click(core,"[aria-label='解开档案夹搭扣']");
                await WaitForPose(.18);
                Check(true,"settings-releases-clasp-before-cover");
            }
            else
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new {type="prop.pose",progress=start}));
                await WaitForPose(start);
            }
            var (x,y)=chat?(430,318):(1000,120);
            await Send("mouseMoved",x,y,false);
            await Send("mousePressed",x,y,true);
            await Send("mouseMoved",chat?x:x-180,chat?y-65:y,true);
            Check(await Progress()>start+.05,"part-follows-pointer-"+id);
            await Capture(win,id+"-held");
            await Send("mouseMoved",x,y,true);
            Check(Math.Abs(await Progress()-start)<.01,"part-reverses-with-pointer-"+id);
            await Send("mouseMoved",chat?x:x-620,chat?y-160:y,true);
            await Send("mouseReleased",chat?x:x-620,chat?y-160:y,false);
            await WaitForPose(chat?.75:1);
            Check(true,"part-completes-on-release-"+id);
        }
        drawer.SetOpen(true,false);await Task.Delay(160);
        double dpi=VisualTreeHelper.GetDpi(drawer).DpiScaleX;
        var ids=new[]{"todo","chat","journal","settings"};
        var sizes=new Dictionary<string,double>();var instances=new Dictionary<string,ExpandableProp>();
        foreach(var id in ids){
            int row=Array.IndexOf(new[]{"focus","todo","chat","journal","settings"},id);
            var pt=drawer.Tray.PointToScreen(new Point(130,87+97*row));
            drawer.Press(id,pt,dpi);drawer.Release(pt);
            var win=(ExpandableProp)drawer.Props[id];instances[id]=win;
            await Wait(()=>win.IsPageOpen,"OPEN "+id);var core=win.Core!;
            Check(core.Source=="https://desk-preview.invalid/"+id,"embedded-master-"+id);
            var area=SystemParameters.WorkArea;
            Check(win.Left>=area.Left-1&&win.Top>=area.Top-1&&win.Left+win.Width<=area.Right+1&&win.Top+win.Height<=area.Bottom+1,"fits-work-area-"+id);
            await Wait(()=>HitsWindow(win,win.ActualWidth*.48,win.ActualHeight*.45),"native artwork "+id);
            Check(win.Left+win.Width<=drawer.Left-7,"new-prop-leaves-drawer-clear-"+id);
            Check(!HitsWindow(win,2,2),"desktop-through-transparent-corner-"+id);
            if(id!="todo")await CheckCoverGesture(win,id);
            if(id=="chat"){
                await Do(win,"#letters","propPage.snapshot().history","chat-history-drawer");
                await Do(win,"[data-control=thread-2]","propPage.snapshot().thread===2 && document.querySelector('.letter-text strong').textContent.includes('11/19')","chat-history-content");
                await Do(win,"#carriers","propPage.snapshot().progress===1.05","chat-side-pocket");
                await Do(win,"[data-control=carrier-file]","propPage.snapshot().carrier==='file' && document.querySelectorAll('.letter-text')[1].textContent.includes('文件夹页')","chat-file-carrier");
            }else if(id=="todo"){
                await Do(win,"[data-control=row-1]","propPage.snapshot().checked[1]","todo-check");
                await Do(win,"[data-control=done]","propPage.snapshot().filter==='done'","todo-filter");
                await Do(win,"[data-control=pencil]","!document.getElementById('quick').hidden","todo-pencil");
                await core.CallDevToolsProtocolMethodAsync("Input.insertText",JsonSerializer.Serialize(new{text="预览速记"}));
                await Do(win,"#quick [type=submit]","propPage.snapshot().names[3]==='预览速记' && document.querySelector('#task-3').textContent==='预览速记'","todo-quick-note");
            }else if(id=="journal"){
                foreach(int i in new[]{1,2,0,2})await Do(win,"[data-control=tab-"+i+"]","propPage.snapshot().chapter==="+i,"journal-chapter-"+i);
                await Do(win,"[data-control=stamp]","propPage.snapshot().stamps[2] && document.querySelector('[data-part=jcard-item-2]').textContent.includes('已批准')","journal-page-stamp");
            }else{
                for(int i=0;i<5;i++)await Do(win,"[data-control=tab-"+i+"]","propPage.snapshot().setTab==="+i,"settings-index-"+i);
                await Do(win,"[data-control=search]","document.querySelector('#detail').open","settings-search");
                await core.CallDevToolsProtocolMethodAsync("Input.insertText",JsonSerializer.Serialize(new{text="凭据"}));
                await Do(win,"#matches [data-index='4']","propPage.snapshot().setTab===4 && !document.querySelector('#detail').open","settings-search-results");
                await Do(win,"[data-control=row-3]","document.querySelector('#detail-copy').textContent.includes('样例值')","settings-status-detail");
                await Do(win,"#detail-close","!document.querySelector('#detail').open","settings-detail-back");
                await Do(win,"[data-control=toggle]","!propPage.snapshot().toggles[4]","settings-local-switch");
                foreach(string key in new[]{"focus","todo","chat","journal"}){
                    await Do(win,"[data-control=guide-"+key+"]","propPage.snapshot().guide==='"+key+"' && propPage.snapshot().guideOpen===1","guide-open-"+key);
                    await Do(win,"#back","propPage.snapshot().guide===null && propPage.snapshot().setTab===4","guide-return-"+key);
                }
                instances["journal"].RequestFold();await Wait(()=>!instances["journal"].IsExpanded,"prepare journal link");
                await Click(core,"[data-control=journal]");await Wait(()=>instances["journal"].IsPageOpen,"settings opens journal");
                Check(ReferenceEquals(drawer.Props["journal"],instances["journal"]),"settings-reopens-existing-journal");
            }
            await Capture(win,id+"-open");
            sizes[id]=win.Width;
        }
        Check(drawer.Props.Count==4 && instances.Values.All(w=>w.IsPageOpen),"four-independent-expanded-windows");
        foreach(var (id,win) in instances){
            var core=win.Core!; var before=await Eval(core,"propPage.snapshot()");
            await Click(core,"#fold");await Wait(()=>!win.IsExpanded,"FOLD "+id);
            Check(win.IsVisible&&win.Width<sizes[id]&&drawer.Props.ContainsKey(id),"fold-retains-compact-"+id);
            var button=((Grid)win.Content).Children.OfType<Button>().Single();
            var peer=new ButtonAutomationPeer(button);((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Wait(()=>win.IsPageOpen,"REOPEN "+id);
            var after=await Eval(core,"propPage.snapshot()");
            foreach(var key in new[]{"filter","checked","names","chapter","stamps","setTab","toggles","thread","carrier"})
                if(before.GetProperty(key).GetRawText()!=after.GetProperty(key).GetRawText())throw new InvalidDataException("STATE_"+id+"_"+key);
            Check(true,"cover-reopens-same-inner-page-"+id);
            await Click(core,"#return",()=>!drawer.Props.ContainsKey(id));
            Check(!win.IsVisible,"return-removes-window-"+id);
            var slot=drawer.Tray.PointToScreen(new Point(130,87+97*Array.IndexOf(new[]{"focus","todo","chat","journal","settings"},id)));
            drawer.Press(id,slot,dpi);drawer.Release(slot);
            var retrieved=(ExpandableProp)drawer.Props[id];
            await Wait(()=>retrieved.IsPageOpen,"RETRIEVE "+id);
            var restored=await Eval(retrieved.Core!,"propPage.snapshot()");
            foreach(var key in new[]{"filter","checked","names","chapter","stamps","setTab","toggles","thread","carrier"})
                Check(restored.GetProperty(key).GetRawText()==after.GetProperty(key).GetRawText(),"returned-work-"+id+"-"+key);
            retrieved.Close();
        }
        var start=drawer.Tray.PointToScreen(new Point(130,185));var end=start+new Vector(-100*dpi,40*dpi);
        drawer.Press("todo",start,dpi);drawer.MovePointer(end);drawer.Release(end);
        Check(drawer.Props["todo"] is ExpandableProp {IsExpanded:false},"drag-out-lands-closed");
        drawer.Props["todo"].Close();
        File.WriteAllText(Path.Combine(directory,"spread-checks.json"),JsonSerializer.Serialize(new{
            count=checks.Count,checks,dpi,runtime=CoreWebView2Environment.GetAvailableBrowserVersionString(),
            input="Drawer gesture handlers, WPF button automation, coordinate-based WebView2 pointer events; local sample data."
        },new JsonSerializerOptions{WriteIndented=true}));
    }
}
