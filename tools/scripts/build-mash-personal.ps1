#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PaladinWeb,
    [Parameter(Mandatory)][string]$RolePack,
    [string]$OutputDirectory = 'artifacts/releases/Personal-P04',
    [string]$RestoreSource
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'mash-stage-release-common.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$output = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory, $repo))
if (Test-Path -LiteralPath $output) { throw 'Choose a new output directory.' }
# Reviewed application assets from the full-body Paladin renderer, never from a role pack.
$assets = @{
    'index.html' = '78E55310DD0505D9679E2D74BA6BCD7A4F6D0CAD91133000987016EDEA83D49E'
    'stage.js' = 'A4DD9FAAB2738537B2D6059FD9A93E1D1A224655B7271D8BFEFA6EA0E1F0AADA'
    'stage.css' = '83A52DD426A2CD82AF584EBD587D4A52FBAFB2573381B77A8011F52782CEFFFC'
    'chibi-runtime.js' = '49811C30F3C1070362772ADCFE5253CF53D1AA5D99B3B0DC017AC942BB4F3967'
}
function Assert-PersonalInput([string]$Path, [string]$Sha256) {
    $file = Get-Item -LiteralPath $Path
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $Sha256) {
        throw "Unexpected input $($file.Name)"
    }
}
$packHash = 'D8CBE4583444B3AE1B11FEA121A8C1FF910FF74641B478C1FBC0CE2572D6B908'
Assert-PersonalInput $RolePack $packHash
foreach ($name in $assets.Keys) { Assert-PersonalInput (Join-Path $PaladinWeb $name) $assets[$name] }
$stage = New-MashReleaseDirectory -Repository $repo -OutputDirectory $output
$payload = Join-Path $stage 'MashDesktop'
$arguments = @('publish', (Join-Path $repo 'src/FgoPet.App/FgoPet.App.csproj'), '-c', 'Release',
    '-r', 'win-x64', '--self-contained', 'true', '-p:Version=1.0.0-rc.4', '-p:FileVersion=0.99.4.0', '-p:DebugType=None', '-warnaserror', '-p:UseSharedCompilation=false',
    '-m:1', '-nr:false', '--nologo', '-o', $payload)
if ($RestoreSource) { $arguments += "-p:RestoreSources=$RestoreSource" }
& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }
$adapters = Join-Path $payload 'adapters'
[void][IO.Directory]::CreateDirectory((Join-Path $adapters 'hermes-mash/src/hermes_mash'))
Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $payload
Copy-Item -LiteralPath (Join-Path $repo 'adapters/README.md') -Destination $adapters
$source = Join-Path $repo 'adapters/hermes-mash/src/hermes_mash'
Get-ChildItem -LiteralPath $source -File -Filter '*.py' |
    Copy-Item -Destination (Join-Path $adapters 'hermes-mash/src/hermes_mash')
foreach ($name in $assets.Keys) {
    $file = Join-Path $payload "Stage/Web/pet-stage-r4/$name"
    Copy-Item -LiteralPath (Join-Path $PaladinWeb $name) -Destination $file -Force
    Assert-PersonalInput $file $assets[$name]
}
& (Join-Path $PSScriptRoot 'mash-hermes/prepare-personal-stage.ps1') -Directory (Join-Path $payload 'Stage/Web/pet-stage-r4')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'mash-hermes/README-personal.txt') -Destination (Join-Path $payload 'README.txt')
Assert-MashPayload -Root $payload
Rename-Item -LiteralPath (Join-Path $payload 'FgoPet.App.exe') -NewName 'Mash.exe'
$zip = Join-Path $output 'Mash-Portable-win-x64.zip'
$setup = Join-Path $output 'Mash-Setup.exe'
& python -I -B (Join-Path $PSScriptRoot 'mash-hermes/package-desktop.py') $payload $output
if ($LASTEXITCODE -ne 0) { throw 'Desktop packaging failed.' }
$packs = Join-Path $payload 'role-packs'
[void][IO.Directory]::CreateDirectory($packs)
$target = Join-Path $packs 'default-mash.fgopetpack'
Copy-Item -LiteralPath $RolePack -Destination $target
Assert-PersonalInput $target $packHash
$ready = Join-Path $output 'MashDesktop'
if ([IO.Path]::GetFullPath($payload) -ne (Join-Path $stage 'MashDesktop') -or
    [IO.Path]::GetDirectoryName($stage) -ne $output -or (Test-Path -LiteralPath $ready)) {
    throw 'Invalid staging directory.'
}
[IO.Directory]::Move($payload, $ready)
$revision = git -C $repo rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Source revision unavailable.' }
$changes = git -C $repo status --porcelain --untracked-files=normal
if ($LASTEXITCODE -ne 0) { throw 'Worktree status unavailable.' }
$metadata = Join-Path $output 'BUILD.json'
[ordered]@{
    candidate = '1.0.0-rc.4'; revision = $revision; modified = [bool]$changes
    runtime = 'win-x64'; configuration = 'Release'; selfContained = $true
    dotnet = (dotnet --version); wix = (wix --version); signed = $false
    appAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $ready 'FgoPet.App.dll')).Hash
    msiSha256 = (Get-FileHash -LiteralPath (Join-Path $stage 'installer/Mash.msi')).Hash
    rolePackVersion = '1.0.11'
} | ConvertTo-Json | Set-Content -LiteralPath $metadata -Encoding utf8NoBOM
$files = @($zip, $setup, $metadata, (Join-Path $ready 'Mash.exe'), (Join-Path $ready 'role-packs/default-mash.fgopetpack'))
$files | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_).Hash)  $([IO.Path]::GetRelativePath($output, $_))"
} | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
Write-Output (Join-Path $ready 'Mash.exe')
