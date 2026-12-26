param([Parameter(Mandatory)][string]$BatchManifest,[Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$BatchManifestSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Pin($path){$p=[IO.Path]::GetFullPath($path,$repo);[ordered]@{Path=$p;Bytes=(Get-Item -LiteralPath $p).Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function NoLinks($path){for($p=[IO.Path]::GetFullPath($path);$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p)-and((Get-Item -LiteralPath $p -Force).Attributes-band [IO.FileAttributes]::ReparsePoint)){throw 'SP10.BATCH.LINK'}}}
function Verify($pin,[long]$maximum){if(-not $pin-or $pin.Bytes-lt 1-or $pin.Bytes-gt $maximum-or $pin.Sha256-cnotmatch '^[0-9a-f]{64}$'){throw 'SP10.BATCH.PIN_SHAPE'};NoLinks $pin.Path;$actual=Pin $pin.Path;if($actual.Bytes-ne $pin.Bytes-or $actual.Sha256-cne $pin.Sha256){throw 'SP10.BATCH.PIN_CHANGED'}}
$manifestPin=Pin $BatchManifest;if($manifestPin.Bytes-gt 1048576-or $manifestPin.Sha256-cne $BatchManifestSha256){throw 'SP10.BATCH.MANIFEST_PIN'};NoLinks $manifestPin.Path
$m=Get-Content -LiteralPath $manifestPin.Path -Raw|ConvertFrom-Json
if($m.Schema-cne 'IFM.SP10.PrivateSnapshotBatch.v1'-or @($m.Cases).Count-lt 1-or @($m.Cases).Count-gt 32-or $m.MaximumControllerPhysicalSeconds-lt 1-or $m.MaximumControllerPhysicalSeconds-gt 86400-or $m.MaximumLogBytes-lt 1-or $m.MaximumLogBytes-gt 16777216){throw 'SP10.BATCH.FINITE_RECIPE'}
Verify $m.ControllerExecutable 1048576
$versionedRoot=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/sp11a'))+[IO.Path]::DirectorySeparatorChar
if(-not $m.ControllerExecutable.Path.StartsWith($versionedRoot,[StringComparison]::OrdinalIgnoreCase)-or [IO.Path]::GetFileName($m.ControllerExecutable.Path)-cne 'SnapshotControllerProbe.exe'){throw 'SP10.BATCH.VERSIONED_CONTROLLER'}
$ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if($m.MaximumBatchDiskBytes-lt 1-or $m.MaximumBatchOriginalBytes-lt 1-or $m.MaximumBatchOriginalBytes-gt $m.MaximumBatchDiskBytes){throw 'SP10.BATCH.RETENTION_RECIPE'}
$nextOriginalReserve=0L;$freeReserve=0L
foreach($case in $m.Cases){
 if($case.CaseId-cnotmatch '^[A-Za-z0-9._-]{1,80}$'-or -not $ids.Add($case.CaseId)){throw 'SP10.BATCH.CASE_ID'}
 Verify $case.Admission 1048576;Verify $case.CaseFile 33554432;Verify $case.ClockFile 1048576
 $bundle=Split-Path -Parent $case.CaseFile.Path
 if([IO.Path]::GetFileName($case.CaseFile.Path)-cne 'case.json'-or [IO.Path]::GetFileName($case.ClockFile.Path)-cne 'clock.json'-or (Split-Path -Parent $case.ClockFile.Path)-cne $bundle){throw 'SP10.BATCH.CASE_LAYOUT'}
 $gate=Get-Content -LiteralPath $case.Admission.Path -Raw|ConvertFrom-Json
 if($gate.Schema-cne 'IFM.SP11a.BootstrapAdmission.v2'-or $gate.BootstrapQualified-ne $true-or $gate.FinancialExecutionPermitted-ne $false){throw 'SP10.BATCH.ADMISSION_V2'}
 foreach($name in @('ControllerManifest','WorkerManifest','Profile','EffectPolicy','AdministrativeResources','SupervisionQualification','ControlQualification','SharedSourceQualification','ControllerEvidencePolicy')){Verify $gate.$name 16777216}
 $declaredCase=Get-Content -LiteralPath $case.CaseFile.Path -Raw|ConvertFrom-Json -Depth 128
 $declaredProfile=Get-Content -LiteralPath $gate.Profile.Path -Raw|ConvertFrom-Json -Depth 32
 if($declaredCase.profile -cnotin @('SnapshotDecision','StatefulSnapshotSequence','SnapshotWorkflowResearchComparison') -or $declaredProfile.profile -cne $declaredCase.profile -or $declaredProfile.profileId -cne ($declaredCase.profile+'.Runtime.v1')){throw 'SP10.BATCH.CASE_PROFILE_MISMATCH'}
 $resource=Get-Content -LiteralPath $gate.AdministrativeResources.Path -Raw|ConvertFrom-Json
 $policy=Get-Content -LiteralPath $gate.ControllerEvidencePolicy.Path -Raw|ConvertFrom-Json
 if($policy.Schema-cne 'IFM.ControllerEvidencePolicy.v1'-or $policy.AdministrativeResourcesSha256-cne $gate.AdministrativeResources.Sha256-or $m.MaximumBatchDiskBytes-gt $resource.limits.diskBytes-or $m.MaximumBatchOriginalBytes-gt $resource.limits.originalRetentionBytes){throw 'SP10.BATCH.RETENTION_RESOURCE_IDENTITY'}
 $nextOriginalReserve=[Math]::Max($nextOriginalReserve,[long]$policy.MaximumOriginalAggregateBytes);$freeReserve=[Math]::Max($freeReserve,[long]$resource.limits.freeSpaceReserveBytes)
 $controller=Get-Content -LiteralPath $gate.ControllerManifest.Path -Raw|ConvertFrom-Json
 if(-not @($controller.Files|Where-Object {$_.Path-ceq $m.ControllerExecutable.Path-and $_.Sha256-ceq $m.ControllerExecutable.Sha256-and $_.Bytes-eq $m.ControllerExecutable.Bytes})){throw 'SP10.BATCH.CONTROLLER_ADMISSION_IDENTITY'}
 $roster=Join-Path $bundle 'source-artifacts.json'
 if(Test-Path -LiteralPath $roster){Verify $case.SourceArtifactRoster 1048576;if($case.SourceArtifactRoster.Path-cne $roster){throw 'SP10.BATCH.SOURCE_ROSTER'};$sources=@(Get-Content -LiteralPath $roster -Raw|ConvertFrom-Json);if($sources.Count-gt 128){throw 'SP10.BATCH.SOURCE_COUNT'};$total=0;foreach($source in $sources){Verify $source 1048576;$total+=$source.Bytes;if($total-gt 33554432){throw 'SP10.BATCH.SOURCE_BYTES'};if(-not $source.Path.StartsWith($bundle+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SP10.BATCH.SOURCE_SCOPE'}}}elseif($case.SourceArtifactRoster){throw 'SP10.BATCH.UNEXPECTED_ROSTER'}
}
if($ValidateOnly){[ordered]@{Schema='IFM.SP10.PrivateSnapshotBatchValidation.v1';Manifest=$manifestPin;Cases=$m.Cases.Count;InfrastructureStarted=$false;StrategyInvoked=$false}|ConvertTo-Json -Depth 6;return}
function ObserveBatchDisk($path,[bool]$reserveNext){
 $watch=[Diagnostics.Stopwatch]::StartNew();$pending=[Collections.Generic.Queue[object]]::new();$pending.Enqueue(@($path,0));$bytes=0L;$count=0
 while($pending.Count){$item=$pending.Dequeue();if($item[1]-gt 64){throw 'SP10.BATCH.DISK_DEPTH'};foreach($entry in [IO.Directory]::EnumerateFileSystemEntries($item[0])){if(++$count-gt 200000-or $watch.Elapsed.TotalSeconds-gt 30){throw 'SP10.BATCH.DISK_SCAN_BOUND'};$attributes=[IO.File]::GetAttributes($entry);if($attributes-band [IO.FileAttributes]::ReparsePoint){throw 'SP10.BATCH.DISK_LINK'};if($attributes-band [IO.FileAttributes]::Directory){$pending.Enqueue(@($entry,($item[1]+1)))}else{$bytes+=(Get-Item -LiteralPath $entry).Length;if($bytes-gt $m.MaximumBatchDiskBytes-or $bytes-gt $m.MaximumBatchOriginalBytes){throw 'SP10.BATCH.DISK_RETENTION_BOUND'}}}}
 $reserve=if($reserveNext){$nextOriginalReserve}else{0L};if($bytes+$reserve-gt $m.MaximumBatchDiskBytes-or $bytes+$reserve-gt $m.MaximumBatchOriginalBytes){throw 'SP10.BATCH.NEXT_ORIGINAL_RESERVE'}
 $drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($path));if($drive.AvailableFreeSpace-$freeReserve-lt $reserve){throw 'SP10.BATCH.FREE_SPACE_RESERVE'}
 return [ordered]@{Bytes=$bytes;FilesAndDirectories=$count;PhysicalTicks=$watch.ElapsedTicks;ConservativeAllComponentBytesCountedAsOriginals=$true;NextOriginalReserveBytes=$reserve}
}
Add-Type -Path (Join-Path $PSScriptRoot SnapshotBatchProcess.cs)
$componentRoot=Join-Path $repo ('.artifacts/w04/private/components/sp10-batch-'+[Guid]::NewGuid().ToString('N'))
$owner=Join-Path $componentRoot postgres-owner.json;$results=[Collections.Generic.List[object]]::new();$startUtc=[DateTime]::UtcNow;$stopOk=$false;$batchFailure=$null
try{
 & (Join-Path $PSScriptRoot Invoke-W04PrivatePostgres.ps1) -Action Start -ComponentRoot $componentRoot|Out-Null
 foreach($case in $m.Cases){
  $beforeDisk=ObserveBatchDisk $componentRoot $true
  Verify $m.ControllerExecutable 1048576;Verify $case.Admission 1048576;Verify $case.CaseFile 33554432;Verify $case.ClockFile 1048576
  if($case.SourceArtifactRoster){Verify $case.SourceArtifactRoster 1048576;foreach($source in @(Get-Content -LiteralPath $case.SourceArtifactRoster.Path -Raw|ConvertFrom-Json)){Verify $source 1048576}}
  $prefix='{0:D2}-{1}-{2}'-f ($results.Count+1),$case.CaseId,[Guid]::NewGuid().ToString('N');$evidence=Join-Path $componentRoot ($prefix+'-execution.json');$stdout=Join-Path $componentRoot ($prefix+'-stdout.log');$stderr=Join-Path $componentRoot ($prefix+'-stderr.log');$clock=[Diagnostics.Stopwatch]::StartNew();$exit=$null;$failure=$null
  try{$exit=[Ifm.SnapshotBatch.BoundedControllerProcess]::Run($m.ControllerExecutable.Path,@('--run',$case.Admission.Path,$owner,(Split-Path -Parent $case.CaseFile.Path),$evidence),$stdout,$stderr,$m.MaximumControllerPhysicalSeconds,$m.MaximumLogBytes)}catch{$failure=$_.Exception.GetType().FullName+': '+$_.Exception.Message}
  finally{$clock.Stop();$receipt=[ordered]@{Schema='IFM.SP10.PrivateSnapshotBatchAttempt.v1';CaseId=$case.CaseId;Input=$case;ExitCode=$exit;TechnicalFailure=$failure;ExecutionEvidence=$evidence;Stdout=$stdout;Stderr=$stderr;PhysicalTicks=$clock.ElapsedTicks;PhysicalFrequency=[Diagnostics.Stopwatch]::Frequency;BeforeDisk=$beforeDisk;DecisionAcceptanceQualified=$false;FinancialLifecycleRun=$false};$results.Add($receipt);$receipt|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $componentRoot ($prefix+'-invocation.json'))}
  $afterDisk=ObserveBatchDisk $componentRoot $false
  $afterDisk|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $componentRoot ($prefix+'-disk.json'))
  if($null-ne $failure-or $exit-ne 0){throw 'SP10.BATCH.STOPPED_ON_FIRST_FAILURE'}
 }
}catch{$batchFailure=$_.Exception.GetType().FullName+': '+$_.Exception.Message}
finally{
 try{
 if(Test-Path -LiteralPath $owner){& (Join-Path $PSScriptRoot Invoke-W04PrivatePostgres.ps1) -Action Stop -ComponentRoot $componentRoot|Out-Null;$stopOk=$true}
 elseif(Test-Path -LiteralPath (Join-Path $componentRoot postgres/data/postmaster.pid)){
  $serverId=[int](Get-Content -LiteralPath (Join-Path $componentRoot postgres/data/postmaster.pid) -TotalCount 1);$server=Get-Process -Id $serverId -ErrorAction Stop;$tools=Join-Path $repo '.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin'
  if($server.Path-ne (Join-Path $tools postgres.exe)-or $server.StartTime.ToUniversalTime()-lt $startUtc){throw 'SP10.BATCH.INITIALIZATION_OWNER_MISMATCH'}
  & (Join-Path $tools pg_ctl.exe) -D (Join-Path $componentRoot postgres/data) -m fast -w stop *> (Join-Path $componentRoot initialization-stop.log)
  if($LASTEXITCODE-ne 0){throw 'SP10.BATCH.INITIALIZATION_JOIN_FAILED'};$stopOk=$true
 }
 }catch{$batchFailure=($batchFailure+'; Cleanup: '+$_.Exception.GetType().FullName+': '+$_.Exception.Message).TrimStart('; ')}
 finally{
 if(Test-Path -LiteralPath $componentRoot){[ordered]@{Schema='IFM.SP10.PrivateSnapshotBatchInvocation.v1';Manifest=$manifestPin;StartedUtc=$startUtc;ComponentRoot=$componentRoot;Attempts=$results.ToArray();TechnicalFailure=$batchFailure;OwnedInfrastructureStopCompleted=$stopOk;OriginalClusterUsed=$false;DevelopmentStarted=$false;FinancialLifecycleRun=$false;DecisionAcceptanceQualified=$false}|ConvertTo-Json -Depth 16|Set-Content -LiteralPath (Join-Path $componentRoot batch-invocation.json)}
 }
}
[ordered]@{ComponentRoot=$componentRoot;AttemptCount=$results.Count;Failure=$batchFailure;OwnedInfrastructureStopCompleted=$stopOk}|ConvertTo-Json
if($batchFailure){exit 1}
