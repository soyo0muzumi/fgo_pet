using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DeskDrawerPreview;
using FgoPet.App.Bootstrap;
using FgoPet.App.Dialogue;
using FgoPet.App.Memory;
using FgoPet.App.Runtime;
using FgoPet.App.Services;
using FgoPet.App.Theming;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.Core.Memory;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Persistence;
using FgoPet.UiSdk;
using FgoPet.UiFoundation.Theming;
using FgoPet.Windows.Tests.Dialogue;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Shell;

public sealed class DeskPropBusinessTests
{
    [Theory]
    [InlineData("chat",2)]
    [InlineData("todo",1)]
    [InlineData("settings",4)]
    [InlineData("journal",3)]
    public Task Business_page_operates_inside_prop_and_survives_return(string id,int row) => StaRunner.RunAsync(async () =>
    {
        var services=new ServiceCollection().AddFgoPet([]);
        var vm=DialogueWindowIntegrationTests.CreateViewModel(providerResolver:new LocalReply());
        services.AddSingleton(vm).AddSingleton(vm.Conversation);
        await using var provider=services.BuildServiceProvider();
        var db=provider.GetRequiredService<RuntimeDatabase>();
        new RuntimeDatabaseMigrator(db).Migrate();
        provider.GetRequiredService<AppRuntime>().SetActiveRole(new("local.test","default","1","fixture-prop"));
        vm.Conversation.SetActiveServant("fixture-prop");
        if(id=="journal")
        {
            var history=new SqliteConversationRepository(db);
            history.CreateConversation("desk-journal-session","fixture-prop",
                new ContentContextKey("fixture-prop","local.test","1","default","1","1"),DateTimeOffset.UtcNow);
            var records=new SqliteMemoryRepository(db);
            records.AddCandidate(new("desk-memory","fixture-prop","desk-journal-session","前辈读书时，习惯用蓝色书签标出下一次要读的地方。",DateTimeOffset.UtcNow));
            await new MemoryCandidateService(records,TimeProvider.System).ReviewAsync("fixture-prop","desk-memory",
                MemoryReviewAction.Approve,null,default);
        }
        var drawer=FgoPet.App.App.CreateDeskDrawer(provider);
        drawer.Show();
        try
        {
            drawer.SetOpen(true,false);drawer.UpdateLayout();
            var slot=drawer.Tray.PointToScreen(new Point(130,87+97*row));
            void Take(){drawer.Press(id,slot,1);drawer.Release(slot);}
            Take();
            var prop=Assert.IsType<ExpandableProp>(drawer.Props[id]);
            await Wait(()=> Task.FromResult(prop.IsPageOpen),"artwork open "+id);
            var host=Assert.Single(Hosts((Grid)prop.Content));
            await Wait(()=>Task.FromResult(host.State!=WebSurfaceState.Initializing),"owner startup "+id);
            Assert.Equal(WebSurfaceState.Ready,host.State);
            var web=Assert.Single(host.Children.OfType<WebView2CompositionControl>()).CoreWebView2;
            Assert.Equal(id+".fgopet.invalid",new Uri(web.Source).Host);
            Task<string> Js(string script)=>web.ExecuteScriptAsync(script);
            Assert.Equal("true",await Js("!!document.querySelector('#surface svg.stage') && document.body.dataset.prop===" + JsonSerializer.Serialize(id)));
            Assert.Same(web,prop.Core);
            Task Ready(string script)=>Wait(async ()=>await Js(script)=="true",id+" "+script);
            async Task Type(string selector,string text)
            {
                await Js($"document.querySelector('{selector}').focus()");
                await web.CallDevToolsProtocolMethodAsync("Input.insertText",JsonSerializer.Serialize(new{text}));
            }
            async Task Click(string selector)
            {
                var selectorJson=JsonSerializer.Serialize(selector);
                var point=JsonSerializer.Deserialize<double[]>(await Js("(()=>{const e=document.querySelector("+selectorJson+
                    ");if(!e)return [];const r=e.getBoundingClientRect();for(const fx of [.5,.8,.2])for(const fy of [.5,.25,.75]){"+
                    "const x=r.x+r.width*fx,y=r.y+r.height*fy;if(e.contains(document.elementFromPoint(x,y)))return [x,y];}return []})()"));
                Assert.True(point?.Length==2,"No visible hit on "+selector);
                foreach(var kind in new[]{"mousePressed","mouseReleased"})
                    await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        JsonSerializer.Serialize(new{type=kind,x=point![0],y=point[1],button="left",clickCount=1}));
            }
            switch(id)
            {
                case "chat":
                    await Ready("!!document.querySelector('svg #letter-draft:not(:disabled)')");
                    await Click("#letter-draft");
                    await Type("#letter-draft","午休想接着读昨天的书，书签还在吗？");
                    await Ready("!document.querySelector('#letter-send').disabled");
                    await Click("#letter-send");
                    await Ready("document.querySelector('#letter-reply').textContent.includes('在的。蓝色书签还夹在昨天读到的那一页。')");
                    Assert.Contains(vm.Conversation.Turns,t=>t.Text.Contains("在的。蓝色书签还夹在昨天读到的那一页。"));
                    await Click(".pen-actions button:first-child");
                    await Ready("document.querySelector('#letter-turns').textContent.includes('写一封新信')");
                    await Click(".pen-actions button:first-child");
                    break;
                case "todo":
                    await Click("[aria-label=写待办]");
                    await Type("#task-title","午休前归还图书馆的书");
                    await Click("#todo-editor button[type=submit]");
                    var todos=provider.GetRequiredService<TodoApplicationService>();
                    await Wait(()=>Task.FromResult(todos.ListActive().Any(t=>t.Title=="午休前归还图书馆的书")),"todo persisted");
                    await Ready("document.querySelector('.task-name').textContent==='午休前归还图书馆的书'");
                    await Click(".task-name");
                    await Type("#todo-editor textarea","带上蓝书签");
                    await Click("#todo-editor button[type=submit]");
                    await Wait(()=>Task.FromResult(todos.ListActive().Any(t=>t.Description=="带上蓝书签")),"edit on paper");
                    await Ready("document.querySelector('#todo-editor').getBoundingClientRect().width===0");
                    await Click("[data-part=row-box-0]");
                    await Wait(()=>Task.FromResult(todos.ListHistory().Any(t=>t.Title=="午休前归还图书馆的书")),"check on paper");
                    await Click("[data-part=tab-sage]");
                    await Ready("document.querySelector('.pocket-tools span').textContent.startsWith('完成')");
                    await Ready("document.querySelector('.task-name').textContent==='午休前归还图书馆的书'");
                    break;
                case "settings":
                    await Ready("document.querySelector('[data-part=set-r1-title]').textContent==='跟随系统' && !['待载入','…'].includes(document.querySelector('[data-part=set-r2-badge]').textContent)");
                    await Click("[data-part=set-row-3]");
                    await Wait(()=>Task.FromResult(provider.GetRequiredService<ThemeService>().SelectedTheme==AppTheme.FgoDark),"saved theme");
                    Assert.Equal(AppTheme.FgoDark,provider.GetRequiredService<IThemeSettingsStore>().Load().Theme);
                    break;
                case "journal":
                    await Ready("document.querySelector('#journal-excerpt').textContent.includes('前辈读书时，习惯用蓝色书签标出下一次要读的地方。')");
                    await Click("#journal-excerpt button");
                    await Ready("document.querySelector('#journal-leaf').textContent.includes('前辈读书时，习惯用蓝色书签标出下一次要读的地方。')");
                    await Click("#journal-leaf button");
                    await Click("[data-part=journal-tab-understanding]");
                    await Ready("document.body.dataset.pageId==='Understanding' && document.querySelector('#journal-index strong').textContent==='她的想法'");
                    await Click("[data-part=journal-tab-memory]");
                    await Ready("document.querySelector('#journal-excerpt').textContent.includes('前辈读书时，习惯用蓝色书签标出下一次要读的地方。')");
                    await Js("""
                        (() => {
                          const bridge=window.chrome.webview;
                          function receive({data}) {
                            if(data.requestId!=="journal-scope-check")return;
                            window.journalDenied=data.success===false;
                            bridge.removeEventListener("message",receive);
                          }
                          bridge.addEventListener("message",receive);
                          bridge.postMessage({type:"settings.navigate",requestId:"journal-scope-check",payload:{pageId:"Theme"}});
                        })()
                        """);
                    await Ready("window.journalDenied===true && document.body.dataset.pageId==='ConversationMemory'");
                    await Click("[data-part=journal-tab-topics]");
                    await Ready("document.body.dataset.pageId==='Understanding' && document.querySelectorAll('#journal-index button').length>1");
                    await Click("[data-part=journal-tab-memory]");
                    await Ready("document.querySelector('#journal-excerpt').textContent.includes('前辈读书时，习惯用蓝色书签标出下一次要读的地方。')");
                    break;
            }
            Assert.Equal("true",await Js("!document.querySelector('#composer,#workspace-tasks,.settings-sidebar,.cm-page')"));
            if(Environment.GetEnvironmentVariable("DESK_PROP_TEST_PICTURES") is { Length: >0 } output)
            {
                System.IO.Directory.CreateDirectory(output);
                using var picture=System.IO.File.Create(System.IO.Path.Combine(output,id+".png"));
                await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,picture);
            }
            prop.RequestFold();
            await Wait(()=>Task.FromResult(!prop.IsExpanded),"fold "+id);
            var grip=prop.PointToScreen(new Point(prop.Width/2,prop.Height/2));
            Assert.True(prop.BeginMove(grip));prop.DropProp(slot);
            Assert.False(drawer.Props.ContainsKey(id));Take();
            await Wait(()=>Task.FromResult(prop.IsPageOpen),"retrieve "+id);
            Assert.Same(host,Assert.Single(Hosts((Grid)prop.Content)));
            Assert.True(host.IsVisible);
            if(id=="todo")await Ready("document.querySelector('.task-name').textContent==='午休前归还图书馆的书'");
            if(id=="chat")await Ready("document.querySelector('#letter-reply').textContent.includes('在的。蓝色书签还夹在昨天读到的那一页。')");
            if(id=="settings")await Ready("document.querySelector('[data-part=set-row-3]').getAttribute('aria-pressed')==='true'");
            if(id=="journal")await Ready("document.querySelector('#journal-excerpt').textContent.includes('前辈读书时，习惯用蓝色书签标出下一次要读的地方。')");
            var move=await prop.Core!.ExecuteScriptAsync(
                "(()=>{const r=document.querySelector('#move').getBoundingClientRect();return [(r.x+r.width/2)/innerWidth,(r.y+r.height/2)/innerHeight]})()");
            var fraction=JsonSerializer.Deserialize<double[]>(move)!;
            var local=new Point(prop.ActualWidth*fraction[0],prop.ActualHeight*fraction[1]);
            var hit=Assert.IsAssignableFrom<DependencyObject>(prop.InputHitTest(local));
            Assert.Equal("移动道具",System.Windows.Automation.AutomationProperties.GetName(hit));
            Assert.True(prop.BeginMove(prop.PointToScreen(local)));
            prop.DropProp(slot);
            Assert.False(prop.IsVisible);
            if(id=="settings" && Environment.GetEnvironmentVariable("DESK_PROP_POINTER_TEST_OUTPUT") is { Length: >0 } pointerOutput)
            {
                System.IO.Directory.CreateDirectory(pointerOutput);
                await PointerChecks.Run(drawer,pointerOutput);
            }
        }
        finally { drawer.Close(); }
    },TimeSpan.FromMinutes(2));

    private static IEnumerable<WebView2SurfaceHost> Hosts(Panel panel)
    {
        foreach(var child in panel.Children)
            if(child is WebView2SurfaceHost host)yield return host;
            else if(child is Panel nested)foreach(var item in Hosts(nested))yield return item;
    }

    private static async Task Wait(Func<Task<bool>> condition,string stage)
    {
        var timer=Stopwatch.StartNew();
        while(!await condition()){Assert.True(timer.Elapsed<TimeSpan.FromSeconds(20),stage);await Task.Delay(60);}
    }

    private sealed class LocalReply : IChatProviderResolver,IChatProvider
    {
        public IChatProvider Resolve()=>this;
        public string ProviderId=>"test";
        public string ModelId=>"test-model";
        public Task<IReadOnlyList<ProviderModel>> ListModelsAsync(CancellationToken token)=>Task.FromResult<IReadOnlyList<ProviderModel>>([]);
        public async IAsyncEnumerable<ChatStreamChunk> StreamAsync(ChatRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();await Task.Yield();
            yield return new("""{"text":"在的。蓝色书签还夹在昨天读到的那一页。","emotion":"neutral"}""",true,"stop");
        }
    }
}
