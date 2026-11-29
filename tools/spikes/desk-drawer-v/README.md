# DeskDrawer-V 独立 Windows 样机

非生产代码。WPF 读取设计清单和 RGBA 资源，展示屏幕边缘抽屉。Chat、Todo、Settings、Journal 可在独立桌面窗中展开、操作示例内页、合上和再次打开。拖动缩影或展开页底部的“移动”，可把道具放回拉耳或拉开的抽屉。抽屉标出对应槽位，收回后的内页随本次试用保留。四窗共享 WebView2 环境，每份页面由对应美术定稿的 SVG 和姿态函数构建，内嵌在程序中。Focus 沿用原有闭合外观。

点击拉到桌面的 Chat 信封会先掀盖，抓露出的信纸向上抽即可阅读。抓 Journal 的右侧书口向左翻开。Settings 可点搭扣解扣，再抓右缘翻开，也可抓住搭扣一路向左拖。五枚索引签可直达对应页。两册都可以按住书脊移动。直接点击抽屉槽位可快捷展开。

从仓库根目录运行以下 PowerShell 命令。自测输出应选择一个新目录。

```powershell
$project = 'tools/spikes/desk-drawer-v/DeskDrawerPreview.csproj'
$qa = Join-Path $env:TEMP ('desk-drawer-check-' + [guid]::NewGuid())
dotnet restore $project --configfile tools/spikes/desk-drawer-v/NuGet.Offline.config
dotnet build $project -c Release --no-restore -warnaserror
dotnet run --project $project -c Release --no-build -- --selftest $qa
dotnet run --project $project -c Release --no-build -- --spreadtest "$qa-spreads"
```

需要复验 Windows 鼠标路由时，在空闲的交互桌面运行 `--pointertest "$qa-pointer"`。此项会短暂移动系统光标，按下前核对目标 HWND，并在检测到用户移动光标时中止。

重建设计素材需要本机 Chrome、Node、Python/Pillow、Windows 中文字体以及已有的 Focus-V、Todo-V、Chat-Envelope-V、Archival-V 定稿目录。以下操作仅重新生成本样机的切图与展示板。

```powershell
$masters = Join-Path $env:TEMP ('desk-drawer-masters-' + [guid]::NewGuid())
node tools/spikes/desk-drawer-v/export-masters.mjs $masters
python tools/spikes/desk-drawer-v/build_art.py $masters
python tools/spikes/desk-drawer-v/build_boards.py
```

编译时需要 Python 3 读取现有三份原稿。build_prop_pages.py 核对原稿哈希，从中提取绘图模板、样式和姿态函数，由 prop-pages.js 处理道具内页和窗口的交互。原稿变更后应先核对这些接口和画面，再更新哈希。运行发布目录中的 EXE 需要 Windows x64、.NET 8 Windows Desktop Runtime 和 WebView2 Runtime。

[四件道具展开版、操作及验证](../../../artifacts/mash-desk-kit-prop-expansion/README.md) · [原始抽屉与闭合素材](../../../artifacts/mash-desk-kit-desk-drawer-v-design/README.md)
