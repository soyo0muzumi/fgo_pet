using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using System.IO;

namespace DeskDrawerPreview;

internal sealed class Drawer : Window
{
    private readonly DrawerAssets _assets;
    private readonly Action<string,string> _log;
    private readonly bool _activateOnClick;
    private Task<CoreWebView2Environment>? _artEnvironment;
    internal Func<string,Window,FrameworkElement,Action,FrameworkElement>? InnerPage { get; }
    private readonly Canvas _tray = new() { Width=220, Height=560 };
    private readonly TranslateTransform _slide = new();
    private readonly Dictionary<string,Window> _props = [];
    private readonly Dictionary<string,ExpandableProp> _stored = [];
    private readonly Dictionary<string,Image> _minis = [];
    private readonly Border _returnHint = new() {
        BorderBrush=Brushes.Goldenrod, BorderThickness=new Thickness(2), CornerRadius=new CornerRadius(8),
        IsHitTestVisible=false, Visibility=Visibility.Collapsed,
        Child=new TextBlock {Text="松手收回",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Background=Brushes.Cornsilk,Foreground=Brushes.SaddleBrown,Padding=new Thickness(5,2,5,2)}
    };
    private bool _peekOpen, _crossedTray, _fromStorage;
    private string? _key;
    private Point _start, _oldPosition;
    private double _initialProgress, _dpi, _fit;
    private bool _dragging, _moved, _newProp, _closing;
    internal string Side { get; private set; } = "right";
    internal bool IsOpen { get; private set; }
    internal IReadOnlyDictionary<string,Window> Props => _props;
    internal FrameworkElement Tray => _tray;
    private Face Art => _assets.Catalog.Sides[Side];
    private int Away => Side == "right" ? -1 : 1;
    private double Travel => _assets.Catalog.Open[0]-_assets.Catalog.Closed[0];
    private double Progress => Math.Clamp(1 + _slide.X * Away / Travel,0,1);

    internal Drawer(DrawerAssets assets, Action<string,string> log, bool activateOnClick,
        Func<string,Window,FrameworkElement,Action,FrameworkElement>? innerPage=null)
    {
        _assets=assets; _log=log; _activateOnClick=activateOnClick; InnerPage=innerPage;
        Title="边缘文具抽屉 · Stage 0"; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        if (innerPage!=null) Title="FGO Pet · 文具抽屉";
        AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=false; ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        _tray.RenderTransform=_slide;
        var stage=new Canvas { Width=220,Height=560, ClipToBounds=true, Children={ _tray } };
        Content=new Viewbox { Stretch=Stretch.Fill, Child=stage };
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        Dock("right");
        var menu=new ContextMenu();
        AddMenu(menu,"打开 / 合上抽屉",()=>SetOpen(!IsOpen));
        AddMenu(menu,"贴到左侧",()=>Dock("left")); AddMenu(menu,"贴到右侧",()=>Dock("right"));
        AddMenu(menu,"收回全部道具",()=> { foreach(var id in _props.Keys.ToArray()) Stow(id); });
        AddMenu(menu,innerPage==null?"退出预览":"退出 FGO Pet",Close); ContextMenu=menu;
        PreviewMouseLeftButtonDown+=(_,e)=>
        {
            var p=e.GetPosition(_tray); var key=Hit(p);
            if (key==null || !CaptureMouse()) return;
            Press(key,PointToScreen(e.GetPosition(this)),VisualTreeHelper.GetDpi(this).DpiScaleX);
            e.Handled=true;
        };
        PreviewMouseMove+=(_,e)=> { if (_key!=null) MovePointer(PointToScreen(e.GetPosition(this))); };
        PreviewMouseLeftButtonUp+=(_,e)=>
        {
            if (_key==null) return;
            Release(PointToScreen(e.GetPosition(this))); e.Handled=true;
        };
        LostMouseCapture+=(_,_)=> { if (_key!=null) Cancel(); };
        PreviewKeyDown+=(_,e)=> { if (e.Key==Key.Escape) { Cancel(); SetOpen(false); e.Handled=true; } };
        SystemParameters.StaticPropertyChanged+=WorkAreaChanged;
        Closed+=(_,_)=> { _closing=true; SystemParameters.StaticPropertyChanged-=WorkAreaChanged;
            Cancel(); foreach(var p in _props.Values.Concat(_stored.Values).ToArray()) p.Close(); _log("window","closed"); };
    }

    private static void AddMenu(ContextMenu menu,string text,Action run)
    {
        var item=new MenuItem { Header=text };
        item.Click+=(_,_)=>run(); menu.Items.Add(item);
    }

    internal async Task<CoreWebView2Environment> GetArtEnvironment()
    {
        _artEnvironment??=CoreWebView2Environment.CreateAsync(userDataFolder:Path.Combine(Path.GetTempPath(),"desk-drawer-props","webview2"),
            options:new CoreWebView2EnvironmentOptions("--disable-background-networking --disable-sync --no-first-run"));
        var attempt=_artEnvironment;
        try {return await attempt;}catch {if(_artEnvironment==attempt)_artEnvironment=null;throw;}
    }

    private void WorkAreaChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName==nameof(SystemParameters.WorkArea) && !_closing) Dispatcher.InvokeAsync(()=>Dock(Side));
    }

    internal void Dock(string side)
    {
        if (side is not ("left" or "right")) throw new ArgumentOutOfRangeException(nameof(side));
        Cancel(); ClearReturnHint(); Side=side;
        var area=SystemParameters.WorkArea;
        _fit=Math.Min(1,Math.Min(area.Height*.85/560,area.Width*.90/220));
        Width=220*_fit; Height=560*_fit; Left=side=="right"?area.Right-Width:area.Left; Top=area.Top+(area.Height-Height)/2;
        _tray.Children.Clear(); _minis.Clear();
        foreach(var layer in Art.Layers)
        {
            var r=layer.Rect;
            var im=new Image { Source=_assets[layer.File], Width=r[2], Height=r[3], Stretch=Stretch.Fill };
            Canvas.SetLeft(im,r[0]); Canvas.SetTop(im,r[1]); _tray.Children.Add(im);
            if (_assets.Catalog.Props.Any(p=>p.Id==layer.Id)) _minis.Add(layer.Id,im);
        }
        foreach(var slot in Art.Slots)
        {
            var prop=_assets.Catalog.Props.Single(p=>p.Id==slot.Id);
            AddZone(slot.Rect,prop.Name+" · 单击或向桌面拖出");
            MarkOut(slot.Id,_props.ContainsKey(slot.Id));
        }
        AddZone(Art.Handle,"打开 / 合上文具抽屉 · 右键换边或退出");
        _tray.Children.Add(_returnHint);
        SetOpen(IsOpen,false); _log("dock",side);
    }

    private void AddZone(int[] r,string name)
    {
        var zone=new Border { Width=r[2], Height=r[3], Background=Brushes.Transparent, ToolTip=name, Cursor=Cursors.Hand };
        AutomationProperties.SetName(zone,name);
        Canvas.SetLeft(zone,r[0]); Canvas.SetTop(zone,r[1]); _tray.Children.Add(zone);
    }

    internal string? Hit(Point p)
    {
        static bool Inside(int[] r,Point p)=>p.X>=r[0] && p.X<r[0]+r[2] && p.Y>=r[1] && p.Y<r[1]+r[3];
        if (Inside(Art.Handle,p)) return "pull";
        return IsOpen ? Art.Slots.FirstOrDefault(s=>Inside(s.Rect,p))?.Id : null;
    }

    internal void SetOpen(bool open,bool animate=true)
    {
        double start=_slide.X, end=open?0:-Away*Travel;
        _slide.BeginAnimation(TranslateTransform.XProperty,null);
        _slide.X=end;
        if (animate && IsLoaded && SystemParameters.ClientAreaAnimation && Math.Abs(start-end)>.1)
        {
            var animation=new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(180))
                { FillBehavior=FillBehavior.Stop, EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut} };
            _slide.BeginAnimation(TranslateTransform.XProperty,animation);
        }
        IsOpen=open; _log("drawer",open?"open":"closed");
    }

    internal void Press(string key,Point screen,double dpi)
    {
        _crossedTray=false;
        _key=key; _start=screen; _dpi=dpi; _initialProgress=Progress; _dragging=false; _moved=false;
        _log("input","down-"+key);
    }

    internal void MovePointer(Point screen)
    {
        if (_key==null) return;
        var delta=(screen-_start)/_dpi;
        if (Math.Abs(delta.X)>4 || Math.Abs(delta.Y)>4) _moved=true;
        if (_key=="pull")
        {
            if (!_moved) return;
            _slide.BeginAnimation(TranslateTransform.XProperty,null);
            double progress=Math.Clamp(_initialProgress + Away*delta.X/(Travel*_fit),0,1);
            _slide.X=-Away*Travel*(1-progress);
            return;
        }
        if (!_dragging && Away*delta.X>_assets.Catalog.DragOutDip)
        {
            _newProp=!_props.TryGetValue(_key,out var old);
            _fromStorage=_stored.ContainsKey(_key);
            if (old!=null) _oldPosition=old.PointToScreen(new Point());
            ShowProp(_key); _dragging=true;
            _log("dispatch","begin-drag-out-"+_key);
        }
        if (_dragging)
        {
            PlaceNearPointer(_props[_key],screen);
            if (_props[_key] is ExpandableProp)
            {
                if (!OverDrawer(screen)) _crossedTray=true;
                // Reversing into the original slot also works before the cursor fully clears the wood.
                if (_crossedTray || Away*delta.X<=SystemParameters.MinimumHorizontalDragDistance)
                    PreviewReturn(_key,screen);
            }
        }
    }

    internal void Release(Point screen)
    {
        if (_key==null) return;
        MovePointer(screen);
        var key=_key; _key=null;
        if (key=="pull")
        {
            double travel=Away*(screen.X-_start.X)/_dpi;
            bool open=IsOpen;
            if (!_moved) open=!IsOpen;
            else if (Math.Abs(travel)>=10) open=travel>0;
            SetOpen(open);
        }
        else if (!_dragging && !_moved)
        {
            bool fresh=!_props.TryGetValue(key,out var win);
            if (fresh)
            {
                win=ShowProp(key);
                var origin=PointToScreen(new Point(Side=="right"?0:ActualWidth,0));
                var slot=Art.Slots.Single(s=>s.Id==key).Rect;
                var anchor=_tray.PointToScreen(new Point(slot[0],slot[1]+slot[3]*.5));
                var dpi=VisualTreeHelper.GetDpi(win);
                var x=Side=="right"?origin.X-(win.Width+10)*dpi.DpiScaleX:origin.X+10*dpi.DpiScaleX;
                SetOrigin(win,x,anchor.Y-win.Height*dpi.DpiScaleY/2);
            }
            if (win is ExpandableProp expandable) expandable.OpenSpread(fresh?BesideDrawer():null);
            if (_activateOnClick) win!.Activate();
            _log("dispatch","click-"+key);
        }
        else if (_dragging)
        {
            bool returned=_returnHint.IsVisible && OverDrawer(screen);
            ClearReturnHint();
            if (returned) Stow(key);
            else _log("dispatch","drop-"+key);
        }
        _dragging=false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        _log("input","up");
    }

    internal void Cancel()
    {
        if (_key==null) return;
        string key=_key; _key=null;
        if (key=="pull") SetOpen(IsOpen,false);
        if (_dragging && _props.TryGetValue(key,out var win))
        {
            if (_fromStorage) Stow(key);
            else if (_newProp) win.Close();
            else SetOrigin(win,_oldPosition.X,_oldPosition.Y);
        }
        ClearReturnHint();
        _dragging=false; if (IsMouseCaptured) ReleaseMouseCapture(); _log("input","cancel");
    }

    private void MarkOut(string id,bool opened)
    {
        if (_minis.TryGetValue(id,out var mini)) mini.Opacity=opened?.35:1;
    }

    private bool OverDrawer(Point screen)
    {
        var local=PointFromScreen(screen);
        if (!new Rect(RenderSize).Contains(local)) return false;
        var p=_tray.PointFromScreen(screen);
        static bool Inside(int[] r,Point p)=> new Rect(r[0],r[1],r[2],r[3]).Contains(p);
        return Inside(Art.Handle,p) || IsOpen && Inside(Art.Layers.First(l=>l.Id=="case").Rect,p);
    }

    internal bool PreviewReturn(string id,Point screen)
    {
        if (!OverDrawer(screen)) { ClearReturnHint(); return false; }
        if (!IsOpen)
        {
            _peekOpen=true;
            SetOpen(true,false);
        }
        var slot=Art.Slots.Single(s=>s.Id==id).Rect;
        Canvas.SetLeft(_returnHint,slot[0]);Canvas.SetTop(_returnHint,slot[1]);
        _returnHint.Width=slot[2];_returnHint.Height=slot[3];_returnHint.Visibility=Visibility.Visible;
        return true;
    }

    internal void ClearReturnHint()
    {
        _returnHint.Visibility=Visibility.Collapsed;
        if (_peekOpen) { _peekOpen=false; SetOpen(false,false); }
    }

    internal void Stow(string id)
    {
        if (!_props.TryGetValue(id,out var win)) return;
        if (win is not ExpandableProp prop) { win.Close(); return; }
        prop.Store();
        _props.Remove(id);_stored.Add(id,prop);
        MarkOut(id,false);_log("prop-stow",id);
    }

    private Rect BesideDrawer()
    {
        var work=SystemParameters.WorkArea;
        double left=Side=="right"?work.Left:Left+ActualWidth+8;
        double right=Side=="right"?Left-8:work.Right;
        return new Rect(left,work.Top,Math.Max(1,right-left),work.Height);
    }

    internal void OpenPaper(string id)
    {
        bool fresh=!_props.ContainsKey(id);
        var prop=(ExpandableProp)ShowProp(id);
        prop.OpenSpread(fresh?BesideDrawer():null);
        prop.Activate();
    }

    private Window ShowProp(string id)
    {
        if (_props.TryGetValue(id,out var previous)) return previous;
        if (_stored.Remove(id,out var stored))
        {
            _props.Add(id,stored);stored.Show();MarkOut(id,true);_log("prop-retrieve",id);return stored;
        }
        var p=_assets.Catalog.Props.Single(p=>p.Id==id);
        var image=_assets[p.Preview];
        bool book=id is "journal" or "settings";
        double fit=book
            ? Math.Min((SystemParameters.WorkArea.Height-38)*.52,390)/image.PixelHeight
            : Math.Min(200d/image.PixelWidth,158d/image.PixelHeight)*_fit;
        if(id!="focus")
        {
            double height=image.PixelHeight*fit;
            double width=id switch{
                "settings"=>height*652/653,
                "journal"=>height*496/625,
                _=>image.PixelWidth*fit
            };
            var prop=new ExpandableProp(this,p,image,new Size(width,height),_log,
                ()=>OpenPaper("journal")) {Owner=this,Left=Left,Top=Top};
            return RegisterProp(id,prop);
        }
        var content=new Image {Source=image,Stretch=Stretch.Uniform,Cursor=Cursors.SizeAll,
            ToolTip=p.Name+" · 道具外观预览，右键收回"};
        var win=new Window { Title=p.Name+" · 道具外观预览", Content=content,
            Width=image.PixelWidth*fit,Height=image.PixelHeight*fit,
            Left=Left,Top=Top,WindowStartupLocation=WindowStartupLocation.Manual,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,
            ShowInTaskbar=false,ShowActivated=false,Topmost=id=="focus" };
        var menu=new ContextMenu(); AddMenu(menu,"收回"+p.Name,win.Close); win.ContextMenu=menu;
        win.MouseLeftButtonDown+=(_,e)=>{ if(e.ButtonState==MouseButtonState.Pressed) win.DragMove(); };
        win.KeyDown+=(_,e)=>{ if(e.Key==Key.Escape) win.Close(); };
        return RegisterProp(id,win);
    }

    private Window RegisterProp(string id,Window win)
    {
        win.Closed+=(_,_)=> { _props.Remove(id); _stored.Remove(id); MarkOut(id,false); _log("prop-close",id); };
        _props.Add(id,win);
        win.Show(); MarkOut(id,true); _log("prop-open",id);
        return win;
    }

    private static void PlaceNearPointer(Window win,Point screen)
    {
        var dpi=VisualTreeHelper.GetDpi(win);
        SetOrigin(win,screen.X-win.Width*dpi.DpiScaleX/2,screen.Y-win.Height*dpi.DpiScaleY/2);
    }

    internal static void SetOrigin(Window win,double x,double y)
    {
        if (!SetWindowPos(new WindowInteropHelper(win).Handle,0,(int)Math.Round(x),(int)Math.Round(y),0,0,0x15))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
}
