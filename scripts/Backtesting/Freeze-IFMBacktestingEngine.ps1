[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$ExecutablePath,
    [Parameter(Mandatory=$true)][string]$ExpectedSha256,
    [string]$StateRoot = 'E:/IFM/Backtesting'
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if (-not [IO.Path]::IsPathRooted($ExecutablePath) -or -not [IO.Path]::IsPathRooted($StateRoot) -or $ExpectedSha256 -cnotmatch '^[0-9a-f]{64}$') { throw 'An absolute qualified executable path, state root and exact lowercase hash are required.' }
$repository=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd([IO.Path]::DirectorySeparatorChar)
$root=[IO.Path]::GetFullPath($StateRoot)
if ($root -eq $repository -or $root.StartsWith($repository+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Frozen engine artifacts must remain outside the repository.' }
$source=[IO.File]::Open($ExecutablePath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
$algorithm=[Security.Cryptography.SHA256]::Create()
$temporary=$null
try {
    $digest=([BitConverter]::ToString($algorithm.ComputeHash($source))).Replace('-','').ToLowerInvariant()
    if ($digest -cne $ExpectedSha256 -or $source.Length -le 0) { throw 'The executable differs from the qualified build.' }
    $directory=Join-Path (Join-Path $root 'engines') $digest
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $target=Join-Path $directory 'ifm-backtesting-market-data.exe'
    if (Test-Path -LiteralPath $target) {
        $existing=[IO.File]::Open($target,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try {
            if ($existing.Length -ne $source.Length -or ([BitConverter]::ToString($algorithm.ComputeHash($existing))).Replace('-','').ToLowerInvariant() -cne $digest) { throw 'A frozen engine artifact has changed; refusing to overwrite it.' }
        } finally { $existing.Dispose() }
    } else {
        $temporary=$target+'.'+[Guid]::NewGuid().ToString('N')+'.pending'
        $output=[IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try { $source.Position=0; $source.CopyTo($output); $output.Flush($true) } finally { $output.Dispose() }
        [IO.File]::Move($temporary,$target)
        $temporary=$null
    }
    [ordered]@{Path=$target;Bytes=$source.Length;Sha256=$digest} | ConvertTo-Json -Compress
} finally {
    $source.Dispose(); $algorithm.Dispose()
    if ($temporary -and (Test-Path -LiteralPath $temporary)) { Remove-Item -LiteralPath $temporary }
}
