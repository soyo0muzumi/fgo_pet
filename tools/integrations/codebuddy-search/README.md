# CodeBuddy 本机搜索插件

本机内部使用的独立搜索插件。直接调用腾讯 CodeBuddy 的搜索接口，将标题、网址、摘要通过带临时凭据的 `127.0.0.1:8327/v1/search` 提供给 FGO Pet。运行需要 Windows、PowerShell 7、Node.js 22.1 或更新版，以及包含本机搜索桥接支持的 FGO Pet。

## 启动

退出桌宠，双击 `Start CodeBuddy Search.cmd`。首次启动会打开 CodeBuddy 登录页面。授权完成后自动启动桌宠。此入口独立运行，登录信息保存于 Windows 凭据管理器的 `fgo-pet/search/codebuddy/account`，临时桥接凭据只通过进程环境传递。插件随桌宠退出。

在桌宠「连接 → 联网与搜索」关闭再开启网页搜索，确认接收方显示 CodeBuddy，再点「测试搜索」。原有授权保留其接收方，启用 CodeBuddy 需要明确的设置操作。只将前台公开搜索词发给腾讯，后台话题素材和贴图遵循各自既有权限。

启动脚本默认使用当前仓库的 Release 构建。其他构建可通过 `-PetExecutable '<FgoPet.App.exe 的完整路径>'` 指定。账户失效时用 `start.ps1 -Login` 重新登录。插件在凭据即将过期时续期，遇到搜索 401 最多刷新并重试一次，429 会直接返回限流错误。

## 验证

`start.ps1 -CheckOnly` 检查本机依赖及登录状态。`node main.mjs --platform-directory '<FGO Pet 程序目录>' --probe` 发起一条固定公开查询，只输出成功状态和结果数量。`node --test search.test.mjs` 使用合成账户和响应验证认证、续期、请求限制与安全错误。

插件复用桌宠程序随附的 Platform 凭据适配器。独立插件的运行、登录及续期均通过自身入口完成。旧桌宠桥接协议沿用 `FGO_PET_DSH_SEARCH_TOKEN` 和 `dsh-codebuddy` 标识以兼容已有本机接入。分发此目录时仍需搭配支持该桥接协议的桌宠和本机依赖。

诊断仅记录时间、随机关联标识、阶段和安全结果码。凭据、搜索词、响应正文与浏览器登录链接均不写入诊断。上游请求限制为固定腾讯 HTTPS 地址，拒绝重定向，每次搜索最多 20 秒、响应最多 128 KiB。返回内容作为外部摘要处理。
