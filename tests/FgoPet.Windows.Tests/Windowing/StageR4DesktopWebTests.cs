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

public sealed class StageR4DesktopWebTests(ITestOutputHelper output)
{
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
                ChibiCanvasPlayer.prototype.render = function (...args) {
                    render.apply(this, args);
                    frames++;
                };
                setTimeout(() => {
                    ChibiCanvasPlayer.prototype.render = render;
                    window.observedFps = frames * 1000 / (performance.now() - started);
                }, 2000);
            })()
            """);
        await Until(() => Bool(stage, "Number.isFinite(window.observedFps)"), "render cadence");
        var fps = await Js(stage, "window.observedFps");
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
    [InlineData(DeskPropKind.Todo, "todo-clipboard-r4", ".empty-title-input", "#pen", ".grip")]
    [InlineData(DeskPropKind.Journal, "journal-book-r4", "#tabs", "#ribbon")]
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
                        const rect = root.querySelector({{JsonSerializer.Serialize(selector)}})?.getBoundingClientRect();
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
            (DeskPropKind.Journal, "journal-book-r4", "#closed-book", "document.querySelector('#table').dataset.state === 'folded'"),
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

        await Open(desk, "journal");
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-book-r4");
        Assert.Equal("3", await Js(journal, "document.querySelectorAll('#tabs button').length"));
        await Js(journal, "document.querySelector('#tabs [data-chapter=memo]').click()");
        await Until(() => Bool(journal, "document.querySelector('#book').textContent.includes('R4 memo')"), "offline memo");
        var entries = await Command(journal, "journal.correct", new { id = "memo_r4", correctedFact = "Revised fixture fact" });
        Assert.Contains(entries.EnumerateArray(), item => item.GetProperty("bodyMarkdown").GetString() == "Revised fixture fact");
        Assert.Equal("pending_sync", Assert.Single(provider.GetRequiredService<CompanionStageBridge>().GetViewState()
            .Profile.MemoryCorrections).SyncState);

        await Open(desk, "todo");
        var todo = await Web(() => desktop.PropWindow(DeskPropKind.Todo), "todo-clipboard-r4");
        await Until(() => Bool(todo, "!!document.querySelector('#todo-overview:not([hidden])')"), "Todo overview");
        await Js(todo, "document.querySelector('#todo-overview').shadowRoot.querySelector('.grip').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}));document.querySelector('button[data-act=new]').click()");
        await Until(() => Bool(todo, "!!document.querySelector('.title-input')"), "Todo editor");
        await Js(todo, """
            (() => {
                const title = document.querySelector('.title-input');
                title.value = 'R4 Todo';
                title.dispatchEvent(new Event('input', { bubbles: true }));
                document.querySelector('[data-act=priority][data-value=紧急]').click();
                document.querySelector('[data-act=due][data-i="0"]').click();
                document.querySelector('[data-act=write]').click();
            })()
            """);
        await Until(() => Bool(todo, "document.querySelector('#content').textContent.includes('R4 Todo')"), "saved Todo display");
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
        await Js(todo, root + ".querySelector('.grip').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}))");
        await Until(() => Bool(todo, "document.querySelector('#frame button.title')"), "group row");
        await Js(todo, "document.querySelector('#frame button.title').click()");
        await Until(() => Bool(todo, root + ".querySelector('.detail-title')"), "paper from group");
        await Js(todo, root + ".querySelector('.detail-return-ink').click()");
        await Until(() => Bool(todo, "document.activeElement.matches('#frame button.title')"), "group focus");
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
        await Js(letter, "document.querySelector('#chooseLetterFile').click()");
        await Until(() => Bool(letter, """
            !document.querySelector('#documentTypePreview').hidden &&
            document.querySelector('#documentTypeStamp').textContent === 'DOCX' &&
            getComputedStyle(document.querySelector('.file-type-art')).backgroundImage.includes('card-file.svg') &&
            document.querySelector('#letterFilePreview .context-excerpt').hidden
            """), "DOCX renders a type preview without reading text locally");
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
        await Open(desk, "journal");
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-book-r4");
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
        await Js(todo, "document.querySelector('.stage-tip-close').click()");
        focusService.Stop();

        // 5. Resetting tips from Settings Guiding clears seenTips and re-enables first-trigger auto tips.
        await Open(desk, "settings");
        var settings = await Web(() => desktop.PropWindow(DeskPropKind.Settings), "settings-folio-r4");
        await Js(settings, "document.querySelector('[data-page=Guiding]').click()");
        await Until(() => Bool(settings, "!!document.querySelector('[data-act=reset-tips]')"), "reset tips button visible");
        await Js(settings, "document.querySelector('[data-act=reset-tips]').click()");
        await Until(() => Task.FromResult((new StageR4PreferenceStore(state.Root).Current.SeenTips?.Length ?? 0) == 0),
            "seenTips cleared by settings reset");
        await Js(journal, "window._tipResetAuto = null; StageTips.trigger('journal.memo').then(r => window._tipResetAuto = r)");
        await Until(() => Bool(journal, "window._tipResetAuto === true"), "journal.memo auto-triggers after reset");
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
        var journal = await Web(() => desktop.PropWindow(DeskPropKind.Journal), "journal-book-r4");
        await Command(settings, "settings.preferences", new { theme = "dark", fold = true });
        await Until(() => Bool(letter, "document.documentElement.dataset.theme === 'dark'"), "letter dark theme sync");
        await Until(() => Bool(journal, "document.documentElement.dataset.theme === 'dark'"), "journal dark theme sync");

        // 5. Fold-in-place via prop.fold keeps window visible in folded state and respects dirty state.
        await Js(settings, "const n = document.querySelector('[data-nick=role]'); if (n) { n.value = 'Unsaved'; n.dispatchEvent(new Event('input', { bubbles: true })); }");
        var settingsHost = Assert.IsType<WebView2SurfaceHost>(desktop.PropWindow(DeskPropKind.Settings)!.Content);
        var journalHost = Assert.IsType<WebView2SurfaceHost>(desktop.PropWindow(DeskPropKind.Journal)!.Content);
        settingsHost.PostEvent(new { type = "prop.fold", reason = "blur" });
        journalHost.PostEvent(new { type = "prop.fold", reason = "blur" });
        await Until(() => Bool(journal, "document.querySelector('#table').dataset.state === 'folded'"), "journal folds in place");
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
