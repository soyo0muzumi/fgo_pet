#Requires -Version 7.2
<#
.SYNOPSIS
Build the accepted V5 player and local assets as an isolated personal preview.
.DESCRIPTION
Restore FgoPet.App for win-x64 before building. Supply the P6 directory containing
the approved .fgopetpack and Voice folder. Use a new sibling outside the checkout.
Start-Mash.cmd starts the normal portable host offline. Its Data directory
contains the local recordings and new settings. Keep that directory private.
No installer, distributable ZIP or migration of an existing profile is produced.
.EXAMPLE
./build-v5-personal-preview.ps1 -PilotRoot D:\Temp\Pilot -Destination D:\Temp\Personal
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PilotRoot,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../mash-stage-release-common.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$pilot = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $PilotRoot).Path)
$root = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Destination))
if (Test-Path -LiteralPath $root) { throw 'V5_OUTPUT_EXISTS' }
# A new sibling beside the accepted local pilot, never a repository asset or an existing profile.
if ([IO.Path]::GetDirectoryName($root) -ne [IO.Path]::GetDirectoryName($pilot) -or
    $root.StartsWith($repo + '\', [StringComparison]::OrdinalIgnoreCase) -or
    [IO.Path]::GetFileName($root) -notmatch '^[a-z0-9][a-z0-9._-]{0,79}$') {
    throw 'V5_OUTPUT_LOCATION'
}
function Assert-PlainPath([string]$Path) {
    for ($node = $Path; $node; $node = [IO.Path]::GetDirectoryName($node)) {
        if (([IO.File]::GetAttributes($node) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'V5_LINK_REJECTED'
        }
    }
}
function Assert-LocalFile([string]$Path, [string]$Hash) {
    Assert-PlainPath $Path
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -cne $Hash.ToUpperInvariant()) {
        throw 'V5_INPUT_MISMATCH'
    }
}
function Assert-V5Player([string]$Web) {
    # Bind both the relative file names and bytes, including the R10.1 modules and 15 WAVs.
    $lines = [string[]]@(Get-ChildItem -LiteralPath (Join-Path $Web 'pet-stage-r4'), (Join-Path $Web 'shared-r4/sfx') -Recurse -File |
        ForEach-Object {
            $name = [IO.Path]::GetRelativePath($Web, $_.FullName).Replace('\','/')
            $name + '=' + (Get-FileHash -LiteralPath $_.FullName).Hash
        })
    [array]::Sort($lines, [StringComparer]::Ordinal)
    $bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    if ($hash -cne '143F690091898A5B07B369ED2E4D90E4637EF67E330ECD28F94A19EE85790207') {
        throw 'V5_PLAYER_MISMATCH'
    }
    return $hash
}

$packHash = '0DA900426236930ECB859DB5338B9DBB211D3E93A13D007578DD2CF14DAA1CB1'
$indexHash = 'C866F5B641A667CA7B7223C3464756EA213D7C4D101DD3F3AC76672E19D2C3CD'
$packName = 'official.mash.paladin-1.0.26.fgopetpack'
$voice = 'Voice/Interactions/mash-v1'
$index = Join-Path $pilot "$voice/index.json"
Assert-LocalFile (Join-Path $pilot $packName) $packHash
Assert-LocalFile $index $indexHash
$catalog = Get-Content -LiteralPath $index -Raw | ConvertFrom-Json
if ($catalog.version -ne 1 -or $catalog.clips.Count -ne 23) { throw 'V5_CATALOG_INVALID' }
$local = [ordered]@{
    $packName = 'role-packs/default-mash.fgopetpack'
    "$voice/index.json" = "Data/$voice/index.json"
}
$hashes = @{ $packName = $packHash; "$voice/index.json" = $indexHash }
foreach ($clip in $catalog.clips) {
    if ($clip.id -cnotmatch '^M[0-9]{2}$') { throw 'V5_CATALOG_INVALID' }
    $name = "$voice/$($clip.id).wav"
    Assert-LocalFile (Join-Path $pilot $name) $clip.sha256
    $local.Add($name, "Data/$name")
    $hashes.Add($name, $clip.sha256)
}
$null = Assert-V5Player (Join-Path $repo 'src/FgoPet.App/Stage/Web')
$revision = git -C $repo rev-parse HEAD
if ($LASTEXITCODE) { throw 'V5_REVISION_UNAVAILABLE' }
$dirty = git -C $repo status --porcelain --untracked-files=normal
if ($LASTEXITCODE) { throw 'V5_REVISION_UNAVAILABLE' }
[void](New-Item -Path $root -ItemType Directory)
$payload = Join-Path $root 'MashDesktop'
# Publish the application's renderer directly. The legacy replacement pass is specific to 1.0.10.
& dotnet publish (Join-Path $repo 'src/FgoPet.App/FgoPet.App.csproj') -c Release -r win-x64 --self-contained true `
    --no-restore --nologo -warnaserror -m:3 -p:DebugType=None -o $payload
if ($LASTEXITCODE) { throw 'V5_PUBLISH_FAILED' }
$adapters = Join-Path $payload 'adapters'
$python = Join-Path $adapters 'hermes-mash/src/hermes_mash'
[void][IO.Directory]::CreateDirectory($python)
Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $payload
Copy-Item -LiteralPath (Join-Path $repo 'adapters/README.md') -Destination $adapters
Get-ChildItem -LiteralPath (Join-Path $repo 'adapters/hermes-mash/src/hermes_mash') -File -Filter '*.py' |
    Copy-Item -Destination $python
Assert-MashPayload -Root $payload
$playerHash = Assert-V5Player (Join-Path $payload 'Stage/Web')
Rename-Item -LiteralPath (Join-Path $payload 'FgoPet.App.exe') -NewName 'Mash-Portable.exe'
foreach ($name in $local.Keys) {
    $target = Join-Path $payload $local[$name]
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy((Join-Path $pilot $name), $target, $false)
    Assert-LocalFile $target $hashes[$name]
}
# Seed only this new portable store. A user's subsequent settings always win.
$prefs = [ordered]@{ backendMode='offline'; interactionVoiceEnabled=$true; interactionVoiceVolume=65
    effectsEnabled=$true; effectsVolume=65; voiceEnabled=$false }
$prefs | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $payload 'Data/stage-r4-preferences.json') -Encoding utf8NoBOM
[ordered]@{
    kind='local-personal-preview'; revision=$revision; modified=[bool]$dirty
    runtime='win-x64'; configuration='Release'; selfContained=$true; signed=$false
    rolePackVersion='1.0.26'; rolePackSha256=$packHash; interactionIndexSha256=$indexHash
    playerAndEffectsSha256=$playerHash; interactionClips=$catalog.clips.Count
    appAssemblySha256=(Get-FileHash -LiteralPath (Join-Path $payload 'FgoPet.App.dll')).Hash
    hostSha256=(Get-FileHash -LiteralPath (Join-Path $payload 'Mash-Portable.exe')).Hash
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root 'BUILD.json') -Encoding utf8NoBOM
@'
@echo off
setlocal
cd /d "%~dp0MashDesktop" || exit /b 1
set "MASH_DESKTOP_STATE="
set "MASH_START_GATEWAY=0"
start "" "%~dp0MashDesktop\Mash-Portable.exe" --offline
endlocal
'@ | Set-Content -LiteralPath (Join-Path $root 'Start-Mash.cmd') -Encoding ascii
Write-Output (Join-Path $root 'Start-Mash.cmd')
