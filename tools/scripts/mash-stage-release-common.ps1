# Shared Windows x64 Mash Stage release helpers.
. (Join-Path $PSScriptRoot 'release-common.ps1')

function New-MashReleaseDirectory {
    param([string]$Repository, [string]$OutputDirectory)
    $root = [IO.Path]::GetFullPath((Join-Path $Repository 'artifacts'))
    $path = [IO.Path]::GetFullPath($OutputDirectory, $Repository)
    if (!$path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Choose an ignored output directory inside this worktree artifacts directory.'
    }
    for ($parent = $path; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
        if ((Test-Path -LiteralPath $parent) -and
            ((Get-Item -LiteralPath $parent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Release output must not cross a reparse point.'
        }
    }
    & git -C $Repository check-ignore --quiet -- (Join-Path $path 'release-probe.zip')
    if ($LASTEXITCODE -ne 0) { throw 'Release output is not Git-ignored.' }
    $staging = Join-Path $path ('.stage-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($staging)
    return $staging
}

function Copy-MashTree {
    param([string]$Source, [string]$Destination, [string[]]$Options = @())
    $sourceRoot = Get-Item -LiteralPath $Source -Force
    if (!$sourceRoot.PSIsContainer -or ($sourceRoot.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Source must be a regular directory.'
    }
    & robocopy $sourceRoot.FullName $Destination /E /XJ /XJD /XJF /R:1 /W:1 /NFL /NDL /NJH /NJS /NP @Options | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copy failed with Robocopy exit code $LASTEXITCODE." }
}

function Assert-MashPayload {
    param([string]$Root, [switch]$AllowDefaultMashPack)
    foreach ($required in 'FgoPet.App.exe','FgoPet.App.dll','hostfxr.dll','Live2D/index.html','Live2D/runtime-info.json',
        'Stage/Web/chat-envelope-r4/index.html','adapters/README.md') {
        if (!(Test-Path -LiteralPath (Join-Path $Root $required) -PathType Leaf)) { throw "Missing payload file: $required" }
    }
    foreach ($item in (Get-ChildItem -LiteralPath $Root -Force -Recurse)) {
        $path = Get-FgoPetRelativePosixPath -Root $Root -Path $item.FullName
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $path -match '(^|/)(\.git|\.env(?:\..*)?|mash-data|tts-cache|\.pytest_cache|__pycache__|stage-endpoint\.json|relationship-profile\.v1\.json|(?:letters|journal)-mirror\.json)(/|$)' -or
            $path -match '^profile(?:/|$)' -or
            (!$item.PSIsContainer -and $path -match '\.(?:fgopetpack|sqlite3?|db3?|pdb|log|pyc|pfx|key)$' -and
                !($AllowDefaultMashPack -and $path -ceq 'role-packs/default-mash.fgopetpack'))) {
            throw "Disallowed payload path: $path"
        }
    }
}

function Write-MashZip {
    param([string]$Payload, [string]$OutputDirectory, [string]$Name, [switch]$AllowDefaultMashPack)
    Assert-MashPayload -Root $Payload -AllowDefaultMashPack:$AllowDefaultMashPack
    $target = Join-Path $OutputDirectory $Name
    $pending = Join-Path (Split-Path $Payload -Parent) $Name
    & tar.exe -a -cf $pending -C $Payload .
    if ($LASTEXITCODE -ne 0) { throw "ZIP creation failed with exit code $LASTEXITCODE." }
    $zip = [IO.Compression.ZipFile]::OpenRead($pending)
    try {
        if ($zip.Entries.Count -eq 0) { throw 'ZIP is empty.' }
        foreach ($entry in $zip.Entries) {
            $relative = $entry.FullName -replace '^\./', ''
            if ($relative -match '(^|/)(\.git|\.env(?:\..*)?|mash-data|tts-cache|\.pytest_cache|__pycache__|stage-endpoint\.json|relationship-profile\.v1\.json|(?:letters|journal)-mirror\.json)(/|$)' -or
                $relative -match '^profile(?:/|$)' -or
                ($relative -match '\.(?:fgopetpack|sqlite3?|db3?|pdb|log|pyc|pfx|key)$' -and
                    !($AllowDefaultMashPack -and $relative -ceq 'role-packs/default-mash.fgopetpack'))) {
                throw "Disallowed archive entry: $relative"
            }
        }
    }
    finally { $zip.Dispose() }
    [IO.File]::Move($pending, $target, $true)
    $hashLines = foreach ($file in (Get-ChildItem -LiteralPath $OutputDirectory -File -Filter 'Mash-*.zip' | Sort-Object Name)) {
        "$((Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant())  $($file.Name)"
    }
    $sum = Join-Path (Split-Path $Payload -Parent) 'SHA256SUMS.txt'
    [IO.File]::WriteAllLines($sum, [string[]]$hashLines, [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($sum, (Join-Path $OutputDirectory 'SHA256SUMS.txt'), $true)
    Write-Output $target
}
