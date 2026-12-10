#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$OutputDirectory = 'artifacts/releases/wp4',
    [string]$Live2DRuntime
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'mash-stage-release-common.ps1')
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = [IO.Path]::GetFullPath($OutputDirectory, $repo)
$staging = New-MashReleaseDirectory -Repository $repo -OutputDirectory $output
$published = Join-Path $staging 'publish'
$payload = Join-Path $staging 'payload'
$runtime = Resolve-FgoPetLive2DRuntime -RepoRoot $repo -Explicit $Live2DRuntime
$publishArgs = @('publish', (Join-Path $repo 'src/FgoPet.App/FgoPet.App.csproj'), '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'true', '-p:DebugType=None', '-warnaserror', "-p:FgoPetLive2DRuntime=$runtime", '-o', $published, '--nologo')
& dotnet @publishArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Stage publish failed with exit code $LASTEXITCODE." }

Copy-MashTree $published $payload @('/XF', '*.pdb')
Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $payload
$adapters = Join-Path $payload 'adapters'
[void][IO.Directory]::CreateDirectory($adapters)
Copy-Item -LiteralPath (Join-Path $repo 'adapters/README.md') -Destination $adapters
Copy-MashTree (Join-Path $repo 'adapters/schemas') (Join-Path $adapters 'schemas')
Copy-MashTree (Join-Path $repo 'adapters/templates') (Join-Path $adapters 'templates') @('/XD', 'node_modules', '__pycache__', '.pytest_cache', '.venv', '/XF', '.gitignore', '*.pyc')
Copy-MashTree (Join-Path $repo 'adapters/dsh-mash') (Join-Path $adapters 'dsh-mash') @('/XD', 'node_modules', 'tests', 'dist', '/XF', '.gitignore', '*.tsbuildinfo')
Copy-MashTree (Join-Path $repo 'adapters/hermes-mash') (Join-Path $adapters 'hermes-mash') @('/XD', 'tests', '__pycache__', '.pytest_cache', '.venv', '/XF', '*.pyc')
@'
Mash Stage for Windows x64
Launch FgoPet.App.exe. Install WebView2 Evergreen Runtime if Windows does not have it.
Role packs are separately distributed. Import them through the Settings Folio.
Focus, Todo, the relationship profile and previously synced mirrors are available offline.
See adapters/README.md for connecting Hermes, DeepSeek Harness or a community adapter.
Extract upgrades into a fresh folder. Stage data lives outside this ZIP under the user state root.
'@ | Set-Content -LiteralPath (Join-Path $payload 'README.txt') -Encoding utf8
Write-MashZip -Payload $payload -OutputDirectory $output -Name 'Mash-Stage-Standalone-win-x64.zip'
