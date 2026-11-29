# Windows 道具业务试用

此本机试用配置把边缘抽屉装配进 FGO Pet 宿主。程序使用 App 的启动、资料锁、角色、插件、模型和关闭流程。可执行文件位于 [本机试用目录](../../../artifacts/mash-desk-kit-prop-expansion/README.md)。

每件道具用同一个透明 WebView2 显示经哈希核对的原稿、播放展开动画并接收纸上的输入。信纸、待办行、档案夹选项和手记卡片直接使用所属模块的受限命令。手记从 ConversationMemory 和 Understanding 读取当前角色的记录。收回时保留窗口与当前页，退出时释放会话和订阅。

业务试用版与独立样机共用信纸、封面和搭扣手势。参见[桌面道具操作](../desk-drawer-v/README.md)。

在仓库根目录使用 Windows .NET 8、Python 3 和本机已有的道具定稿构建。为试用配置指定独立的绝对构建目录。

```powershell
$build = Join-Path $env:TEMP ('desk-props-' + [guid]::NewGuid())
dotnet build src/FgoPet.App/FgoPet.App.csproj -c Release -r win-x64 --artifacts-path $build -p:DeskPropTrial=true -warnaserror
dotnet test tests/FgoPet.Windows.Tests/FgoPet.Windows.Tests.csproj -c Release --artifacts-path $build -p:DeskPropTrial=true --filter FullyQualifiedName~DeskPropBusinessTests
```

Windows 测试在隔离资料里从抽屉打开四窗。聊天使用本地测试模型作答，待办通过真实 SQLite 服务读回，主题通过设置存储读回，手记读取合成角色的一条已确认记忆。每窗均检查收纳和重新取出。
