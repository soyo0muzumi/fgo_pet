[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$HarnessRoot,
    [string]$PetExecutable = (Join-Path $PSScriptRoot '../../../src/FgoPet.App/bin/Release/net8.0-windows10.0.17763.0/FgoPet.App.exe'),
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$')]
    [string]$SessionId,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$launchId = [guid]::NewGuid().ToString('N')
function Write-LaunchStage([string]$Stage, [string]$Result) {
    Write-Host (@{ at = [DateTimeOffset]::UtcNow.ToString('O'); correlation = $launchId; stage = $Stage; result = $Result } | ConvertTo-Json -Compress)
}

$harnessDirectory = (Resolve-Path -LiteralPath $HarnessRoot).Path
$petPath = (Resolve-Path -LiteralPath $PetExecutable).Path
$nodePath = (Get-Command node -CommandType Application | Select-Object -First 1).Source
$cliPath = Join-Path $harnessDirectory 'apps/cli/src/bin.ts'
$bridgePath = Join-Path $PSScriptRoot 'bridge.mjs'
$patchPath = Join-Path $PSScriptRoot 'bridge.patch.yml'
foreach ($path in @($cliPath, $bridgePath)) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required startup file is missing: $path"
    }
}

if (Test-Path -LiteralPath $patchPath) {
    $patch = Get-Content -LiteralPath $patchPath -Raw -Encoding utf8
    $sessionMatch = [regex]::Match($patch, '(?m)^\s*sessionId:\s*[''"]?([A-Za-z0-9][A-Za-z0-9_-]{0,127})[''"]?\s*$')
    if (!$sessionMatch.Success -or $sessionMatch.Groups[1].Value -eq 'replace-with-dedicated-session-id') {
        throw 'Set a dedicated CodeBuddy sessionId in bridge.patch.yml before starting.'
    }
    if ($SessionId -and $SessionId -ne $sessionMatch.Groups[1].Value) {
        throw 'The requested session differs from bridge.patch.yml. Update the local patch explicitly.'
    }
    $SessionId = $sessionMatch.Groups[1].Value
}

if ($CheckOnly) {
    Write-Host 'DSH, Node.js, the search plugin and FGO Pet startup files are available.'
    Write-Host "Dedicated session configured: $([bool]$SessionId)."
    Write-Host 'Startup uses the web profile with --patch and a shared, temporary process credential.'
    return
}

Write-LaunchStage 'input_received' 'accepted'
$listeners = @(Get-NetTCPConnection -State Listen -ErrorAction Stop)
if ($listeners.LocalPort -contains 8327 -or $listeners.LocalPort -contains 8326) {
    throw 'Close the running DSH instance before using this launcher so it can load the search plugin.'
}
if (Get-Process -Name FgoPet.App -ErrorAction SilentlyContinue) {
    throw 'Exit FGO Pet before using this launcher so it can inherit the search connection credential.'
}

if (!$SessionId) {
    $SessionId = Read-Host 'Enter the dedicated CodeBuddy session ID'
    if ($SessionId -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$' -or $SessionId -eq 'replace-with-dedicated-session-id') {
        throw 'A dedicated CodeBuddy session ID is required.'
    }
}
if (!(Test-Path -LiteralPath $patchPath)) {
    $pluginName = $bridgePath.Replace('\', '/').Replace("'", "''")
    $patch = "- insert:`n    - id: fgo-pet-search-bridge`n      name: '$pluginName'`n      config:`n        port: 8327`n        sessionId: '$SessionId'`n"
    $bytes = [Text.Encoding]::UTF8.GetBytes($patch)
    $file = [IO.File]::Open($patchPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $file.Write($bytes) }
    finally { $file.Dispose() }
}

$previousToken = [Environment]::GetEnvironmentVariable('FGO_PET_DSH_SEARCH_TOKEN', 'Process')
$harness = $null
$petStarted = $false
try {
    $env:FGO_PET_DSH_SEARCH_TOKEN = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    $start = [Diagnostics.ProcessStartInfo]::new($nodePath)
    $start.WorkingDirectory = $harnessDirectory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    foreach ($argument in @('--import', 'tsx/esm', $cliPath, '--profile', 'web', '--patch', $patchPath)) {
        $start.ArgumentList.Add($argument)
    }
    $harness = [Diagnostics.Process]::Start($start)
    Write-LaunchStage 'harness_start' 'started'
    Write-Host 'Starting DSH with the FGO Pet search plugin...'
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    $bridgeReady = $false
    while (!$bridgeReady -and [DateTime]::UtcNow -lt $deadline) {
        if ($harness.HasExited) { throw 'DSH exited before the search plugin became ready. Check its startup output.' }
        $response = $null
        try {
            $response = Invoke-WebRequest -Uri 'http://127.0.0.1:8327/v1/search' -Method Get -SkipHttpErrorCheck -TimeoutSec 1 -NoProxy
            $body = $response.Content | ConvertFrom-Json
            $bridgeReady = $response.StatusCode -eq 404 -and $body.errorCode -eq 'WEB_SEARCH_ROUTE_NOT_FOUND'
        }
        catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # The listener is expected to be absent while DSH loads its plugins.
        }
        if (!$bridgeReady) { Start-Sleep -Milliseconds 250 }
    }
    if (!$bridgeReady) { throw 'The search bridge did not become ready within 60 seconds. Check the DSH startup output.' }
    Write-LaunchStage 'bridge_ready' 'ready'

    $pet = [Diagnostics.ProcessStartInfo]::new($petPath)
    $pet.WorkingDirectory = Split-Path -Parent $petPath
    $pet.UseShellExecute = $false
    [Diagnostics.Process]::Start($pet) | Out-Null
    $petStarted = $true
    Write-LaunchStage 'pet_start' 'started'
    Write-Host 'DSH search bridge is ready on 127.0.0.1:8327. FGO Pet has started with the same credential.'
    Write-Host 'Open the dedicated CodeBuddy session in DSH. In FGO Pet, enable search and confirm CodeBuddy as its recipient.'
    $harness.WaitForExit()
    Write-LaunchStage 'harness_exit' $(if ($harness.ExitCode -eq 0) { 'success' } else { 'failed' })
    if ($harness.ExitCode -ne 0) { throw "DSH exited with code $($harness.ExitCode)." }
}
finally {
    $env:FGO_PET_DSH_SEARCH_TOKEN = $previousToken
    if ($null -ne $harness) {
        if (!$petStarted -and !$harness.HasExited) { $harness.Kill($true) }
        $harness.Dispose()
    }
}
