param([Parameter(Mandatory)][string]$LeaseReport,[Parameter(Mandatory)][string]$ReportPath)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $ReportPath){throw 'New observation path required.'}
$lease=Get-Content -LiteralPath $LeaseReport -Raw|ConvertFrom-Json
$fenceProcess=Get-Process -Id $lease.ProcessId -ErrorAction Stop
$leaseAlive=$fenceProcess.StartTime.ToUniversalTime().Ticks-eq[long]$lease.ProcessStartedUtcTicks
$unexpired=[DateTimeOffset]::UtcNow-lt([DateTimeOffset]::Parse($lease.LeaseAcquiredAtUtc).AddMinutes($lease.MaximumMinutes))
$wslOutput=((& wsl.exe --list --verbose 2>&1|Out-String)-replace"`0",'').Trim()
if($LASTEXITCODE-ne0){throw 'Could not observe the original WSL state.'}
$originalStopped=$wslOutput-match'(?m)^\s*\*?\s*docker-desktop\s+Stopped\s+2\s*$'
$all=Get-CimInstance Win32_Process
$docker=@($all|Where-Object{$_.Name-match'^(Docker Desktop|com\.docker\.backend|dockerd)\.exe$'}|ForEach-Object{[ordered]@{name=$_.Name;processId=$_.ProcessId;startedAtUtc=$_.CreationDate.ToUniversalTime().ToString('O')}})
$writers=@($all|Where-Object{
 $_.Name-match'^TomasAI\.IFM\.(Application\.Backtesting\.(Host|RunHost|RunHostV2|Worker|Launcher)|Application\.Api\.Server)\.exe$'-or
 ($_.Name-eq'dotnet.exe'-and$_.CommandLine-match'(TomasAI\.IFM\.Application\.(Backtesting\.(Host|RunHost|RunHostV2|Worker|Launcher)|Api\.Server)\.dll|CaseControl\.Host\.dll\s+serve)')
}|ForEach-Object{[ordered]@{name=$_.Name;processId=$_.ProcessId;startedAtUtc=$_.CreationDate.ToUniversalTime().ToString('O')}})
$pipeExists=Test-Path -LiteralPath '\\.\pipe\dockerDesktopLinuxEngine'
$record=[ordered]@{schema='IFM.Backtesting.LegacySourceWriterObservation.v1';observedAtUtc=[DateTimeOffset]::UtcNow;originalDockerDesktopStopped=[bool]$originalStopped;wslInventory=$wslOutput;dockerProcesses=$docker;ifmSourceWriters=$writers;dockerLinuxEnginePipePresent=$pipeExists;readFenceProcessId=$lease.ProcessId;readFenceProcessStartedUtcTicks=[string]$lease.ProcessStartedUtcTicks;readFenceLeaseAlive=$leaseAlive;readFenceLeaseUnexpired=$unexpired;originalSourceEngineStopped=($originalStopped-and$docker.Count-eq0-and-not$pipeExists);writerProcessesAbsent=($writers.Count-eq0);originalDataModified=$false}
if(-not$leaseAlive-or-not$unexpired-or-not$record.originalSourceEngineStopped-or-not$record.writerProcessesAbsent){throw 'A live read-only lease and stopped original engine/writers are required.'}
$absolute=[IO.Path]::GetFullPath($ReportPath);[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($absolute))|Out-Null
$bytes=[Text.Encoding]::UTF8.GetBytes(($record|ConvertTo-Json -Depth 8));$stream=[IO.FileStream]::new($absolute,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
try{$stream.Write($bytes);$stream.Flush($true)}finally{$stream.Dispose()}
Write-Output 'Observed original engine and IFM writers stopped under a live read-only source lease.'
