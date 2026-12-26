param([Parameter(Mandatory)][string]$EvidencePath)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$target = [IO.Path]::GetFullPath($EvidencePath, $repoRoot)
$allowed = [IO.Path]::GetFullPath((Join-Path $repoRoot '.artifacts/w04/evidence')) + [IO.Path]::DirectorySeparatorChar
if (-not $target.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $target)) { throw 'New owned W04 evidence path required' }
$wsl = ((& wsl.exe --list --verbose) -join "`n").Replace([string][char]0, '').Trim()
if ($LASTEXITCODE -ne 0) { throw 'WSL inventory failed' }
$processes = @(Get-CimInstance Win32_Process | Where-Object {
    $_.Name -match 'IFM|market.data|postgres|nats-server|scylla|docker' -or
    ($_.Name -eq 'dotnet.exe' -and $_.CommandLine -match 'TomasAI.IFM.Application.(Api.Server|Backtesting.RunHost)')
} | Select-Object ProcessId,Name,ExecutablePath)
$ports = @(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -in @(15432,14222,19042,17437,27438) } | Select-Object LocalAddress,LocalPort,OwningProcess)
$vhd = Get-Item -LiteralPath 'D:/Docker/wsl/data/disk/docker_data.vhdx'
$report = [ordered]@{
    Schema='IFM.Backtesting.W04StoppedEnvironmentObservation.v1'
    CapturedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')
    WslInventory=$wsl
    AllKnownWslDistributionsStopped=($wsl -notmatch 'Running' -and @($wsl -split "`n" | Where-Object { $_ -match 'Stopped' }).Count -eq 3)
    ApplicationAndDatabaseProcesses=$processes
    AuditAndHarnessPortListeners=$ports
    OriginalVhdxLength=$vhd.Length
    OriginalVhdxLastWriteUtc=$vhd.LastWriteTimeUtc.ToString('O')
    OriginalVhdxMetadataUnchanged=($vhd.Length -eq 836790910976 -and $vhd.LastWriteTimeUtc.Ticks -eq [DateTimeOffset]::Parse('2026-12-17T07:22:09.2824061Z').UtcTicks)
    NormalDevelopmentStarted=$false
    FullLifecycleStarted=$false
    ObservationLimits='Current process/port and WSL snapshot; not historical financial writer-join proof or future admission authorization.'
}
$report.PreservedStoppedEnvironment = $report.AllKnownWslDistributionsStopped -and $processes.Count -eq 0 -and $ports.Count -eq 0 -and $report.OriginalVhdxMetadataUnchanged
$bytes = [Text.UTF8Encoding]::new($false).GetBytes(($report | ConvertTo-Json -Depth 8) + "`n")
$file = [IO.File]::Open($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try { $file.Write($bytes); $file.Flush($true) } finally { $file.Dispose() }
$report | ConvertTo-Json -Depth 8
if (-not $report.PreservedStoppedEnvironment) { exit 1 }
