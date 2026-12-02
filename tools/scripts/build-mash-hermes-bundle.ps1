#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$OutputDirectory = 'artifacts/releases/wp4',
    [string]$StandaloneZip,
    [string]$Live2DRuntime,
    [Parameter(Mandatory)][string]$HermesSource,
    [Parameter(Mandatory)][string]$PythonHome,
    [Parameter(Mandatory)][string]$HermesSitePackages
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'mash-stage-release-common.ps1')
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = [IO.Path]::GetFullPath($OutputDirectory, $repo)
$staging = New-MashReleaseDirectory -Repository $repo -OutputDirectory $output
if (!$StandaloneZip) {
    $StandaloneZip = & (Join-Path $PSScriptRoot 'build-mash-stage-standalone.ps1') -OutputDirectory $output -Live2DRuntime $Live2DRuntime
}
$payload = Join-Path $staging 'payload'
[IO.Compression.ZipFile]::ExtractToDirectory([IO.Path]::GetFullPath($StandaloneZip, $repo), $payload)
Assert-MashPayload -Root $payload
$runtime = Join-Path $payload 'runtime/hermes'
if (Test-Path -LiteralPath $runtime) { throw 'The Stage ZIP must be the Standalone edition.' }
$python = Join-Path $runtime 'python'
$source = Join-Path $runtime 'agent'
[void][IO.Directory]::CreateDirectory($python)
[void][IO.Directory]::CreateDirectory($source)
$PythonHome = (Get-Item -LiteralPath $PythonHome).FullName
$HermesSource = (Get-Item -LiteralPath $HermesSource).FullName
$HermesSitePackages = (Get-Item -LiteralPath $HermesSitePackages).FullName
foreach ($file in 'python.exe', 'pythonw.exe', 'LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $PythonHome $file) -Destination $python
}
Get-ChildItem -LiteralPath $PythonHome -Filter '*.dll' -File | Copy-Item -Destination $python
Copy-MashTree (Join-Path $PythonHome 'DLLs') (Join-Path $python 'DLLs') @('/XF', '*.pdb', '*.pyc')
Copy-MashTree (Join-Path $PythonHome 'Lib') (Join-Path $python 'Lib') @('/XD', 'site-packages', '__pycache__', 'test', '/XF', '*.pdb', '*.pyc')
Copy-MashTree $HermesSitePackages (Join-Path $python 'Lib/site-packages') @('/XD', '__pycache__', '/XF',
    '*.pth', '__editable__*', '*.pyc', '*.pdb', '*.log', '.env', 'direct_url.json')
$bundledSite = Join-Path $python 'Lib/site-packages'
# Native Hermes Cron removes PYTHONPATH from child processes. Keep these package-relative imports.
@('../../../agent', '../../../../../adapters/hermes-mash/src') |
    Set-Content -LiteralPath (Join-Path $bundledSite 'mash-hermes-bundle.pth') -Encoding ascii
if (Test-Path -LiteralPath (Join-Path $bundledSite 'win32/lib/pywin32_bootstrap.py')) {
    @('win32', 'win32/lib', 'Pythonwin', 'import pywin32_bootstrap') |
        Set-Content -LiteralPath (Join-Path $bundledSite 'pywin32.pth') -Encoding ascii
}
$tracked = @(& git -C $HermesSource ls-tree --name-only HEAD)
if ($LASTEXITCODE -ne 0) { throw 'HermesSource must be a Git checkout.' }
$wanted = @('LICENSE', 'pyproject.toml', 'agent', 'hermes_agent', 'hermes_cli', 'hermes_platform', 'gateway', 'cron',
    'tools', 'tui_gateway', 'acp_adapter', 'plugins', 'providers', 'persistence', 'pm', 'utils', 'skills', 'session_rules',
    'locales', 'optional-mcps', 'optional-skills', 'plugin-catalog')
$wanted += @($tracked | Where-Object { $_ -match '\.py$' -and $_ -notmatch '_scratch|^setup\.py$' })
$inputs = @($wanted | Where-Object { $_ -in $tracked })
$archive = Join-Path $staging 'hermes-source.tar'
& git -C $HermesSource archive --format=tar "--output=$archive" HEAD -- @inputs
if ($LASTEXITCODE -ne 0) { throw 'Unable to archive Hermes source.' }
& tar -xf $archive -C $source
if ($LASTEXITCODE -ne 0) { throw 'Unable to extract Hermes source.' }
$revision = & git -C $HermesSource rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Unable to read Hermes source revision.' }
$revision | Set-Content -LiteralPath (Join-Path $runtime 'SOURCE-REVISION.txt') -Encoding ascii
$launcher = Join-Path $repo 'tools/scripts/mash-hermes'
foreach ($file in 'config.yaml.template', 'README.txt', 'mash_bundle_bootstrap.py') {
    Copy-Item -LiteralPath (Join-Path $launcher $file) -Destination $runtime
}
Copy-Item -LiteralPath (Join-Path $launcher 'README.txt') -Destination (Join-Path $payload 'README.txt') -Force
$launcherOutput = Join-Path $staging 'launcher'
& dotnet publish (Join-Path $launcher 'launcher/Mash.Hermes.Launcher.csproj') -c Release -r win-x64 --self-contained true -p:DebugType=None -warnaserror -o $launcherOutput --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Bundle launcher publish failed with exit code $LASTEXITCODE." }
Get-ChildItem -LiteralPath $launcherOutput -File -Filter 'Mash.Hermes.Launcher.*' | Copy-Item -Destination $payload
$oldHermesHome = $env:HERMES_HOME
try {
    $env:HERMES_HOME = Join-Path $staging 'import-check-state'
    $importCheck = @'
import struct
import subprocess
import sys

from tools.environments.local import build_subprocess_env

assert struct.calcsize("P") == 8
subprocess.run(
    [sys.executable, "-I", "-B", "-c", "import hermes_cli.main; import hermes_mash.patrol_worker; import mcp"],
    env=build_subprocess_env(strip_launch_profile=True),
    check=True,
)
'@
    & (Join-Path $python 'python.exe') -I -B -c $importCheck
    if ($LASTEXITCODE -ne 0) { throw 'The staged Hermes Python runtime failed its Cron child import check.' }
}
finally {
    $env:HERMES_HOME = $oldHermesHome
}
Write-MashZip -Payload $payload -OutputDirectory $output -Name 'Mash-Hermes-Bundle-win-x64.zip'
