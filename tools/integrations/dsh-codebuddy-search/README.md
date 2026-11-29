# FGO Pet DSH CodeBuddy 搜索插件

需要独立运行时，使用相邻的 [CodeBuddy 本机搜索插件](../codebuddy-search/README.md)。它包含双击启动入口和独立账号管理。

这个插件由 DeepSeek Harness 加载，通过本机 `127.0.0.1:8327` 向 FGO Pet 提供标题、网址和摘要。搜索词由 DSH 发给腾讯 CodeBuddy。FGO Pet 通过「连接 → 联网与搜索」授权，已有启用的搜索授权会继续使用保存的来源。

## 启用

需要包含外接搜索支持的 FGO Pet、能使用 CodeBuddy 原生搜索的 DSH 和 Node.js 22.1 或更新版。

### 联合启动

退出当前的 DSH 和 FGO Pet 后，在 PowerShell 7 运行以下命令。`HarnessRoot` 是 DSH 源码目录，`SessionId` 是专用 CodeBuddy 测试会话的 ID。脚本生成本地 `bridge.patch.yml`，以 `--profile web --patch` 启动 DSH，等待搜索桥就绪，再以相同的临时凭据启动 FGO Pet。首次启动也可省略 `SessionId` 并按提示输入，后续启动复用本地配置。

```powershell
./start.ps1 -HarnessRoot '<DSH 源码目录>' -SessionId '<CodeBuddy 专用会话 ID>'
```

默认启动当前仓库的 Release 桌宠。使用其他构建时，传入 `-PetExecutable '<FgoPet.App.exe 的完整路径>'`。`-CheckOnly` 只检查启动文件与本地会话配置。脚本通过进程环境传递凭据，不把它写入磁盘。关闭或重启 DSH 后，需要通过此入口重新联合启动。

启动后打开 DSH 专用会话，保持 Jet Hub 原生搜索开启。在 FGO Pet 的「联网与搜索」关闭再开启网页搜索，确认接收方显示 CodeBuddy，然后点「测试搜索」。本地 `bridge.patch.yml` 保存会话绑定并被忽略。

### 分别启动

1. 解压插件。复制 `bridge.patch.example.yml` 为同目录的 `bridge.patch.yml`，把 `sessionId` 换成专用 CodeBuddy 测试会话的 ID。保持 Jet Hub 原生搜索开启，并在启动后打开该会话。
2. 在 PowerShell 7 生成本次启动的随机凭据。用平时的 DSH 启动命令加 `--patch`，传入 `bridge.patch.yml` 的绝对路径。用同一环境启动 FGO Pet，使两端进程都能读取该变量。重新启动通常会短暂中断现有 DSH 反代连接。

   ```powershell
   $env:FGO_PET_DSH_SEARCH_TOKEN = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_')
   ```

3. 在 FGO Pet 的「联网与搜索」开启网页搜索。若当前已有 DuckDuckGo 或 Exa 授权，关闭后再开启，确认页面注明接收方是 CodeBuddy。点「测试搜索」发一条固定的公开查询。

返回的来源以摘要形式提供给前台聊天。后台话题素材和贴图使用各自的 DuckDuckGo 授权。

## 停用

在 FGO Pet 关闭网页搜索。下一次启动 DSH 时去掉插件的 `--patch` 参数，启动 FGO Pet 时去掉 `FGO_PET_DSH_SEARCH_TOKEN`。需要常规搜索时，从同一设置页重新启用。

## 验证

在源码目录运行 `node --test bridge.test.mjs` 可验证授权、结果结构和断开取消。真实联网可从 FGO Pet 设置点「测试搜索」，或在两端运行期间发送一条公开查询。

```powershell
$body = @{ protocolVersion = 1; query = 'Godot official download'; maxResults = 3 } | ConvertTo-Json -Compress
Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:8327/v1/search' -ContentType 'application/json' `
    -Headers @{ Authorization = "Bearer $env:FGO_PET_DSH_SEARCH_TOKEN" } -Body $body
```
