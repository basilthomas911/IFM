param([Parameter(Mandatory)][string]$OwnerExecutable,[Parameter(Mandatory)][string]$ExecutableSha256,[Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
function Resolve-PresentationExitFailure([string]$PrimaryFailure,[int]$ActualExitCode){if($PrimaryFailure){return $PrimaryFailure};if($ActualExitCode-ne0){return 'PRESENTATION.WRAPPER.OWNER_NONZERO_EXIT:'+ $ActualExitCode};return $null}
function Request-PresentationOwnerStopAndJoin($Process,[string]$Root,[int]$MaximumMilliseconds){
 if($MaximumMilliseconds-lt1-or$MaximumMilliseconds-gt60000-or-not[IO.Path]::IsPathFullyQualified($Root)){throw 'PRESENTATION.WRAPPER.STOP_JOIN_BOUND'}
 if($Process.HasExited){return [pscustomobject]@{Joined=$true;StopRequested=$false}}
 $stop=Join-Path $Root 'normal-owner-stop.request'
 if(-not(Test-Path -LiteralPath $stop)){[IO.File]::WriteAllText($stop,'Root wrapper failure; close the same owned controller and its children')}
 $joined=$Process.WaitForExit($MaximumMilliseconds)
 return [pscustomobject]@{Joined=[bool]$joined;StopRequested=$true}
}
function Join-BoundedProbeConsoles($Captures,[int]$Milliseconds=10000){
 if(@($Captures).Count -eq 0){return [pscustomobject]@{Joined=$true;Evidence=@();Failure=$null}}
 $watch=[Diagnostics.Stopwatch]::StartNew();$tasks=[Threading.Tasks.Task[]]@($Captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks)
 try{$null=$all.Wait([int]($Milliseconds/2))}catch{}
 if(-not $all.IsCompleted){foreach($capture in $Captures){$capture.CancelAndCloseInput()};$left=[Math]::Max(0,$Milliseconds-$watch.ElapsedMilliseconds);try{$null=$all.Wait([int]$left)}catch{}}
 $rows=@();foreach($capture in $Captures){if($capture.Completion.IsCompletedSuccessfully){$rows+= $capture.Completion.GetAwaiter().GetResult()}}
 $failure=if(-not $all.IsCompleted){'ConsoleDrainJoinUncertain'}elseif(@($rows).Count -ne @($Captures).Count -or @($rows|Where-Object {-not $_.EofObserved -or $_.FailureCategory -or $_.Overflow}).Count){'ConsoleEvidenceIncomplete'}else{$null}
 return [pscustomobject]@{Joined=$all.IsCompleted;Evidence=$rows;Failure=$failure}
}

function Invoke-PresentationCleanupEvidence([string]$PrimaryFailure,[scriptblock]$Cleanup,[scriptblock]$Record,[bool]$PhysicallySafe=$true){
 $cleanupFailures=@()
 try{if(-not $PhysicallySafe){throw 'PRESENTATION.WRAPPER.UNJOINED_RESOURCES_RETAINED'};& $Cleanup}catch{$cleanupFailures+= $_.Exception.Message}
 finally{try{& $Record $PrimaryFailure $cleanupFailures}catch{$cleanupFailures+='EvidenceWriteFailed: '+$_.Exception.GetType().Name}}
 return [pscustomobject]@{PrimaryFailure=$PrimaryFailure;CleanupFailures=$cleanupFailures}
}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$image=[IO.Path]::GetFullPath($OwnerExecutable,$repo);$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
function Pinned($path,$sha){if(-not [IO.Path]::IsPathFullyQualified($path)){throw 'PRESENTATION.WRAPPER.ABSOLUTE_PIN_REQUIRED'};for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and((Get-Item -LiteralPath $part -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'PRESENTATION.WRAPPER.LINK_FORBIDDEN'}};if($sha-cnotmatch'^[0-9a-f]{64}$'-or(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()-cne$sha){throw 'PRESENTATION.WRAPPER.PIN'}}
Pinned $image $ExecutableSha256;Pinned $gatePath $AdmissionSha256
if(-not$image.StartsWith((Join-Path $repo '.artifacts/sp17')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'PRESENTATION.WRAPPER.OWNED_PACKAGE_REQUIRED'}
if((Get-Item -LiteralPath $gatePath).Length-gt1048576){throw 'PRESENTATION.WRAPPER.ADMISSION_BOUND'};$gate=Get-Content -LiteralPath $gatePath -Raw|ConvertFrom-Json
if($gate.Version-ne1-or$gate.Contract-cne'NormalPresentationStreamOwnerAdmission.v1'-or(-not$ValidateOnly-and$gate.RootAdmitted-ne$true)){throw 'PRESENTATION.WRAPPER.TRUE_REVIEWED_ADMISSION_REQUIRED'}
$initializer=[IO.Path]::GetFullPath($gate.PostgresInitializer.Path);Pinned $initializer $gate.PostgresInitializer.Sha256
if($initializer-cne(Join-Path $repo 'tools/backtesting/Invoke-W04PrivatePostgres.ps1')){throw 'PRESENTATION.WRAPPER.QUALIFIED_PG_INITIALIZER_REQUIRED'}
Pinned $gate.ComponentProfile.Path $gate.ComponentProfile.Sha256;$component=Get-Content -LiteralPath $gate.ComponentProfile.Path -Raw|ConvertFrom-Json
Pinned $component.SourceShapeProfile.Path $component.SourceShapeProfile.Sha256;$template=Get-Content -LiteralPath $component.SourceShapeProfile.Path -Raw|ConvertFrom-Json
Pinned $template.Resources.Path $template.Resources.Sha256;$resource=Get-Content -LiteralPath $template.Resources.Path -Raw|ConvertFrom-Json
if($component.Contract-cne'NormalPresentationComponent.v1'-or$gate.NormalEnvironment-cne'Backtesting'){throw 'PRESENTATION.WRAPPER.EXACT_PROFILE_REQUIRED'}
foreach($pin in @($component.Effects,$component.OriginalAcceptedArchive,$component.OriginalAcceptedArchiveVerification,$component.NativeExecutable,$component.NativeInput,$component.RecordedMetadata,$component.DefinitionBySymbol,$gate.SourceArtifact,$gate.AdministrativeResources)){Pinned $pin.Path $pin.Sha256}
$effects=Get-Content -LiteralPath $component.Effects.Path -Raw|ConvertFrom-Json
if($effects.Contract-cne'NormalPresentationRecordedStreamEffects.v1'-or$effects.StrategyEvaluation-ne$false-or$effects.FinancialCommit-ne$false-or$effects.NativeMarketData-ne$false-or$effects.DevelopmentResources-ne$false-or$effects.OwnedReadModelImport-ne$true-or$effects.ReadOnlyNormalQuery-ne$true-or$effects.OwnedNats-ne$true-or$effects.NativeReadOnlyUi-ne$true-or$effects.OwnedReferenceMetadataImport-ne$true-or$effects.OwnedProjectionStageRestore-ne$true){throw 'PRESENTATION.WRAPPER.READONLY_SCOPE_REQUIRED'}
$allPins=[Collections.Generic.List[object]]::new();foreach($pin in @($gate.ComponentProfile,$component.RecordedMetadata,$component.DefinitionBySymbol,$component.NativeInput,$component.NativeExecutable,$component.Effects,$component.OriginalAcceptedArchive,$component.OriginalAcceptedArchiveVerification)){ $allPins.Add($pin) };if($component.RecordedMetadata.Bytes-lt1-or$component.RecordedMetadata.Bytes-gt1048576-or$component.DefinitionBySymbol.Bytes-lt1-or$component.DefinitionBySymbol.Bytes-gt33554432){throw 'PRESENTATION.STREAM.METADATA_INPUT_BOUND'};$metadata=Get-Content -LiteralPath $component.RecordedMetadata.Path -Raw|ConvertFrom-Json;foreach($pin in @($metadata.ActualSnapshotSource,$metadata.DefinitionData,$metadata.DefinitionRawSource)){if($pin.Bytes-lt1-or$pin.Bytes-gt33554432){throw 'PRESENTATION.STREAM.EXTERNAL_INPUT_BOUND'};Pinned $pin.Path $pin.Sha256;$allPins.Add($pin)}
foreach($packagePin in @($gate.OwnerPackage,$gate.ChildPackage)){
 Pinned $packagePin.Path $packagePin.Sha256;$package=Get-Content -LiteralPath $packagePin.Path -Raw|ConvertFrom-Json
 if($package.ProfileId-cne'NormalPresentationComponent.v1'-or@($package.Files).Count-lt1-or@($package.Files).Count-gt4096){throw 'PRESENTATION.WRAPPER.PACKAGE_BOUND'}
 $total=0L;foreach($pin in $package.Files){if($pin.Bytes-lt1-or$pin.Bytes-gt268435456-or($total+=$pin.Bytes)-gt1073741824){throw 'PRESENTATION.WRAPPER.PACKAGE_BYTES'};Pinned $pin.Path $pin.Sha256;$allPins.Add($pin)}
 if($packagePin-eq$gate.OwnerPackage-and-not@($package.Files|Where-Object {$_.Path-ceq$image-and$_.Sha256-ceq$ExecutableSha256}).Count){throw 'PRESENTATION.WRAPPER.OWNER_IMAGE_UNPINNED'}
}
$consoleHelper=Join-Path $PSScriptRoot 'BoundedRootConsoleCapture.cs';Pinned $consoleHelper 'aebcfb28c27425632c1e546072fbfbcf2bc44361c1971766983db8978d149ae3'
$identityHelper=Join-Path $PSScriptRoot 'PresentationProcessIdentityCapture.cs';Pinned $identityHelper 'cab0dfc47ae993d3049d0dd85a4c39713b6541d1951522296206e86feae9b0b2'
& $image --validate-components $gatePath $AdmissionSha256
if($LASTEXITCODE-ne0){throw 'PRESENTATION.WRAPPER.STATIC_VALIDATION_FAILED'}
& $image --qualify-execute-prefix $gatePath $AdmissionSha256
if($LASTEXITCODE-ne0){throw 'PRESENTATION.WRAPPER.ACTUAL_EXECUTE_PREFIX_FAILED'}
if($ValidateOnly){[ordered]@{ValidatedOnly=$true;ActualExecutePrefixQualified=$true;InfrastructureStarted=$false;FinancialLifecycleExecuted=$false;Pins=$allPins.Count}|ConvertTo-Json;return}
if(Get-NetTCPConnection -State Listen -LocalPort 15432,14222 -ErrorAction SilentlyContinue){throw 'PRESENTATION.WRAPPER.EXISTING_PORTS_FORBIDDEN'}
$maximum=[int]$resource.totalAttemptPhysicalSeconds+[int]$resource.cleanupReservePhysicalSeconds
$root=Join-Path $repo ('.artifacts/w04/private/components/sp17-recorded-stream-'+[Guid]::NewGuid().ToString('N'));if(Test-Path -LiteralPath $root){throw 'PRESENTATION.WRAPPER.NEW_ROOT_REQUIRED'};$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'presentation-owner-execution.json'
$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$enteredUtc=[DateTime]::UtcNow;$process=$null;$started=$false;$stopJoin=$null;$identity=$null;$exitCode=$null;$timer=[Diagnostics.Stopwatch]::StartNew();$requested=$false;$failure=$null
try{
 foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path $consoleHelper}
 if(-not('Ifm.Sp17ProcessIdentity.PresentationProcessIdentityCapture'-as[type])){Add-Type -Path $identityHelper}
 & $initializer -Action Start -ComponentRoot $root|Out-Null
 $start=[Diagnostics.ProcessStartInfo]::new($image);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=Split-Path -Parent $image;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @('--run',$gatePath,$AdmissionSha256,$ownerFile,$evidence)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key-notin@('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$start.Environment.Remove($key)|Out-Null}}
 $start.Environment['TEMP']=Join-Path $root 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];[IO.Directory]::CreateDirectory($start.Environment['TEMP'])|Out-Null
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not$process.Start()){throw 'PRESENTATION.WRAPPER.START_FAILED'};$started=$true
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576);$captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'owner.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'owner.stderr.bin'),$budget))
 $identity=[Ifm.Sp17ProcessIdentity.PresentationProcessIdentityCapture]::Capture($process,$image,$ExecutableSha256,[int][Math]::Min(5000,[Math]::Max(1,$maximum*1000-$timer.ElapsedMilliseconds)),[Threading.CancellationToken]::None)
 while(-not$process.WaitForExit(100)){
  if(-not$requested-and($timer.Elapsed.TotalSeconds-ge$maximum-or$budget.Overflow-or@($captures|Where-Object {$_.Completion.IsCompletedSuccessfully-and$_.Completion.Result.FailureCategory}).Count)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root physical/log bound reached');$requested=$true
  }
  if($requested-and$timer.Elapsed.TotalSeconds-ge($maximum+60)){throw 'PRESENTATION.WRAPPER.OWNED_OWNER_DID_NOT_JOIN'}
 }
 $exitCode=$process.ExitCode
 $failure=Resolve-PresentationExitFailure $failure $exitCode
}catch{$failure=$_.Exception.Message}
finally{
 # Never stop PG while an authenticated owner may still write. Retain uncertain resources for explicit recovery.
 if($failure-and$started-and-not$process.HasExited){try{$stopJoin=Request-PresentationOwnerStopAndJoin $process $root ([int][Math]::Min(60000,$resource.cleanupReservePhysicalSeconds*1000));$requested=$requested-or$stopJoin.StopRequested}catch{$failure+=';StopJoin:'+ $_.Exception.GetType().Name}}
 $joined=-not$started-or$process.HasExited
 $console=Join-BoundedProbeConsoles $captures 10000
 if($console.Failure-and-not$failure){$failure='PRESENTATION.WRAPPER.CONSOLE_FAILED: '+$console.Failure}
 $physicallySafe=$joined-and$console.Joined
 try{
  $terminal=Invoke-PresentationCleanupEvidence $failure {
   if(-not$physicallySafe){throw 'PRESENTATION.WRAPPER.UNJOINED_RESOURCES_RETAINED'}
   if($joined-and(Test-Path -LiteralPath $ownerFile)){
    if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw "PRESENTATION.WRAPPER.NATS_JOIN_NOT_PROVEN"}
    & $initializer -Action Stop -ComponentRoot $root|Out-Null
   }
   elseif($joined-and(Test-Path -LiteralPath (Join-Path $root "postgres/data/postmaster.pid"))){
    $serverId=[int](Get-Content -LiteralPath (Join-Path $root "postgres/data/postmaster.pid") -TotalCount 1);$server=Get-Process -Id $serverId -ErrorAction Stop
    $tools=Join-Path $repo ".artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin"
    if($server.Path-cne(Join-Path $tools "postgres.exe")-or$server.StartTime.ToUniversalTime()-lt$enteredUtc){throw "PRESENTATION.WRAPPER.INITIALIZATION_PROCESS_NOT_OWNED"}
    & (Join-Path $tools "pg_ctl.exe") -D (Join-Path $root "postgres/data") -m fast -w stop *> (Join-Path $root "initialization-stop.log")
    if($LASTEXITCODE-ne0){throw "PRESENTATION.WRAPPER.INITIALIZATION_STOP_NOT_JOINED"}
   }
  } {param($primary,$cleanupFailures)
   if(Test-Path -LiteralPath $root){$timer.Stop();[ordered]@{Schema='IFM.SP17.RecordedStreamOwnedInvocation.v1';Root=$root;Owner=$identity;OwnerJoined=$joined;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;UncertainResourcesRetained=(-not$physicallySafe);ExitCode=$exitCode;Failure=$primary;CleanupFailures=@($cleanupFailures);StopRequested=$requested;StopJoinEvidence=$stopJoin;Evidence=$evidence;PhysicalTicks=$timer.ElapsedTicks;Frequency=[Diagnostics.Stopwatch]::Frequency;StrategyEvaluated=$false;FinancialLifecycleExecuted=$false;DevelopmentStarted=$false;ActualPresentationAcceptance=$false}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'invocation.json')}
  } $physicallySafe
 }finally{if($null-ne$process-and$joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}}
 if($terminal.CleanupFailures.Count-gt0){if(-not$failure){$failure='PRESENTATION.WRAPPER.CLEANUP_FAILED'}}
}

[ordered]@{Root=$root;ExitCode=$exitCode;Failure=$failure}|ConvertTo-Json
if($failure-or$exitCode-ne0){exit 2}

