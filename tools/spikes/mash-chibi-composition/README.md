# Mash 透明窗口验证程序

独立的 Windows x64 / .NET 8 实验。用 WPF 的 WebView2CompositionControl 和 WebGL2 播放已签收的 Stage 07 原帧，仅从本机缓存读取 `idle-production.zip`、`dragged-production.zip` 和 `land-production.zip`。程序核对导出索引中固定的 ZIP SHA-256 和清单中的 PNG SHA-256。素材与程序分开交付。

## 鼠标体验

双击构建目录中的 `CompositionProbe.exe` 打开右向玛修。默认缓存位于 Windows 文档目录下的 `Codex\chibirig-host-stage07-spike\data`。按住角色并拖动，松手后观察落地并返回待机。角色仍在底板前方时，点击她四周的空白，底板会显示收到的点击次数。「结束预览」关闭两个窗口。

角色和底板均为独立测试窗口。桌面移动使用屏幕物理坐标，动画使用原清单的 24 Hz 时钟。待机跳过与下一圈首帧相同的尾帧。拎起末帧可以保持到松手，捕获丢失也会触发一次落地。每次预览加载所选方向的 48 张采样帧，始终显示一张完整身体图。

## 从源码运行

在本目录使用 .NET 8 SDK、Windows Desktop Runtime、已缓存的项目依赖及已安装的 WebView2 Runtime。下例在 PowerShell 运行。每次运行使用新的证据目录。

```powershell
dotnet restore CompositionProbe.csproj --configfile NuGet.Offline.config
dotnet build CompositionProbe.csproj -c Release --no-restore -warnaserror
$probe = '.\bin\Release\net8.0-windows10.0.17763.0\win-x64\CompositionProbe.dll'
$data = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\chibirig-host-stage07-spike\data'
$evidence = Join-Path $env:TEMP ('mash-review-' + [guid]::NewGuid())
dotnet $probe $data $evidence --review left
```

省略最后两个参数可测量六张关键帧。用 `--rehearse left` 或 `--rehearse right` 可自动回放一个完整待机周期、拎起并保持、落地接触、回到待机。自动回放直接派发播放命令，鼠标手感需在交互模式验收。直接双击时，事件保存在临时目录下本次新建的 `mash-pointer-review-*` 中。

WebView2 在系统临时目录下复用专属的 `mash-chibi-composition\webview2` 缓存。关闭后浏览器可能短暂占用其中的文件。

## 证据口径

- 像素检查在 512 × 512 的 WebGL 帧缓冲上逐像素对比独立 WPF 解码的 Alpha，并对完全不透明的像素比较 RGB。另存当前浏览器表面的透明截图。
- Windows 命中检查使用两个层叠的真实窗口。在投影到当前显示 DPI 的网格上，分别要求角色内部命中前窗、透明内部命中底板。边缘取样跳过会受缩放滤波影响的像素。窗口查询使用 [WindowFromPoint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-windowfrompoint)。
- 每轮记录实际 WebGL 渲染器、DPI、动作阶段、窗口命中和结果。页面由宿主从内嵌资源响应，图片经本机消息传入。外部网页请求在本地拦截。只保存本程序的浏览器图像。
- 这里验证了有限的身体动作、透明窗口和输入入口。正式 Portrait、道具、混合 DPI、16 槽实时驱动与正式角色包仍各有独立验收要求。
