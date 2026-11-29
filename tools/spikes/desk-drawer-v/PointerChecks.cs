using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DeskDrawerPreview;

// Opt-in interactive test. Only press over a verified HWND owned by this preview.
internal static class PointerChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pixel(int X,int Y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Pixel p);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h,uint flag);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pixel p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags,uint dx,uint dy,uint data,nuint extra);

    internal static async Task Run(Drawer drawer,string dir)
    {
        var checks=new List<string>();
        bool held=false;
        if (!GetCursorPos(out var original) || GetAsyncKeyState(1)<0) throw new IOException("POINTER_BUSY");
        Pixel last=original;
        void Move(Point pt)
        {
            if (!GetCursorPos(out var current) || current!=last) throw new IOException("POINTER_INTERRUPTED");
            var next=new Pixel((int)Math.Round(pt.X),(int)Math.Round(pt.Y));
            if (!SetCursorPos(next.X,next.Y)) throw new IOException("POINTER_MOVE");
            last=next;
        }
        async Task Press(Window win,Point where)
        {
            Move(where);await Task.Delay(90);
            if (!GetCursorPos(out var at) || at!=last || GetAsyncKeyState(1)<0)throw new IOException("POINTER_BUSY");
            var root=GetAncestor(WindowFromPoint(at),2);
            if(root!=new WindowInteropHelper(win).Handle)
            {
                GetWindowThreadProcessId(root,out var hitProcess);
                var trayPoint=drawer.Tray.PointFromScreen(where);
                throw new IOException($"POINTER_TARGET_{(hitProcess==Environment.ProcessId?"preview":"outside")}_{drawer.Hit(trayPoint)??"no-slot"}");
            }
            mouse_event(2,0,0,0,0);held=true;await Task.Delay(110);
        }
        async Task Release()
        {
            mouse_event(4,0,0,0,0);held=false;await Task.Delay(140);
        }
        async Task Drag(Window win,Point from,Point to)
        {
            await Press(win,from);
            for(int step=1;step<=9;step++){Move(from+(to-from)*(step/9d));await Task.Delay(30);}
            await Release();
        }
        async Task Check(Func<bool> condition,string name)
        {
            var timer=Stopwatch.StartNew();
            while(!condition())
            {
                if(timer.Elapsed>TimeSpan.FromSeconds(20))throw new InvalidDataException(name);
                await Task.Delay(50);
            }
            checks.Add(name);
        }
        try
        {
            foreach(var (id,row,side) in new[]{("todo",1,"right"),("chat",2,"left"),("journal",3,"right"),("settings",4,"left")})
            {
                drawer.Dock(side);drawer.SetOpen(true,false);await Task.Delay(180);
                var slot=drawer.Tray.PointToScreen(new Point(side=="right"?131:89,87+97*row));
                var desk=slot+new Vector((side=="right"?-300:300)*VisualTreeHelper.GetDpi(drawer).DpiScaleX,0);
                await Drag(drawer,slot,desk);
                await Check(()=>drawer.Props.TryGetValue(id,out var p)&&p is ExpandableProp {IsExpanded:false},"pull-out-"+id);
                var prop=(ExpandableProp)drawer.Props[id];
                drawer.SetOpen(false,false);await Task.Delay(100);
                if(id is "journal" or "settings")
                {
                    var edge=prop.PointToScreen(new Point(prop.Width*.89,prop.Height*.24));
                    var pivot=prop.PointToScreen(new Point(prop.Width*.02,prop.Height*.24));
                    await Drag(prop,edge,pivot);
                    await Check(()=>prop.IsPageOpen,"native-cover-drag-"+id);
                    prop.RequestFold();
                    await Check(()=>!prop.IsExpanded,"native-cover-fold-"+id);
                }
                var tab=drawer.Tray.PointToScreen(new Point(side=="right"?17:203,265));
                await Drag(prop,prop.PointToScreen(new Point(prop.Width/2,prop.Height/2)),tab);
                await Check(()=>!prop.IsVisible&&!drawer.IsOpen,"mini-to-closed-handle-"+id);
                await Press(drawer,tab);await Release();await Task.Delay(200);
                await Press(drawer,slot);await Release();
                await Check(()=>prop.IsPageOpen,"retrieve-expanded-"+id);
                var json=await prop.Core!.ExecuteScriptAsync(
                    "(()=>{const r=document.querySelector('#move').getBoundingClientRect();return [(r.left+r.width/2)/innerWidth,(r.top+r.height/2)/innerHeight]})()");
                var xy=JsonSerializer.Deserialize<double[]>(json)!;
                var handle=prop.PointToScreen(new Point(xy[0]*prop.ActualWidth,xy[1]*prop.ActualHeight));
                await Drag(prop,handle,slot);
                await Check(()=>!prop.IsVisible&&drawer.IsOpen,"expanded-to-open-drawer-"+id);
            }
            File.WriteAllText(Path.Combine(dir,"pointer-checks.json"),JsonSerializer.Serialize(new{
                checks,passed=checks.Count,dpi=VisualTreeHelper.GetDpi(drawer).DpiScaleX,
                input=drawer.InnerPage is null
                    ? "Win32 mouse input through the visible HWND, WPF compact cover and WebView2 move handle"
                    : "Win32 mouse input through the visible HWND, WPF compact cover and native capture on the paper move handle"
            },new JsonSerializerOptions{WriteIndented=true}));
        }
        finally
        {
            if(held)mouse_event(4,0,0,0,0);
            if(GetCursorPos(out var current)&&current==last)SetCursorPos(original.X,original.Y);
        }
    }
}
