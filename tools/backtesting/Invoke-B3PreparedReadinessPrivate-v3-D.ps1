param([Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Require-Pin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 536870912 -or $pin.Sha256 -cnotmatch '^[0-9a-f]{64}$'){throw 'PRETRADE.WRAPPER.BOUNDED_ABSOLUTE_PIN_REQUIRED'}
 $path=[IO.Path]::GetFullPath($pin.Path)
 for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'PRETRADE.WRAPPER.LINK_FORBIDDEN'}}
 $item=Get-Item -LiteralPath $path
 if($item.PSIsContainer -or $item.Length -ne $pin.Bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $pin.Sha256){throw ('PRETRADE.WRAPPER.CHANGED_PIN: '+$path)}
}
function Join-Consoles($Captures){
 $tasks=[Threading.Tasks.Task[]]@($Captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks)
 try{$null=$all.Wait(5000)}catch{}
 if(-not $all.IsCompleted){foreach($capture in $Captures){$capture.CancelAndCloseInput()};try{$null=$all.Wait(5000)}catch{}}
 $rows=@();foreach($capture in $Captures){if($capture.Completion.IsCompletedSuccessfully){$rows+=$capture.Completion.Result}}
 $failure=if(-not $all.IsCompleted){'ConsoleDrainJoinUncertain'}elseif(@($rows).Count -ne @($Captures).Count -or @($rows|Where-Object {-not $_.EofObserved -or $_.FailureCategory -or $_.Overflow}).Count){'ConsoleEvidenceIncomplete'}else{$null}
 return [pscustomobject]@{Joined=$all.IsCompleted;Evidence=$rows;Failure=$failure}
}
function Get-ObservedOwnerIdentity([scriptblock]$Observe,[scriptblock]$RemainingSeconds,[int]$ExpectedProcessId,[long]$ExpectedStartedUtcTicks,[string]$ExpectedImage,[string]$ExpectedSha256){
 while($true){
  if((& $RemainingSeconds) -le 0){throw 'PRETRADE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}
  # Query exceptions are terminal and preserve their original category/message.
  $observed=& $Observe
  if($observed.Exited){throw 'PRETRADE.WRAPPER.OWNER_EXITED_BEFORE_IDENTITY'}
  if($observed.ProcessId -ne $ExpectedProcessId -or $observed.StartedUtcTicks -ne $ExpectedStartedUtcTicks){throw 'PRETRADE.WRAPPER.OWNER_IDENTITY_CHANGED'}
  $observedImage=$observed.Image
  if([string]::IsNullOrWhiteSpace($observedImage)){ $remaining=& $RemainingSeconds; if($remaining -le 0){throw 'PRETRADE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}; Start-Sleep -Milliseconds ([int][Math]::Min(50,[Math]::Floor($remaining*1000)));continue }
  if($observedImage -cne $ExpectedImage){throw 'PRETRADE.WRAPPER.ACTUAL_OWNER_IMAGE_MISMATCH'}
  $observedSha256=(Get-FileHash -LiteralPath $observedImage -Algorithm SHA256).Hash.ToLowerInvariant()
  if($observedSha256 -cne $ExpectedSha256){throw 'PRETRADE.WRAPPER.ACTUAL_OWNER_IMAGE_MISMATCH'}
  if((& $RemainingSeconds) -le 0){throw 'PRETRADE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}
  return [ordered]@{ProcessId=$observed.ProcessId;StartedUtcTicks=$observed.StartedUtcTicks;Image=$observedImage;ImageSha256=$observedSha256}
 }
}
function Require-B3DParent([string]$DeclaredParent){
 if(-not [IO.Path]::IsPathFullyQualified($DeclaredParent) -or @($DeclaredParent -split '[\\/]' | Where-Object {$_ -in @('.','..')}).Count){throw 'B3.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 $parent=[IO.Path]::GetFullPath($DeclaredParent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
 if(-not $parent.Equals('D:\IFM\Backtesting\B3-Control',[StringComparison]::OrdinalIgnoreCase)){throw 'B3.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 for($part=$parent;$part;$part=[IO.Path]::GetDirectoryName($part)){
  if(Test-Path -LiteralPath $part){$item=Get-Item -LiteralPath $part -Force;if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or -not $item.PSIsContainer){throw 'B3.DROOT.LINK_OR_NON_DIRECTORY_FORBIDDEN'}}
 }
 return $parent
}
$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
if((Get-Item -LiteralPath $gatePath).Length -gt 1048576 -or (Get-FileHash -LiteralPath $gatePath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $AdmissionSha256){throw 'PRETRADE.WRAPPER.EXACT_ROOT_REVIEW_REQUIRED'}
$gate=Get-Content -LiteralPath $gatePath -Raw|ConvertFrom-Json
if($gate.Version -ne 1 -or $gate.Contract -cne 'FinancialPretradeRootLaunch.v1' -or $gate.RootAdmitted -ne $true -or $gate.DevelopmentAllowed -ne $false -or $gate.StrategyEvaluationAllowed -ne $false -or $gate.OrderSubmissionAllowed -ne $false -or $gate.LifecycleAllowed -ne $false){throw 'PRETRADE.WRAPPER.PRETRADE_ONLY_ADMISSION_REQUIRED'}
$criticalPins=@($gate.OwnerAdmission,$gate.OwnerExecutable,$gate.Wrapper,$gate.PostgresInitializer,$gate.ConsoleHelper,$gate.Resources)
$allPins=@($criticalPins+@($gate.Pins)|Sort-Object -Property Path -Unique)
foreach($pin in $allPins){Require-Pin $pin}
if([IO.Path]::GetFullPath($gate.Wrapper.Path) -cne $PSCommandPath -or [IO.Path]::GetFullPath($gate.PostgresInitializer.Path) -cne (Join-Path $PSScriptRoot 'Invoke-B3PrivatePostgres-D.ps1')){throw 'PRETRADE.WRAPPER.ORIGINAL_HELPERS_REQUIRED'}
if(@($gate.Pins).Count -lt 1 -or @($gate.Pins).Count -gt 4096 -or (@($gate.Pins|ForEach-Object Bytes)|Measure-Object -Sum).Sum -gt 4294967296){throw 'PRETRADE.WRAPPER.CLOSED_PACKAGE_BOUND'}
$resource=Get-Content -LiteralPath $gate.Resources.Path -Raw|ConvertFrom-Json
if($resource.totalAttemptPhysicalSeconds -lt 30 -or $resource.totalAttemptPhysicalSeconds -gt 1800 -or $resource.cleanupReservePhysicalSeconds -lt 1 -or $resource.cleanupReservePhysicalSeconds -gt 60 -or $resource.cleanupReservePhysicalSeconds -ge $resource.totalAttemptPhysicalSeconds -or $resource.limits.processMemoryBytes -ne 4294967296){throw 'PRETRADE.WRAPPER.FINITE_READINESS_BUDGET_REQUIRED'}
$pgPort=[int]$gate.PrivatePostgresPort;$natsPort=[int]$gate.PrivateNatsPort
if($pgPort -lt 1024 -or $pgPort -gt 65535 -or $natsPort -lt 1024 -or $natsPort -gt 65535 -or $pgPort -eq $natsPort){throw 'PRETRADE.WRAPPER.EXPLICIT_PRIVATE_PORTS_REQUIRED'}
$ownerAdmission=Get-Content -LiteralPath $gate.OwnerAdmission.Path -Raw|ConvertFrom-Json
$natsUri=[Uri]$ownerAdmission.NatsUrl
if($natsUri.Scheme -cne 'nats' -or $natsUri.Host -cne '127.0.0.1' -or $natsUri.Port -ne $natsPort -or $natsUri.UserInfo -or $natsUri.Query -or $natsUri.Fragment -or $natsUri.AbsolutePath -notin @('','/')){throw 'PRETRADE.WRAPPER.NATS_ADMISSION_PORT_MISMATCH'}
$privateComponentParent=Require-B3DParent $gate.PrivateComponentParentRoot
if($ValidateOnly){[ordered]@{PrivateComponentParentRoot=$privateComponentParent;ValidatedOnly=$true;InfrastructureStarted=$false;LifecycleExecuted=$false;Pins=@($gate.Pins).Count}|ConvertTo-Json;return}
if(Get-NetTCPConnection -State Listen -LocalPort $pgPort,$natsPort -ErrorAction SilentlyContinue){throw 'PRETRADE.WRAPPER.EXISTING_SERVICES_WILL_NOT_BE_REUSED'}
$root=Join-Path $privateComponentParent ('b3-prepared-readiness-'+[Guid]::NewGuid().ToString('N'))
$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'pretrade-owner-execution.json'
$process=$null;$identity=$null;$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$failure=$null;$exitCode=$null;$stopRequested=$false;$cleanupFailures=@();$ownerEvidence=$null;$safe=$false;$entered=[DateTime]::UtcNow;$timer=[Diagnostics.Stopwatch]::StartNew()
try{
 foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path $gate.ConsoleHelper.Path}
 & $gate.PostgresInitializer.Path -Action Start -ComponentRoot $root -Port $pgPort|Out-Null
 $start=[Diagnostics.ProcessStartInfo]::new($gate.OwnerExecutable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=Split-Path -Parent $gate.OwnerExecutable.Path;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @($gate.OwnerAdmission.Path,$gate.OwnerAdmission.Sha256,$ownerFile,$evidence)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$null=$start.Environment.Remove($key)}}
 $start.Environment['TEMP']=Join-Path $root 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];$null=[IO.Directory]::CreateDirectory($start.Environment['TEMP'])
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not $process.Start()){throw 'PRETRADE.WRAPPER.OWNER_START_FAILED'}
 # Start bounded pipe capture before any potentially transient image query.
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'owner.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'owner.stderr.bin'),$budget))
 $expectedOwnerProcessId=$process.Id;$expectedOwnerStartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks
 $identity=Get-ObservedOwnerIdentity -ExpectedProcessId $expectedOwnerProcessId -ExpectedStartedUtcTicks $expectedOwnerStartedUtcTicks -ExpectedImage $gate.OwnerExecutable.Path -ExpectedSha256 $gate.OwnerExecutable.Sha256 -RemainingSeconds { $resource.totalAttemptPhysicalSeconds-$timer.Elapsed.TotalSeconds } -Observe {
  $process.Refresh();$exited=$process.HasExited
  if($exited){return [pscustomobject]@{Exited=$true}}
  $actualImage=$process.MainModule.FileName
  return [pscustomobject]@{Exited=$false;ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$actualImage}
 }
 while(-not $process.WaitForExit(100)){
  if(-not $stopRequested -and ($timer.Elapsed.TotalSeconds -ge $resource.totalAttemptPhysicalSeconds -or $budget.Overflow -or @($captures|Where-Object {$_.Completion.IsCompletedSuccessfully -and $_.Completion.Result.FailureCategory}).Count)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root finite physical or console bound reached');$stopRequested=$true
  }
  if($timer.Elapsed.TotalSeconds -ge ($resource.totalAttemptPhysicalSeconds+$resource.cleanupReservePhysicalSeconds+60)){throw 'PRETRADE.WRAPPER.OWNER_NOT_JOINED_RESOURCES_RETAINED'}
 }
 $exitCode=$process.ExitCode
 if(Test-Path -LiteralPath $evidence){$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}
 if($exitCode -ne 0){throw ('PRETRADE.WRAPPER.OWNER_NONZERO_EXIT: '+$exitCode)}
 if($ownerEvidence.SafeInfrastructureStop -ne $true){throw 'PRETRADE.WRAPPER.AUTHENTICATED_WRITER_JOIN_REQUIRED'}
}catch{$failure=$_.Exception.Message}
finally{
 $joined=$null -eq $process -or $process.HasExited
 $console=Join-Consoles $captures
 if($console.Failure -and -not $failure){$failure=$console.Failure}
 if(-not $ownerEvidence -and (Test-Path -LiteralPath $evidence)){try{$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}catch{}}
 $safe=$joined -and $console.Joined -and (($null -eq $process) -or $ownerEvidence.SafeInfrastructureStop -eq $true)
 try{
  if(-not $safe){throw 'PRETRADE.WRAPPER.UNPROVEN_WRITER_JOIN_PRIVATE_RESOURCES_RETAINED'}
  if(Get-NetTCPConnection -State Listen -LocalPort $natsPort -ErrorAction SilentlyContinue){throw 'PRETRADE.WRAPPER.NATS_NOT_JOINED'}
  if(Test-Path -LiteralPath $ownerFile){& $gate.PostgresInitializer.Path -Action Stop -ComponentRoot $root -Port $pgPort|Out-Null}
  elseif(Test-Path -LiteralPath (Join-Path $root 'postgres/data/postmaster.pid')){throw 'PRETRADE.WRAPPER.PARTIAL_INITIALIZATION_REQUIRES_OWNED_RECOVERY'}
 }catch{$cleanupFailures+=$_.Exception.Message}
 if(Test-Path -LiteralPath $root){[ordered]@{Contract='FinancialPretradeRootInvocation.v1';Admission=$gatePath;AdmissionSha256=$AdmissionSha256;Root=$root;PrivateComponentParentRoot=$privateComponentParent;PrivatePostgresPort=$pgPort;PrivateNatsPort=$natsPort;Owner=$identity;OwnerJoined=$joined;ExitCode=$exitCode;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;SafeInfrastructureStop=$safe;UncertainResourcesRetained=((-not $safe) -or $cleanupFailures.Count -gt 0);Failure=$failure;CleanupFailures=@($cleanupFailures);StopRequested=$stopRequested;Evidence=$evidence;PhysicalSeconds=$timer.Elapsed.TotalSeconds;DevelopmentStarted=$false;StrategyEvaluated=$false;FinancialLifecycleExecuted=$false}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $root 'root-invocation.json')}
 if($process -and $joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}
}
if($failure -or $cleanupFailures.Count){throw ('Pretrade qualification failed; evidence retained at '+$root+'; '+$failure+'; '+($cleanupFailures -join ', '))}
Get-Content -LiteralPath $evidence -Raw
