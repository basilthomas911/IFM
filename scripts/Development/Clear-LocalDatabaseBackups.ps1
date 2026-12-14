[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 cannot reliably enumerate/remove backup object keys
# beyond MAX_PATH. Re-enter with the existing modern host before filesystem work.
# Preserve dry-run semantics across the native process boundary.
if ($PSVersionTable.PSVersion.Major -lt 7) {
    $modernHosts = @(
        (Join-Path $env:ProgramFiles 'PowerShell\7\pwsh.exe'),
        (Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe')
    )
    $onPath = Get-Command pwsh.exe -ErrorAction SilentlyContinue
    if ($onPath) { $modernHosts = @($onPath.Source) + $modernHosts }
    $modernHost = $modernHosts | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (!$modernHost) { throw 'PowerShell 7 is required for long backup paths. Install PowerShell 7 and rerun this script.' }
    $forward = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
    if ($WhatIfPreference) { $forward += '-WhatIf' }
    if ($PSBoundParameters.ContainsKey('Confirm') -and $PSBoundParameters['Confirm']) { $forward += '-Confirm' }
    Write-Host 'Using PowerShell 7 for long backup paths.'
    & $modernHost @forward
    exit $LASTEXITCODE
}
$backupRoot = 'E:\IFM\DatabaseBackup'
if ((Resolve-Path -LiteralPath $backupRoot).Path -cne $backupRoot -or
    ((Get-Item -LiteralPath $backupRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'The local backup root must be an ordinary directory at E:\IFM\DatabaseBackup.'
}

$containers = @(
    'ifm-database-backup-development-database-backup-host-1',
    'ifm-scylla-manager', 'ifm-scylla-backup-s3', 'ifm-scylla-manager-db'
)
foreach ($container in $containers) {
    $running = & docker inspect $container --format '{{.State.Running}}' 2>$null
    if ($LASTEXITCODE -ne 0) { throw "Cannot verify backup container: $container" }
    if ($running -eq 'true') { throw "Stop $container before deleting local backup data." }
}
$writers = @(Get-CimInstance Win32_Process | Where-Object {
    $_.Name -eq 'TomasAI.IFM.Api.DatabaseBackup.Host.exe' -or
    ($_.Name -eq 'dotnet.exe' -and $_.CommandLine -match 'TomasAI.IFM.Api.DatabaseBackup.Host')
})
if ($writers.Count) { throw 'A Windows backup host is still running.' }

# These are backup payloads and disposable restore workspaces, not source databases.
# Preserve secrets, tools, journals, AWS WAL staging and cutover configuration.
$paths = @(
    'E:\IFM\DatabaseBackup\native',
    'E:\IFM\DatabaseBackup\online-vault',
    'E:\IFM\DatabaseBackup\offline-media',
    'E:\IFM\DatabaseBackup\restore',
    'E:\IFM\DatabaseBackup\scylla-manager',
    'E:\IFM\DatabaseBackup\validation',
    'E:\IFM\DatabaseBackup\cutover-controller\5ef071d14d424424b80d71c2d8c32ac5',
    'E:\IFM\DatabaseBackup\cutover-controller\c9f77b5907af4883aec093b60130e2df'
)
$existing = @($paths | Where-Object { Test-Path -LiteralPath $_ })
# Validate every target before making the first deletion; never follow junctions.
foreach ($path in $existing) {
    $resolved = (Resolve-Path -LiteralPath $path).Path
    if ($resolved -cne $path -or
        !$resolved.StartsWith($backupRoot + '\', [StringComparison]::OrdinalIgnoreCase) -or
        ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected backup cleanup target: $path"
    }
    if (@(Get-ChildItem -LiteralPath $path -Force -Recurse -Attributes ReparsePoint).Count) {
        throw "Nested reparse point found in $path; refusing cleanup."
    }
}
$before = (Get-PSDrive E).Free
foreach ($path in $existing) {
    if ($PSCmdlet.ShouldProcess($path, 'Permanently delete local backup payload or restore workspace')) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
$after = (Get-PSDrive E).Free
[pscustomobject]@{
    ReclaimedGiB = [math]::Round(($after - $before) / 1GB, 2)
    FreeGiB = [math]::Round($after / 1GB, 2)
    RemainingTargetDirectories = @($paths | Where-Object { Test-Path -LiteralPath $_ }).Count
    Preserved = 'Credentials, tools, audit journals, AWS WAL staging and cutover configuration'
    AwsBackupVerified = $false
}
