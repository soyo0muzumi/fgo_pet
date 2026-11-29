[CmdletBinding()]
param(
    [string]$PetExecutable = (Join-Path $PSScriptRoot '../../../src/FgoPet.App/bin/Release/net8.0-windows10.0.17763.0/FgoPet.App.exe'),
    [switch]$Login,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$petPath = (Resolve-Path -LiteralPath $PetExecutable).Path
$platformDirectory = Split-Path -Parent $petPath
$nodePath = (Get-Command node -CommandType Application | Select-Object -First 1).Source
$pwshPath = (Get-Process -Id $PID).Path
$entry = Join-Path $PSScriptRoot 'main.mjs'
foreach ($name in @('FgoPet.Platform.Contracts.dll', 'FgoPet.Platform.Windows.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $platformDirectory $name) -PathType Leaf)) { throw 'The selected FGO Pet build is incomplete.' }
}
if ($CheckOnly) {
    & $nodePath $entry --platform-directory $platformDirectory --pwsh $pwshPath --check
    if ($LASTEXITCODE -ne 0) { throw 'The account credential check failed.' }
    return
}
if (Get-Process -Name FgoPet.App -ErrorAction SilentlyContinue) { throw '请先退出桌宠，再用此入口启动联网搜索。' }
if (Get-NetTCPConnection -State Listen -LocalPort 8327 -ErrorAction SilentlyContinue) { throw '本机搜索插件已在运行，请关闭原插件窗口后重试。' }

$previousToken = [Environment]::GetEnvironmentVariable('FGO_PET_DSH_SEARCH_TOKEN', 'Process')
$bridge = $null
$petProcess = $null
try {
    $env:FGO_PET_DSH_SEARCH_TOKEN = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    $start = [Diagnostics.ProcessStartInfo]::new($nodePath)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $PSScriptRoot
    foreach ($argument in @($entry, '--platform-directory', $platformDirectory, '--pwsh', $pwshPath)) { $start.ArgumentList.Add($argument) }
    if ($Login) { $start.ArgumentList.Add('--login') }
    $bridge = [Diagnostics.Process]::Start($start)
    Write-Host '正在启动独立搜索插件。首次使用请在打开的浏览器中登录 CodeBuddy。'
    $deadline = [DateTime]::UtcNow.AddMinutes(6)
    $ready = $false
    while (!$ready -and [DateTime]::UtcNow -lt $deadline) {
        if ($bridge.HasExited) { throw '搜索插件启动失败，请检查上方的安全错误码。' }
        try {
            $response = Invoke-WebRequest -Uri 'http://127.0.0.1:8327/v1/search' -SkipHttpErrorCheck -NoProxy -TimeoutSec 1
            $body = $response.Content | ConvertFrom-Json
            $ready = $response.StatusCode -eq 404 -and $body.errorCode -eq 'WEB_SEARCH_ROUTE_NOT_FOUND'
        }
        catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # The bridge starts listening after account login completes.
        }
        if (!$ready) { Start-Sleep -Milliseconds 250 }
    }
    if (!$ready) { throw '登录或搜索插件启动超时，请重新打开启动入口。' }
    $pet = [Diagnostics.ProcessStartInfo]::new($petPath)
    $pet.UseShellExecute = $false
    $pet.WorkingDirectory = $platformDirectory
    $petProcess = [Diagnostics.Process]::Start($pet)
    Write-Host '搜索插件已连接。请在「联网与搜索」重新开启网页搜索，并确认接收方为 CodeBuddy。'
    $petProcess.WaitForExit()
}
finally {
    $env:FGO_PET_DSH_SEARCH_TOKEN = $previousToken
    if ($null -ne $bridge) {
        if (!$bridge.HasExited) { $bridge.Kill($true); $bridge.WaitForExit() }
        $bridge.Dispose()
    }
    if ($null -ne $petProcess) { $petProcess.Dispose() }
}
