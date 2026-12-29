#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')][string]$Version,
    [string]$Live2DRuntime
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'mash-stage-release-common.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$output = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory, $repo))
if (Test-Path -LiteralPath $output) { throw 'Choose a new output directory.' }
$local = Join-Path $repo 'packages/local'
if ($output.StartsWith($repo + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -and
    !$output.StartsWith($local + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose packages/local or a new directory outside the checkout.'
}
for ($parent = $output; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
    if ((Test-Path -LiteralPath $parent) -and
        ((Get-Item -LiteralPath $parent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Output must not cross a reparse point.'
    }
}
$runtime = Resolve-FgoPetLive2DRuntime -RepoRoot $repo -Explicit $Live2DRuntime
$revision = & git -C $repo rev-parse HEAD
if ($LASTEXITCODE) { throw 'Source revision unavailable.' }
$modified = [bool](& git -C $repo status --porcelain --untracked-files=no)
if ($LASTEXITCODE) { throw 'Worktree status unavailable.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('Mash-Windows-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
$payload = Join-Path $work 'publish'
[void][IO.Directory]::CreateDirectory($output)
try {
    $arguments = @('publish',(Join-Path $repo 'src/FgoPet.App/FgoPet.App.csproj'),'-c','Release','-r','win-x64',
        '--self-contained','true','--artifacts-path',(Join-Path $work 'dotnet'),
        "-p:FgoPetLive2DRuntime=$runtime","-p:Version=$Version","-p:FileVersion=$Version.0",
        '-p:DebugType=None','-p:UseSharedCompilation=false','-m:3','--nologo','-warnaserror','-o',$payload)
    & dotnet @arguments
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
    $adapter = Join-Path $payload 'adapters/hermes-mash'
    $python = Join-Path $adapter 'src/hermes_mash'
    [void][IO.Directory]::CreateDirectory($python)
    Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $payload
    Copy-Item -LiteralPath (Join-Path $repo 'adapters/README.md') -Destination (Join-Path $payload 'adapters')
    Get-ChildItem -LiteralPath (Join-Path $repo 'adapters/hermes-mash/src/hermes_mash') -File -Filter '*.py' |
        Copy-Item -Destination $python
    foreach ($name in 'README.md','pyproject.toml','SOUL.mash.md') {
        Copy-Item -LiteralPath (Join-Path $repo "adapters/hermes-mash/$name") -Destination $adapter
    }
    Assert-MashPayload -Root $payload
    Rename-Item -LiteralPath (Join-Path $payload 'FgoPet.App.exe') -NewName 'Mash.exe'
    & python -I -B (Join-Path $PSScriptRoot 'mash-hermes/package-desktop.py') $payload $output --version $Version --native-msi-only
    if ($LASTEXITCODE) { throw 'Desktop packaging failed.' }
    [ordered]@{
        version=$Version; revision=$revision; modified=$modified; runtime='win-x64'
        configuration='Release'; selfContained=$true; signed=$false; characterAssets='separate'
        appAssemblySha256=(Get-FileHash -LiteralPath (Join-Path $payload 'FgoPet.App.dll')).Hash
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'BUILD.json') -Encoding utf8NoBOM
    $hashes = foreach ($name in 'Mash-Setup.msi','Mash-Portable-win-x64.zip','BUILD.json') {
        "$((Get-FileHash -LiteralPath (Join-Path $output $name)).Hash)  $name"
    }
    $hashes | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
    Write-Output $output
}
finally {
    # Remove only our own disposable, direct child of the temporary directory.
    $absolute = [IO.Path]::GetFullPath($work)
    if ([IO.Path]::GetDirectoryName($absolute) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($absolute) -match '^Mash-Windows-[0-9a-f]{32}$' -and
        (Test-Path -LiteralPath $absolute) -and
        !((Get-Item -LiteralPath $absolute -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
