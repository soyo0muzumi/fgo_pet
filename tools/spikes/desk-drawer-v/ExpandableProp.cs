using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DeskDrawerPreview;

internal sealed class ExpandableProp : Window
{
    private readonly string id, page;
    private readonly Grid surface = new();
    private readonly Button cover;
    private readonly Grid webLayer=new() {Opacity=0,IsHitTestVisible=false};
    private readonly Grid paper=new() {Visibility=Visibility.Collapsed};
    private readonly Border moveGrip=new() {Width=52,Height=25,Margin=new Thickness(0,0,0,3),
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,
        Background=Brushes.Transparent,Cursor=Cursors.SizeAll,Visibility=Visibility.Collapsed};
    private readonly Action<string,string> log;
    private readonly Action openJournal;
    private readonly Drawer drawer;
    private readonly Size compact, spread;
    private WebView2CompositionControl? browser;
    private Point? pressed;
    private Point? coverTurnStart;
    private bool turningClasp;
    private int? turningIndex;
    private double? heldPose;
    private string entry = "open";
    private Point? moveOrigin;
    private Vector grabOffset;
    private bool moved;
    private Rect compactBounds;
    private bool expanded, ready, disposed, folding;
    private int generation;
    internal bool IsExpanded => expanded;
    internal bool IsPageOpen { get; private set; }
    private CoreWebView2? businessCore;
    internal CoreWebView2? Core => businessCore ?? browser?.CoreWebView2;

    internal ExpandableProp(Drawer drawer,Prop prop,BitmapImage image,Size size,Action<string,string> log,Action openJournal)
    {
        this.drawer=drawer;
        id=prop.Id;page=$"https://desk-preview.invalid/{id}";compact=size;
        this.log=log;this.openJournal=openJournal;
        spread=id switch { "chat"=>new(720,688),"todo"=>new(460,532),"settings"=>new(960,630),"journal"=>new(840,550),_=>throw new ArgumentOutOfRangeException(nameof(prop)) };
        Title=prop.Name+" · 桌面道具预览";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        if(drawer.InnerPage!=null)Title=prop.Name+" · FGO Pet";
        AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;ShowActivated=false;
        WindowStartupLocation=WindowStartupLocation.Manual; Width=compact.Width;Height=compact.Height;
        cover=new Button { Content=new Image{Source=image,Stretch=id is "settings" or "journal"?Stretch.Fill:Stretch.Uniform},Cursor=Cursors.Hand,
            ToolTip=prop.Name+" · 单击展开，拖到抽屉收回",Template=new ControlTemplate(typeof(Button)){
                VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))} };
        System.Windows.Automation.AutomationProperties.SetName(cover,"展开"+prop.Name);
        surface.Children.Add(webLayer);
        if(drawer.InnerPage!=null)
        {
            surface.Children.Add(paper);
            surface.Children.Add(moveGrip);
            System.Windows.Automation.AutomationProperties.SetName(moveGrip,"移动道具");
            moveGrip.ToolTip="按住移动，拖到抽屉松手收回";
            moveGrip.PreviewMouseLeftButtonDown+=(_,e)=>{
                if(BeginMove(PointToScreen(e.GetPosition(this))))e.Handled=true;
            };
        }
        surface.Children.Add(cover);Content=surface;
        cover.Click+=(_,_)=>{
            var pose=id=="chat" && pressed.HasValue?"peek":"open";
            pressed=null;
            OpenSpread(entryPose:pose);
        };
        cover.PreviewMouseLeftButtonDown+=(_,e)=>{
            var point=e.GetPosition(this);
            var x=point.X/Width;
            var y=point.Y/Height;
            turningClasp=id=="settings" && x>=.724 && x<=.945 && y>=.444 && y<=.56;
            turningIndex=id=="settings" && !turningClasp && x>=.90 ? ClosedSettingsIndex(y) : null;
            if (id is "journal" or "settings" && (x>=.73 || turningClasp))
            {
                if (CaptureMouse())
                {
                    coverTurnStart=PointToScreen(point);
                    e.Handled=true;
                    return;
                }
            }
            pressed=PointToScreen(point);
        };
        cover.PreviewMouseMove+=(_,e)=>{
            if(pressed is not Point start||e.LeftButton!=MouseButtonState.Pressed)return;
            var screen=PointToScreen(e.GetPosition(this));
            var delta=screen-start;
            var dpi=VisualTreeHelper.GetDpi(this);
            if(Math.Abs(delta.X/dpi.DpiScaleX)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(delta.Y/dpi.DpiScaleY)<SystemParameters.MinimumVerticalDragDistance)return;
            pressed=null;
            if(BeginMove(start)){MoveProp(screen);e.Handled=true;}
        };
        PreviewMouseMove+=(_,e)=>{
            if(coverTurnStart is Point start)
            {
                if(e.LeftButton==MouseButtonState.Pressed)TurnCover(start,PointToScreen(e.GetPosition(this)));
                e.Handled=true;
                return;
            }
            if(moveOrigin.HasValue){MoveProp(PointToScreen(e.GetPosition(this)));e.Handled=true;}
        };
        PreviewMouseLeftButtonUp+=(_,e)=>{
            if(coverTurnStart.HasValue)
            {
                FinishCoverTurn(cancelled:false);
                e.Handled=true;
                return;
            }
            if(moveOrigin.HasValue){DropProp(PointToScreen(e.GetPosition(this)));e.Handled=true;}
        };
        LostMouseCapture+=(_,e)=>{
            if(e.OriginalSource!=this)return;
            if(coverTurnStart.HasValue)FinishCoverTurn(cancelled:true);
            else CancelMove();
        };
        var menu=new ContextMenu();
        var toggle=new MenuItem();toggle.Click+=(_,_)=>{if(expanded)RequestFold();else OpenSpread();};menu.Items.Add(toggle);
        var close=new MenuItem {Header="收回抽屉"};close.Click+=(_,_)=>drawer.Stow(id);menu.Items.Add(close);
        menu.Opened+=(_,_)=>toggle.Header=expanded?"合上道具":"展开道具";ContextMenu=menu;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            if(coverTurnStart.HasValue)FinishCoverTurn(cancelled:true);
            else if(moveOrigin.HasValue)CancelMove();
            else if(!expanded)drawer.Stow(id);
            else if(!ready)Fold();
            else return;
            e.Handled=true;
        };
        Closed+=(_,_)=>{disposed=true;generation++;foreach(var child in paper.Children.OfType<IDisposable>())child.Dispose();browser?.Dispose();browser=null;};
        if(id is "journal" or "settings")Loaded+=(_,_)=>{
            if(disposed || ready)return;
            if(drawer.InnerPage!=null)ShowInnerPage();
            else if(browser==null)_=Initialize(++generation);
        };
    }

    internal bool BeginMove(Point screen)
    {
        if(moveOrigin.HasValue || !IsVisible || !CaptureMouse())return false;
        Focus();
        moveOrigin=PointToScreen(new Point());
        grabOffset=screen-moveOrigin.Value;
        moved=false;
        log("prop-drag",id);
        return true;
    }

    private void TurnCover(Point start, Point screen)
    {
        double travel=(screen.X-start.X)/VisualTreeHelper.GetDpi(this).DpiScaleX;
        if(!expanded && Math.Abs(travel)<SystemParameters.MinimumHorizontalDragDistance)return;
        double progress;
        if(turningClasp && (travel>=0 || travel>=-28))
            progress=.18*Math.Clamp(Math.Abs(travel)/28,0,1);
        else
        {
            var distance=-travel-(turningClasp?28:0);
            var fraction=Math.Clamp(distance/(2*compact.Width),0,1);
            var turn=Math.Acos(1-2*fraction)/Math.PI;
            progress=id=="settings" ? .18+.82*turn : turn;
        }
        heldPose=progress;
        if(!expanded)OpenSpread(entryPose:"held");
        else if(ready)SendHeldPose();
    }

    private static int? ClosedSettingsIndex(double y)
    {
        // The closed archival art has five tabs on the fore-edge, with paper gaps between them.
        double offset=y*520-48;
        int index=(int)Math.Floor(offset/81);
        return index is >=0 and <5 && offset-index*81<=68 ? index : null;
    }

    private void SendHeldPose()
    {
        if(heldPose is double progress)
            Core?.PostWebMessageAsJson(JsonSerializer.Serialize(new {type="prop.pose",progress}));
    }

    private void FinishCoverTurn(bool cancelled)
    {
        coverTurnStart=null;
        if(IsMouseCaptured)ReleaseMouseCapture();
        var progress=heldPose;
        heldPose=null;
        if(!expanded)
        {
            if(!cancelled)OpenSpread(entryPose:turningClasp?"unclasp":turningIndex is int index?$"tab:{index}":"open");
            return;
        }
        entry=!cancelled && progress>=.44 ? "open"
            : !cancelled && turningClasp && progress>=.125 ? "unclasp" : "fold";
        if(ready)Core?.PostWebMessageAsString(entry);
        else if(entry=="fold")Fold();
    }

    internal bool MoveProp(Point screen)
    {
        if(!moveOrigin.HasValue)return false;
        var origin=screen-grabOffset;
        if(!moved)
        {
            var delta=origin-moveOrigin.Value;
            var dpi=VisualTreeHelper.GetDpi(this);
            moved=Math.Abs(delta.X)>=SystemParameters.MinimumHorizontalDragDistance*dpi.DpiScaleX
                || Math.Abs(delta.Y)>=SystemParameters.MinimumVerticalDragDistance*dpi.DpiScaleY;
            if(!moved)return false;
        }
        Drawer.SetOrigin(this,origin.X,origin.Y);
        return drawer.PreviewReturn(id,screen);
    }

    internal void DropProp(Point screen)
    {
        if(!moveOrigin.HasValue)return;
        bool store=MoveProp(screen);
        EndMove();
        if(store)drawer.Stow(id);
        else log("prop-drop",id);
    }

    internal void CancelMove()
    {
        if(moveOrigin is not Point origin)return;
        EndMove();
        Drawer.SetOrigin(this,origin.X,origin.Y);
        log("prop-drag-cancel",id);
    }

    private void EndMove()
    {
        moveOrigin=null;
        drawer.ClearReturnHint();
        if(IsMouseCaptured)ReleaseMouseCapture();
    }

    internal void Store()
    {
        if(coverTurnStart.HasValue)FinishCoverTurn(cancelled:true);
        if(moveOrigin.HasValue)EndMove();
        if(expanded){if(ready)Core?.PostWebMessageAsString("stored");Fold();}
        Hide();
    }

    internal void OpenSpread(Rect? placement=null, string entryPose="open")
    {
        if(disposed)return;
        if(expanded)
        {
            if(ready && (folding || !IsPageOpen) && !coverTurnStart.HasValue)
            {
                entry=entryPose;
                folding=false;
                ShowPage();
            }
            return;
        }
        entry=entryPose;
        expanded=true;compactBounds=new(Left,Top,Width,Height);
        var area=placement??SystemParameters.WorkArea;
        if (id is "journal" or "settings")
        {
            // Match the visible board to the SVG's preserveAspectRatio viewport before turning it.
            var settings=id=="settings";
            var viewBox=settings?new Rect(42,40,1084,691):new Rect(64,63,1060,660);
            var spine=settings?472:580;
            var top=settings?58:92;
            var boardHeight=settings?653:625;
            var scale=Math.Min(compact.Height/boardHeight,
                Math.Min(area.Width/viewBox.Width,Math.Max(1,area.Height-33)/viewBox.Height));
            Width=viewBox.Width*scale;Height=viewBox.Height*scale+33;
            var dx=(spine-viewBox.X)*scale;
            var dy=(top-viewBox.Y)*scale;
            Left=Clamp(compactBounds.Left-dx,area.Left,area.Right-Width);
            Top=Clamp(compactBounds.Top-dy,area.Top,area.Bottom-Height);
            compactBounds.Offset(Left+dx-compactBounds.Left,Top+dy-compactBounds.Top);
            cover.HorizontalAlignment=HorizontalAlignment.Left;
            cover.VerticalAlignment=VerticalAlignment.Top;
            cover.Margin=new Thickness(dx,dy,0,0);
        }
        else
        {
            double fit=Math.Min(1,Math.Min(area.Width*.96/spread.Width,area.Height*.92/spread.Height));
            Width=spread.Width*fit;Height=spread.Height*fit;
            Left=Clamp(compactBounds.Left+compact.Width/2-Width/2,area.Left,area.Right-Width);
            Top=Clamp(compactBounds.Top+compact.Height/2-Height/2,area.Top,area.Bottom-Height);
        }
        expandedOrigin=new(Left,Top);
        cover.MaxWidth=compact.Width;cover.MaxHeight=compact.Height;
        cover.Cursor=Cursors.AppStarting;
        log("prop-expand",id);
        if(drawer.InnerPage!=null)
        {
            ShowInnerPage();
            if(ready)ShowPage();
            return;
        }
        if(ready){ShowPage();return;}
        if(browser==null)_=Initialize(++generation);
    }

    private Point expandedOrigin;
    private static double Clamp(double v,double lo,double hi)=>Math.Clamp(v,lo,Math.Max(lo,hi));

    private async Task Initialize(int ticket)
    {
        var view=new WebView2CompositionControl {DefaultBackgroundColor=System.Drawing.Color.Transparent};
        browser=view;webLayer.Children.Add(view);
        try
        {
            var env=await drawer.GetArtEnvironment().WaitAsync(TimeSpan.FromSeconds(25));
            if(disposed||ticket!=generation)return;
            await view.EnsureCoreWebView2Async(env).WaitAsync(TimeSpan.FromSeconds(25));
            if(disposed||ticket!=generation)return;
            var core=view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=page;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(_,e)=>{
                if(e.Request.Uri==page){
                    var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("prop."+id+".html");
                    e.Response=env.CreateWebResourceResponse(stream,stream==null?404:200,stream==null?"Missing":"OK","Content-Type: text/html; charset=utf-8");
                }else if(!e.Request.Uri.StartsWith("data:image/png;base64,",StringComparison.Ordinal))
                    e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","");
            };
            var loaded=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess)loaded.TrySetException(new InvalidDataException("PAGE_NAVIGATION"));};
            core.WebMessageReceived+=(_,e)=>{
                if(disposed||ticket!=generation||e.Source!=page)return;
                switch(e.WebMessageAsJson){
                    case "\"ready\"":loaded.TrySetResult();break;
                    default:HandleGesture(e.WebMessageAsJson);break;
                }
            };
            core.Navigate(page);await loaded.Task.WaitAsync(TimeSpan.FromSeconds(12));
            if(disposed||ticket!=generation)return;
            ready=true;if(expanded)ShowPage();else webLayer.Visibility=Visibility.Collapsed;
        }
        catch(Exception ex){
            if(disposed||ticket!=generation)return;
            log("prop-load-failed",id+"-"+ex.GetType().Name);webLayer.Children.Remove(view);view.Dispose();browser=null;ready=false;
            if(expanded)Fold();
            cover.ToolTip="展开载入失败，单击可重试";
        }
    }

    internal void AttachPage(CoreWebView2 core)
    {
        var document=id=="todo" ? "https://todo.fgopet.invalid/workspace/index.html" : $"https://{id}.fgopet.invalid/index.html";
        if(disposed || core.Source!=document || businessCore!=null)return;
        businessCore=core;
        core.WebMessageReceived+=(_,e)=>{
            if(!disposed && e.Source==document && core.Source==document && e.WebMessageAsJson.StartsWith('"'))
                HandleGesture(e.WebMessageAsJson);
        };
        ready=true;
        if(expanded)ShowPage();
    }

    private void HandleGesture(string gesture)
    {
        if(!expanded)return;
        switch(gesture){
            case "\"opened\"":if(!folding){IsPageOpen=true;if(businessCore!=null)moveGrip.Visibility=Visibility.Visible;log("page-open",id);}break;
            case "\"folding\"":folding=true;IsPageOpen=false;moveGrip.Visibility=Visibility.Collapsed;break;
            case "\"folded\"":if(folding)Fold();break;
            case "\"return\"":Dispatcher.InvokeAsync(()=>{if(!disposed)drawer.Stow(id);});break;
            case "\"journal\"":if(id=="settings")openJournal();break;
            case "\"move\"":if(Mouse.LeftButton==MouseButtonState.Pressed)BeginMove(PointToScreen(Mouse.GetPosition(this)));break;
        }
    }

    private void ShowInnerPage()
    {
        if(drawer.InnerPage is not { } create)return;
        if(paper.Children.Count==0)
        {
            try {paper.Children.Add(create(id,this,paper,RequestFold));}
            catch(Exception error)
            {
                log("inner-page-failed",id+"-"+error.GetType().Name);
                var retry=new Button {Content="内页未能加载，重新打开",HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center};
                retry.Click+=(_,_)=>{paper.Children.Clear();ShowInnerPage();};
                paper.Children.Add(retry);
            }
        }
        paper.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
    }

    private void ShowPage()
    {
        void SendEntry()
        {
            if(entry=="held")SendHeldPose();
            else Core?.PostWebMessageAsString(entry);
        }
        if(businessCore!=null)
        {
            paper.Visibility=Visibility.Visible;
            cover.Visibility=Visibility.Collapsed;
            SendEntry();
            return;
        }
        if(browser==null)return;
        cover.ToolTip=Title+" · 单击展开，拖到抽屉收回";
        webLayer.Visibility=Visibility.Visible;webLayer.Opacity=1;webLayer.IsHitTestVisible=true;
        cover.Visibility=Visibility.Collapsed;
        if(!coverTurnStart.HasValue)browser.Focus();
        SendEntry();
    }
    internal void RequestFold(){if(ready&&expanded)Core?.PostWebMessageAsString("fold");else if(expanded)Fold();}
    private void Fold()
    {
        expanded=false;folding=false;IsPageOpen=false;
        moveGrip.Visibility=Visibility.Collapsed;
        paper.Visibility=Visibility.Collapsed;
        webLayer.IsHitTestVisible=false;webLayer.Opacity=0;if(ready)webLayer.Visibility=Visibility.Collapsed;
        cover.Visibility=Visibility.Visible;cover.Cursor=Cursors.Hand;
        cover.Margin=new Thickness(0);
        cover.HorizontalAlignment=HorizontalAlignment.Stretch;
        cover.VerticalAlignment=VerticalAlignment.Stretch;
        var area=SystemParameters.WorkArea;var offset=new Point(Left,Top)-expandedOrigin;
        Width=compact.Width;Height=compact.Height;
        Left=Clamp(compactBounds.Left+offset.X,area.Left,area.Right-Width);
        Top=Clamp(compactBounds.Top+offset.Y,area.Top,area.Bottom-Height);
        log("prop-fold",id);
    }
}
