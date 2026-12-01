Mash Hermes Bundle for Windows x64
Double-click Mash.Hermes.Launcher.exe. FgoPet.App.exe launches Stage by itself.
The managed launcher starts the packaged Hermes Gateway and Stage adapter.
Set up a model before using live replies. From PowerShell at the extracted ZIP root:

$env:HERMES_HOME = Join-Path $env:LOCALAPPDATA 'FgoPet/hermes'
$env:PYTHONPATH = "$(Get-Location)/runtime/hermes/agent;$(Get-Location)/adapters/hermes-mash/src"
$env:PYTHONNOUSERSITE = '1'
& '.\runtime\hermes\python\python.exe' -m hermes_cli.main setup

The launcher owns an internal IPv4 loopback Gateway and supplies an ephemeral local
credential for the bundled Gateway.
History and settings live in the user state root. Keep them when replacing the
program directory. Role packs are installed separately through Stage Settings.
