using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskDrawerPreview;

internal static class DrawerChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X,int Y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd,uint flags);

    internal static async Task Run(Drawer drawer,string dir)
    {
        var checks=new List<string>();
        void Require(bool condition,string name)
        {
            if (!condition) throw new InvalidOperationException("CHECK_"+name);
            checks.Add(name);
        }
        async Task Settle() { drawer.UpdateLayout(); await Task.Delay(280); }
        static bool IsNativeHit(Window win,Point p) =>
            GetAncestor(WindowFromPoint(new NativePoint((int)Math.Round(p.X),(int)Math.Round(p.Y))),2)
            ==new WindowInteropHelper(win).Handle;
        var area=SystemParameters.WorkArea;
        await Settle();
        Require(drawer.Side=="right" && !drawer.IsOpen,"initial-right-closed");
        foreach(string side in new[]{"right","left"})
        {
            int sign=side=="right"?-1:1;
            drawer.Dock(side); drawer.SetOpen(false,false); await Settle();
            Require(Math.Abs(side=="right"?drawer.Left+drawer.Width-area.Right:drawer.Left-area.Left)<1.01,"work-area-"+side);
            var tabPoint=new Point(side=="right"?17:203,265);
            Point tab=drawer.Tray.PointToScreen(tabPoint);
            Require(drawer.Hit(tabPoint)=="pull" && IsNativeHit(drawer,tab),"native-tab-"+side);
            Require(!IsNativeHit(drawer,drawer.PointToScreen(new Point(drawer.Width*.5,4))),"native-empty-"+side);
            double dpi=VisualTreeHelper.GetDpi(drawer).DpiScaleX;
            drawer.Press("pull",tab,dpi); drawer.Release(tab); await Settle();
            Require(drawer.IsOpen,"click-handle-"+side);
            var todoSlot=drawer.Tray.PointToScreen(new Point(side=="right"?131:89,184));
            drawer.Press("todo",todoSlot,dpi);
            drawer.MovePointer(todoSlot+new Vector(sign*240*dpi,0));
            drawer.Release(todoSlot);
            Require(!drawer.Props.ContainsKey("todo"),"drag-back-in-same-stroke-"+side);
            foreach(string id in new[]{"chat","todo","settings","journal"})
            {
                var slot=drawer.Tray.PointToScreen(new Point(side=="right"?131:89,87+97*Array.IndexOf(new[]{"focus","todo","chat","journal","settings"},id)));
                var outside=slot+new Vector(sign*300*dpi,0);
                drawer.Press(id,slot,dpi);drawer.MovePointer(outside);drawer.Release(outside);
                var mini=(ExpandableProp)drawer.Props[id];
                drawer.SetOpen(false,false);
                var grip=mini.PointToScreen(new Point(mini.Width/2,mini.Height/2));
                var handle=drawer.Tray.PointToScreen(tabPoint);
                Require(mini.BeginMove(grip),"capture-mini-"+side+"-"+id);
                mini.MoveProp(handle);
                Require(drawer.IsOpen && mini.IsVisible,"handle-reveals-return-slot-"+side+"-"+id);
                mini.CancelMove();
                Require(!drawer.IsOpen && (mini.PointToScreen(new Point(mini.Width/2,mini.Height/2))-grip).Length<3,
                    "cancel-restores-drawer-and-prop-"+side+"-"+id);
                Require(mini.BeginMove(grip),"recapture-"+side+"-"+id);
                mini.MoveProp(handle);mini.MoveProp(outside);mini.DropProp(outside);
                Require(!drawer.IsOpen && drawer.Props.ContainsKey(id) && !mini.IsExpanded,"leave-target-keeps-prop-"+side+"-"+id);
                bool openFirst=id=="todo"||id=="journal";
                drawer.SetOpen(openFirst,false);
                var target=openFirst?todoSlot:handle;
                Require(mini.BeginMove(outside),"capture-to-stow-"+side+"-"+id);
                mini.DropProp(target);
                Require(drawer.IsOpen==openFirst && !mini.IsVisible && !drawer.Props.ContainsKey(id),"drop-stows-"+side+"-"+id);
                drawer.SetOpen(true,false);
            }
            var surface=(FrameworkElement)drawer.Content;
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(drawer.Width*2),(int)Math.Ceiling(drawer.Height*2),192,192,PixelFormats.Pbgra32);
            bitmap.Render(surface); var enc=new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream=File.Create(Path.Combine(dir,side+"-open.png"))) enc.Save(stream);
            int row=0;
            foreach (var id in new[] {"focus","todo","chat","journal","settings"})
            {
                var local=new Point(side=="right"?131:89,87+97*row++);
                var start=drawer.Tray.PointToScreen(local);
                Require(drawer.Hit(local)==id,"logical-slot-"+side+"-"+id);
                // A RenderTargetBitmap capture can invalidate a layered HWND for a render tick.
                bool native=false;
                for(int attempt=0;attempt<12 && !native;attempt++)
                {
                    await Task.Delay(50);
                    native=IsNativeHit(drawer,drawer.Tray.PointToScreen(local));
                }
                Require(native,"native-slot-"+side+"-"+id);
                drawer.Press(id,start,dpi); drawer.Release(start);
                Require(drawer.Props[id].IsVisible,"click-prop-"+side+"-"+id);
            }
            Require(drawer.Props.Count==5,"five-windows-"+side);
            var focus=drawer.Props["focus"];
            var pick=drawer.Tray.PointToScreen(new Point(side=="right"?131:89,87));
            var exact=pick+new Vector(sign*36*dpi,0);
            var over=pick+new Vector(sign*37*dpi,0);
            drawer.Press("focus",pick,dpi);
            Point old=focus.PointToScreen(new Point());
            drawer.MovePointer(exact);
            Require((focus.PointToScreen(new Point())-old).Length<2,"exact-threshold-"+side);
            drawer.MovePointer(over);
            Require((focus.PointToScreen(new Point(focus.ActualWidth/2,focus.ActualHeight/2))-over).Length<3,"continuous-position-"+side);
            drawer.Cancel();
            Require((focus.PointToScreen(new Point())-old).Length<2,"cancel-restores-existing-"+side);
            foreach (var win in drawer.Props.Values.ToArray()) win.Close();
            drawer.Press("focus",pick,dpi); drawer.MovePointer(pick+new Vector(-sign*70*dpi,0)); drawer.Release(pick+new Vector(-sign*70*dpi,0));
            Require(drawer.Props.Count==0,"wrong-direction-"+side);
            drawer.Press("focus",pick,dpi); drawer.MovePointer(exact);
            Require(drawer.Props.Count==0,"no-create-at-36-"+side);
            drawer.MovePointer(over); drawer.Cancel();
            Require(drawer.Props.Count==0,"cancel-new-"+side);
            drawer.Press("focus",pick,dpi); drawer.MovePointer(over);
            var drop=over+new Vector(sign*100*dpi,28*dpi);
            drawer.Release(drop); drawer.Release(drop);
            focus=drawer.Props["focus"];
            Require(drawer.Props.Count==1 && (focus.PointToScreen(new Point(focus.ActualWidth/2,focus.ActualHeight/2))-drop).Length<3,
                "drop-position-once-"+side);
            drawer.Press("focus",pick,dpi); drawer.Release(pick);
            Require(drawer.Props.Count==1 && ReferenceEquals(focus,drawer.Props["focus"]),"reopen-reuses-"+side);
            Require((focus.PointToScreen(new Point(focus.ActualWidth/2,focus.ActualHeight/2))-drop).Length<3,"reopen-keeps-position-"+side);
            focus.Close();
            var pull=drawer.Tray.PointToScreen(tabPoint);
            drawer.Press("pull",pull,dpi); drawer.Release(pull+new Vector(-sign*54*dpi,0)); await Settle();
            Require(!drawer.IsOpen,"push-close-"+side);
            pull=drawer.Tray.PointToScreen(tabPoint);
            drawer.Press("pull",pull,dpi); drawer.Release(pull+new Vector(sign*54*dpi,0)); await Settle();
            Require(drawer.IsOpen,"pull-open-"+side);
        }
        File.WriteAllText(Path.Combine(dir,"checks.json"),JsonSerializer.Serialize(new
            { checks, dpi=VisualTreeHelper.GetDpi(drawer).DpiScaleX, passed=checks.Count,
                input="shared gesture handlers with supplied coordinates; real HWND routing sampled with WindowFromPoint" },
            new JsonSerializerOptions{ WriteIndented=true }));
    }
}
