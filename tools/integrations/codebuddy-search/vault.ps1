[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$PlatformDirectory)

$ErrorActionPreference = 'Stop'
$mutex = $null
$locked = $false
try {
    [Reflection.Assembly]::LoadFrom((Join-Path $PlatformDirectory 'FgoPet.Platform.Contracts.dll')) | Out-Null
    [Reflection.Assembly]::LoadFrom((Join-Path $PlatformDirectory 'FgoPet.Platform.Windows.dll')) | Out-Null
    $store = [FgoPet.Infrastructure.Secrets.WindowsCredentialStore]::new()
    $inputValue = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $target = 'fgo-pet/search/codebuddy/account'
    $userId = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $mutex = [Threading.Mutex]::new($false, "Local\FgoPet.CodeBuddySearch.Account.$userId")
    try { $locked = $mutex.WaitOne(15000) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Credential store is busy' }
    $head = $store.ReadAsync($target, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
    $manifest = $null
    if ($head) {
        $manifest = $head | ConvertFrom-Json
        if ($manifest.schemaVersion -ne 1 -or $manifest.generation -notmatch '^[a-f0-9]{32}$' -or
            $manifest.chunks -lt 1 -or $manifest.chunks -gt 40) { throw 'Invalid credential manifest' }
    }
    switch ($inputValue.operation) {
        'read' {
            if ($null -eq $manifest) { [Console]::Out.Write('null') }
            else {
                $secret = [Text.StringBuilder]::new()
                for ($index = 0; $index -lt $manifest.chunks; $index++) {
                    $chunk = $store.ReadAsync("$target/$($manifest.generation)/$index", [Threading.CancellationToken]::None).GetAwaiter().GetResult()
                    if ($null -eq $chunk) { throw 'Credential chunk is missing' }
                    [void]$secret.Append($chunk)
                }
                [Console]::Out.Write($secret.ToString())
            }
        }
        'save' {
            $secret = $inputValue.credential | ConvertTo-Json -Compress -Depth 4
            if ($secret.Length -gt 32768) { throw 'Credential is too large' }
            $generation = [guid]::NewGuid().ToString('N')
            $chunkCount = [int][Math]::Ceiling($secret.Length / 1000.0)
            $written = 0
            try {
                for ($index = 0; $index -lt $chunkCount; $index++) {
                    $chunk = $secret.Substring($index * 1000, [Math]::Min(1000, $secret.Length - $index * 1000))
                    $null = $store.SaveAsync("$target/$generation/$index", $chunk, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
                    $written++
                }
                $nextHead = @{ schemaVersion = 1; generation = $generation; chunks = $chunkCount } | ConvertTo-Json -Compress
                $null = $store.SaveAsync($target, $nextHead, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
            }
            catch {
                for ($index = 0; $index -lt $written; $index++) {
                    $null = $store.DeleteAsync("$target/$generation/$index", [Threading.CancellationToken]::None).GetAwaiter().GetResult()
                }
                throw
            }
            if ($null -ne $manifest) {
                for ($index = 0; $index -lt $manifest.chunks; $index++) {
                    $null = $store.DeleteAsync("$target/$($manifest.generation)/$index", [Threading.CancellationToken]::None).GetAwaiter().GetResult()
                }
            }
            [Console]::Out.Write('true')
        }
        'open' {
            $url = [Uri]$inputValue.url
            if ($url.Scheme -ne 'https' -or $url.Host -notin @('www.codebuddy.cn', 'copilot.tencent.com')) { throw 'Invalid login destination' }
            Start-Process -FilePath $url.AbsoluteUri
            [Console]::Out.Write('true')
        }
        default { throw 'Invalid credential operation' }
    }
}
catch {
    [Console]::Error.Write('WEB_SEARCH_CREDENTIAL_STORE_FAILED')
    exit 1
}
finally {
    if ($locked) { $mutex.ReleaseMutex() }
    if ($null -ne $mutex) { $mutex.Dispose() }
}
