param([Parameter(Mandatory)][string]$OwnerExecutable,[Parameter(Mandatory)][string]$ExecutableSha256,[Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
function Join-BoundedProbeConsoles($Captures,[int]$Milliseconds=10000){
 if(@($Captures).Count -eq 0){return [pscustomobject]@{Joined=$true;Evidence=@();Failure=$null}}
 $watch=[Diagnostics.Stopwatch]::StartNew();$tasks=[Threading.Tasks.Task[]]@($Captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks)
 try{$null=$all.Wait([int]($Milliseconds/2))}catch{}
 if(-not $all.IsCompleted){foreach($capture in $Captures){$capture.CancelAndCloseInput()};$left=[Math]::Max(0,$Milliseconds-$watch.ElapsedMilliseconds);try{$null=$all.Wait([int]$left)}catch{}}
 $rows=@();foreach($capture in $Captures){if($capture.Completion.IsCompletedSuccessfully){$rows+= $capture.Completion.GetAwaiter().GetResult()}}
 $failure=if(-not $all.IsCompleted){'ConsoleDrainJoinUncertain'}elseif(@($rows).Count -ne @($Captures).Count -or @($rows|Where-Object {-not $_.EofObserved -or $_.FailureCategory -or $_.Overflow}).Count){'ConsoleEvidenceIncomplete'}else{$null}
 return [pscustomobject]@{Joined=$all.IsCompleted;Evidence=$rows;Failure=$failure}
}

function Invoke-PreparationCleanupEvidence([string]$PrimaryFailure,[scriptblock]$Cleanup,[scriptblock]$Record,[bool]$PhysicallySafe=$true){
 $cleanupFailures=@()
 try{if(-not $PhysicallySafe){throw 'PREPARATION.WRAPPER.UNJOINED_RESOURCES_RETAINED'};& $Cleanup}catch{$cleanupFailures+= $_.Exception.Message}
 finally{try{& $Record $PrimaryFailure $cleanupFailures}catch{$cleanupFailures+='EvidenceWriteFailed: '+$_.Exception.GetType().Name}}
 return [pscustomobject]@{PrimaryFailure=$PrimaryFailure;CleanupFailures=$cleanupFailures}
}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$image=[IO.Path]::GetFullPath($OwnerExecutable,$repo);$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
function Pinned($path,$sha){if(-not [IO.Path]::IsPathFullyQualified($path)){throw 'PREPARATION.WRAPPER.ABSOLUTE_PIN_REQUIRED'};for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and((Get-Item -LiteralPath $part -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'PREPARATION.WRAPPER.LINK_FORBIDDEN'}};if($sha-cnotmatch'^[0-9a-f]{64}$'-or(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()-cne$sha){throw 'PREPARATION.WRAPPER.PIN'}}
Pinned $image $ExecutableSha256;Pinned $gatePath $AdmissionSha256
if(-not$image.StartsWith((Join-Path $repo '.artifacts/sp11c')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'PREPARATION.WRAPPER.OWNED_PACKAGE_REQUIRED'}
if((Get-Item -LiteralPath $gatePath).Length-gt1048576){throw 'PREPARATION.WRAPPER.ADMISSION_BOUND'};$gate=Get-Content -LiteralPath $gatePath -Raw|ConvertFrom-Json
if($gate.Version-ne1-or$gate.Contract-cne'PreparationOwnerAdmission.v1'-or$gate.RootAdmitted-ne$true){throw 'PREPARATION.WRAPPER.TRUE_REVIEWED_ADMISSION_REQUIRED'}
$initializer=[IO.Path]::GetFullPath($gate.PostgresInitializer.Path);Pinned $initializer $gate.PostgresInitializer.Sha256
if($initializer-cne(Join-Path $repo 'tools/backtesting/Invoke-W04PrivatePostgres.ps1')){throw 'PREPARATION.WRAPPER.QUALIFIED_PG_INITIALIZER_REQUIRED'}
Pinned $gate.ComponentProfile.Path $gate.ComponentProfile.Sha256;$component=Get-Content -LiteralPath $gate.ComponentProfile.Path -Raw|ConvertFrom-Json
Pinned $component.ResourceTemplate.Path $component.ResourceTemplate.Sha256;$template=Get-Content -LiteralPath $component.ResourceTemplate.Path -Raw|ConvertFrom-Json
Pinned $template.Resources.Path $template.Resources.Sha256;$originalResource=Get-Content -LiteralPath $template.Resources.Path -Raw|ConvertFrom-Json
Pinned $component.Resources.Path $component.Resources.Sha256;$resource=Get-Content -LiteralPath $component.Resources.Path -Raw|ConvertFrom-Json
if($component.Contract-cne'NormalPreparedHistoryComponent.v1'-or$gate.NormalEnvironment-cne'Backtesting'){throw 'PREPARATION.WRAPPER.EXACT_PROFILE_REQUIRED'}
if($resource.totalAttemptPhysicalSeconds-ne1800-or$resource.cleanupReservePhysicalSeconds-lt1-or$resource.cleanupReservePhysicalSeconds-gt120-or$resource.limits.databasePoolConnections-ne$originalResource.limits.databasePoolConnections-or$resource.limits.processMemoryBytes-ne4294967296){throw 'PREPARATION.WRAPPER.ORIGINAL_FINITE_RESOURCES_REQUIRED'}
function Require-PreparationResourceDelta($Original,$Actual){
 $expected=$Original|ConvertTo-Json -Depth 30|ConvertFrom-Json;$expected.profileId=$Actual.profileId
 if(-not [System.Text.Json.Nodes.JsonNode]::DeepEquals([System.Text.Json.Nodes.JsonNode]::Parse(($expected|ConvertTo-Json -Depth 30 -Compress)),[System.Text.Json.Nodes.JsonNode]::Parse(($Actual|ConvertTo-Json -Depth 30 -Compress)))){throw 'PREPARATION.WRAPPER.UNEXPECTED_RESOURCE_DELTA'}
}
Require-PreparationResourceDelta $originalResource $resource
foreach($pin in @($component.Effects,$component.InputRecipe,$component.NativeExecutable,$gate.SourceArtifact,$gate.AdministrativeResources)){Pinned $pin.Path $pin.Sha256}
$effects=Get-Content -LiteralPath $component.Effects.Path -Raw|ConvertFrom-Json
if($effects.Contract-cne'PreparationEffects.v1'-or$effects.StrategyEvaluation-ne$false-or$effects.FinancialCommit-ne$false-or$effects.NativeMarketData-ne$false-or$effects.DevelopmentResources-ne$false-or$effects.OwnedMetadataImports-ne$true-or$effects.OwnedNats-ne$true-or$effects.NativeDefinitionProjection-ne$true){throw 'PREPARATION.WRAPPER.METADATA_ONLY_REQUIRED'}
$allPins=[Collections.Generic.List[object]]::new()
foreach($packagePin in @($gate.OwnerPackage,$gate.ChildPackage)){
 Pinned $packagePin.Path $packagePin.Sha256;$package=Get-Content -LiteralPath $packagePin.Path -Raw|ConvertFrom-Json
 if($package.ProfileId-cne'NormalPreparedHistoryComponent.v1'-or@($package.Files).Count-lt1-or@($package.Files).Count-gt4096){throw 'PREPARATION.WRAPPER.PACKAGE_BOUND'}
 $total=0L;foreach($pin in $package.Files){if($pin.Bytes-lt1-or$pin.Bytes-gt268435456-or($total+=$pin.Bytes)-gt1073741824){throw 'PREPARATION.WRAPPER.PACKAGE_BYTES'};Pinned $pin.Path $pin.Sha256;$allPins.Add($pin)}
 if($packagePin-eq$gate.OwnerPackage-and-not@($package.Files|Where-Object {$_.Path-ceq$image-and$_.Sha256-ceq$ExecutableSha256}).Count){throw 'PREPARATION.WRAPPER.OWNER_IMAGE_UNPINNED'}
}
$consoleHelper=Join-Path $PSScriptRoot 'BoundedRootConsoleCapture.cs';Pinned $consoleHelper 'aebcfb28c27425632c1e546072fbfbcf2bc44361c1971766983db8978d149ae3'
if($ValidateOnly){[ordered]@{ValidatedOnly=$true;InfrastructureStarted=$false;FinancialLifecycleExecuted=$false;Pins=$allPins.Count}|ConvertTo-Json;return}
if(Get-NetTCPConnection -State Listen -LocalPort 15432,14222 -ErrorAction SilentlyContinue){throw 'PREPARATION.WRAPPER.EXISTING_PORTS_FORBIDDEN'}
$maximum=[int]$resource.totalAttemptPhysicalSeconds+[int]$resource.cleanupReservePhysicalSeconds
$root=Join-Path $repo ('.artifacts/w04/private/components/sp11c-preparation-'+[Guid]::NewGuid().ToString('N'));if(Test-Path -LiteralPath $root){throw 'PREPARATION.WRAPPER.NEW_ROOT_REQUIRED'};$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'preparation-owner-execution.json'
$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$enteredUtc=[DateTime]::UtcNow;$process=$null;$identity=$null;$exitCode=$null;$timer=[Diagnostics.Stopwatch]::StartNew();$requested=$false;$failure=$null
try{
 foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path $consoleHelper}
 & $initializer -Action Start -ComponentRoot $root|Out-Null
 $start=[Diagnostics.ProcessStartInfo]::new($image);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=Split-Path -Parent $image;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @('--run',$gatePath,$AdmissionSha256,$ownerFile,$evidence)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key-notin@('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$start.Environment.Remove($key)|Out-Null}}
 $start.Environment['TEMP']=Join-Path $root 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];[IO.Directory]::CreateDirectory($start.Environment['TEMP'])|Out-Null
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not$process.Start()){throw 'PREPARATION.WRAPPER.START_FAILED'}
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576);$captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'owner.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'owner.stderr.bin'),$budget))
 $identity=[ordered]@{ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$process.Path;ImageSha256=(Get-FileHash -LiteralPath $process.Path).Hash.ToLowerInvariant()}
 if($identity.Image-cne$image-or$identity.ImageSha256-cne$ExecutableSha256){throw 'PREPARATION.WRAPPER.PROCESS_IDENTITY'}
 while(-not$process.WaitForExit(100)){
  if(-not$requested-and($timer.Elapsed.TotalSeconds-ge$maximum-or$budget.Overflow-or@($captures|Where-Object {$_.Completion.IsCompletedSuccessfully-and$_.Completion.Result.FailureCategory}).Count)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root physical/log bound reached');$requested=$true
  }
  if($requested-and$timer.Elapsed.TotalSeconds-ge($maximum+60)){throw 'PREPARATION.WRAPPER.OWNED_OWNER_DID_NOT_JOIN'}
 }
 $exitCode=$process.ExitCode
 if($exitCode-ne0){throw ('PREPARATION.WRAPPER.OWNER_NONZERO_EXIT:'+ $exitCode)}
}catch{$failure=$_.Exception.Message}
finally{
 # Never stop PG while an authenticated owner may still write. Retain uncertain resources for explicit recovery.
 $joined=$null-eq$process-or$process.HasExited
 $console=Join-BoundedProbeConsoles $captures 10000
 if($console.Failure-and-not$failure){$failure='PREPARATION.WRAPPER.CONSOLE_FAILED: '+$console.Failure}
 $physicallySafe=$joined-and$console.Joined
 try{
  $terminal=Invoke-PreparationCleanupEvidence $failure {
   if(-not$physicallySafe){throw 'PREPARATION.WRAPPER.UNJOINED_RESOURCES_RETAINED'}
   if($joined-and(Test-Path -LiteralPath $ownerFile)){
    if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw "PREPARATION.WRAPPER.NATS_JOIN_NOT_PROVEN"}
    & $initializer -Action Stop -ComponentRoot $root|Out-Null
   }
   elseif($joined-and(Test-Path -LiteralPath (Join-Path $root "postgres/data/postmaster.pid"))){
    $serverId=[int](Get-Content -LiteralPath (Join-Path $root "postgres/data/postmaster.pid") -TotalCount 1);$server=Get-Process -Id $serverId -ErrorAction Stop
    $tools=Join-Path $repo ".artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin"
    if($server.Path-cne(Join-Path $tools "postgres.exe")-or$server.StartTime.ToUniversalTime()-lt$enteredUtc){throw "PREPARATION.WRAPPER.INITIALIZATION_PROCESS_NOT_OWNED"}
    & (Join-Path $tools "pg_ctl.exe") -D (Join-Path $root "postgres/data") -m fast -w stop *> (Join-Path $root "initialization-stop.log")
    if($LASTEXITCODE-ne0){throw "PREPARATION.WRAPPER.INITIALIZATION_STOP_NOT_JOINED"}
   }
  } {param($primary,$cleanupFailures)
   if(Test-Path -LiteralPath $root){$timer.Stop();[ordered]@{Schema='IFM.SP11c.PreparedHistoryOwnedInvocation.v1';Root=$root;Owner=$identity;OwnerJoined=$joined;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;UncertainResourcesRetained=(-not$physicallySafe);ExitCode=$exitCode;Failure=$primary;CleanupFailures=@($cleanupFailures);StopRequested=$requested;Evidence=$evidence;PhysicalTicks=$timer.ElapsedTicks;Frequency=[Diagnostics.Stopwatch]::Frequency;StrategyEvaluated=$false;FinancialLifecycleExecuted=$false;DevelopmentStarted=$false;ActualPreparationAcceptance=$false}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'invocation.json')}
  } $physicallySafe
 }finally{if($null-ne$process-and$joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}}
 if($terminal.CleanupFailures.Count-gt0){if(-not$failure){$failure='PREPARATION.WRAPPER.CLEANUP_FAILED'}}
}

[ordered]@{Root=$root;ExitCode=$exitCode;Failure=$failure}|ConvertTo-Json
if($failure-or$exitCode-ne0){exit 2}

