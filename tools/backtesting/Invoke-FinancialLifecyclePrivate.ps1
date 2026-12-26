param([Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$Execute)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Assert-UniqueJson([System.Text.Json.JsonElement]$Value,[int]$Depth=0){
 if($Depth -gt 64){throw 'FINANCIAL.LIFECYCLE.WRAPPER.JSON_DEPTH'}
 if($Value.ValueKind -eq [System.Text.Json.JsonValueKind]::Object){$seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);foreach($p in $Value.EnumerateObject()){if(-not $seen.Add($p.Name)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.DUPLICATE_JSON_PROPERTY'};Assert-UniqueJson -Value $p.Value -Depth ($Depth+1)}}
 elseif($Value.ValueKind -eq [System.Text.Json.JsonValueKind]::Array){foreach($item in $Value.EnumerateArray()){Assert-UniqueJson -Value $item -Depth ($Depth+1)}}
}
function Read-CheckedJson([string]$Path){
 if((Get-Item -LiteralPath $Path).Length -gt 1048576){throw 'FINANCIAL.LIFECYCLE.WRAPPER.JSON_BYTE_BOUND'}
 $raw=[IO.File]::ReadAllText($Path);$document=[System.Text.Json.JsonDocument]::Parse($raw)
 try{Assert-UniqueJson $document.RootElement}finally{$document.Dispose()};return ($raw|ConvertFrom-Json)
}
function Same-Pin($a,$b){return $a -and $b -and $a.Path -ceq $b.Path -and $a.Bytes -eq $b.Bytes -and $a.Sha256 -ceq $b.Sha256}
function Require-Pin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 536870912 -or $pin.Sha256 -cnotmatch '^[0-9a-f]{64}$'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.BOUNDED_ABSOLUTE_PIN_REQUIRED'}
 $path=[IO.Path]::GetFullPath($pin.Path)
 for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.LINK_FORBIDDEN'}}
 $item=Get-Item -LiteralPath $path
 if($item.PSIsContainer -or $item.Length -ne $pin.Bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $pin.Sha256){throw ('FINANCIAL.LIFECYCLE.WRAPPER.CHANGED_PIN: '+$path)}
}
function Join-Consoles($Captures){
 $tasks=[Threading.Tasks.Task[]]@($Captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks)
 try{$null=$all.Wait(5000)}catch{}
 if(-not $all.IsCompleted){foreach($capture in $Captures){$capture.CancelAndCloseInput()};try{$null=$all.Wait(5000)}catch{}}
 $rows=@();foreach($capture in $Captures){if($capture.Completion.IsCompletedSuccessfully){$rows+=$capture.Completion.Result}}
 $failure=if(-not $all.IsCompleted){'ConsoleDrainJoinUncertain'}elseif(@($rows).Count -ne @($Captures).Count -or @($rows|Where-Object {-not $_.EofObserved -or $_.FailureCategory -or $_.Overflow}).Count){'ConsoleEvidenceIncomplete'}else{$null}
 return [pscustomobject]@{Joined=$all.IsCompleted;Evidence=$rows;Failure=$failure}
}
$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
if((Get-Item -LiteralPath $gatePath).Length -gt 1048576 -or (Get-FileHash -LiteralPath $gatePath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $AdmissionSha256){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_ROOT_REVIEW_REQUIRED'}
$gate=Read-CheckedJson $gatePath
if($gate.Version -ne 1 -or $gate.Contract -cne 'FinancialLifecycleRootLaunch.v1' -or $gate.RootAdmitted -ne $true -or $gate.DevelopmentAllowed -ne $false -or $gate.StrategyEvaluationAllowed -ne $true -or $gate.OrderSubmissionAllowed -ne $true -or $gate.LifecycleAllowed -ne $true -or $gate.StandingLifecycleStopReleased -ne $true -or $gate.Role -cne 'MorningBullProfit.FirstFinancialLifecycle'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXPLICIT_RELEASED_LIFECYCLE_ADMISSION_REQUIRED'}
$criticalPins=@($gate.OwnerAdmissionTemplate,$gate.PrivateRootRecipe,$gate.ParentPackage,$gate.ChildPackage,$gate.Profile,$gate.Case,$gate.EffectPolicy,$gate.OwnerExecutable,$gate.Wrapper,$gate.PostgresInitializer,$gate.ConsoleHelper,$gate.Resources)
$allPins=@($criticalPins+@($gate.Pins)|Sort-Object -Property Path -Unique)
foreach($pin in $allPins){Require-Pin $pin}
$prototype=Read-CheckedJson $gate.OwnerAdmissionTemplate.Path
$recipe=Read-CheckedJson $gate.PrivateRootRecipe.Path
$startId=[Guid]::Parse($gate.StartOperationId)
if($startId -eq [Guid]::Empty -or $prototype.Version -ne 1 -or $prototype.Contract -cne 'FinancialLifecycleOwnerAdmission.v1' -or $prototype.FinancialLifecycleAuthorized -ne $true -or $prototype.SingleAttemptOnly -ne $true -or [Guid]::Parse($prototype.StartOperationId) -ne $startId -or $null -eq $prototype.PSObject.Properties['OwnerConfiguration'] -or $null -ne $prototype.OwnerConfiguration){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXPLICIT_SINGLE_ATTEMPT_TEMPLATE_REQUIRED'}
foreach($pair in @(@($prototype.OwnerPackage,$gate.ParentPackage),@($prototype.ChildPackage,$gate.ChildPackage),@($prototype.Profile,$gate.Profile),@($prototype.Case,$gate.Case),@($prototype.EffectPolicy,$gate.EffectPolicy))){if(-not (Same-Pin $pair[0] $pair[1])){throw 'FINANCIAL.LIFECYCLE.WRAPPER.TEMPLATE_SCOPE_CHANGED'}}
Require-Pin $prototype.InfrastructureAdmission
if(@($allPins|Where-Object{Same-Pin $_ $prototype.InfrastructureAdmission}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.INFRASTRUCTURE_PIN_NOT_IN_CLOSED_ROSTER'}
$infrastructure=Read-CheckedJson $prototype.InfrastructureAdmission.Path
if($infrastructure.Contract -cne 'FinancialPretradeOwnerAdmission.v1' -or $infrastructure.Version -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_INFRASTRUCTURE_INPUT_REQUIRED'}
foreach($pair in @(@($infrastructure.OwnerPackage,$gate.ParentPackage),@($infrastructure.ChildPackage,$gate.ChildPackage),@($infrastructure.Profile,$gate.Profile),@($infrastructure.Case,$gate.Case),@($infrastructure.EffectPolicy,$gate.EffectPolicy))){if(-not (Same-Pin $pair[0] $pair[1])){throw 'FINANCIAL.LIFECYCLE.WRAPPER.INFRASTRUCTURE_SCOPE_CHANGED'}}
$expectedRoot=Join-Path $repo ('.artifacts/w04/private/components/financial-lifecycle-'+$startId.ToString('N'))
if($recipe.Version -ne 1 -or $recipe.Contract -cne 'FinancialLifecyclePrivateRootRecipe.v1' -or $recipe.OwnerConfigurationBinding -cne 'ExactPrivateInitializerOwnerFilePin.v1' -or -not [IO.Path]::IsPathFullyQualified($recipe.ComponentRoot) -or [IO.Path]::GetFullPath($recipe.ComponentRoot) -cne $expectedRoot){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_REVIEWED_FRESH_ROOT_RECIPE_REQUIRED'}
$case=Read-CheckedJson $gate.Case.Path
if($case.caseId -cne 'SP12.MorningBull.Profit.ApplicationLifecycle.v2' -or $case.profile -cne 'ApplicationLifecycle'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.MORNING_BULL_PROFIT_ONLY'}
$parent=Read-CheckedJson $gate.ParentPackage.Path
$child=Read-CheckedJson $gate.ChildPackage.Path
if(@($parent.Files|Where-Object{Same-Pin $_ $gate.OwnerExecutable}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_SEALED_PARENT_ASSETS_REQUIRED'}
foreach($member in @($parent.Files)+@($child.Files)){if(@($allPins|Where-Object{Same-Pin $_ $member}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.COMPLETE_PACKAGE_ROSTER_REQUIRED'}}
foreach($module in @('SnapshotFinancialLifecycleLaunch','SnapshotFinancialLifecycleOwner')){if(-not $parent.AssemblySelection.$module){throw 'FINANCIAL.LIFECYCLE.WRAPPER.REQUIRED_LIFECYCLE_MODULE_MISSING'}}
if(-not $child.AssemblySelection.SnapshotFinancialLifecycleLaunch){throw 'FINANCIAL.LIFECYCLE.WRAPPER.REQUIRED_CHILD_DISPATCH_MISSING'}
if([IO.Path]::GetFullPath($gate.Wrapper.Path) -cne $PSCommandPath -or [IO.Path]::GetFullPath($gate.PostgresInitializer.Path) -cne (Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_HELPERS_REQUIRED'}
if(@($gate.Pins).Count -lt 1 -or @($gate.Pins).Count -gt 4096 -or (@($gate.Pins|ForEach-Object Bytes)|Measure-Object -Sum).Sum -gt 4294967296){throw 'FINANCIAL.LIFECYCLE.WRAPPER.CLOSED_PACKAGE_BOUND'}
$resource=Get-Content -LiteralPath $gate.Resources.Path -Raw|ConvertFrom-Json
if($resource.totalAttemptPhysicalSeconds -ne 1800 -or $resource.cleanupReservePhysicalSeconds -ne 60 -or $resource.limits.processMemoryBytes -ne 4294967296){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_FINITE_BUDGET_REQUIRED'}
if(-not $Execute){[ordered]@{ValidatedOnly=$true;InfrastructureStarted=$false;LifecycleExecuted=$false;Pins=@($gate.Pins).Count}|ConvertTo-Json;return}
if(Test-Path -LiteralPath $expectedRoot){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXISTING_ATTEMPT_WILL_NOT_BE_REUSED'}
if(Get-NetTCPConnection -State Listen -LocalPort 15432,14222 -ErrorAction SilentlyContinue){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXISTING_SERVICES_WILL_NOT_BE_REUSED'}
$root=[IO.Path]::GetFullPath($recipe.ComponentRoot)
$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'financial-lifecycle-owner-execution.json'
$process=$null;$identity=$null;$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$failure=$null;$exitCode=$null;$stopRequested=$false;$cleanupFailures=@();$ownerEvidence=$null;$safe=$false;$entered=[DateTime]::UtcNow;$timer=[Diagnostics.Stopwatch]::StartNew()
try{
 foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path $gate.ConsoleHelper.Path}
 & $gate.PostgresInitializer.Path -Action Start -ComponentRoot $root|Out-Null
 $ownerPin=[ordered]@{Path=$ownerFile;Bytes=(Get-Item -LiteralPath $ownerFile).Length;Sha256=(Get-FileHash -LiteralPath $ownerFile -Algorithm SHA256).Hash.ToLowerInvariant()}
 $runtimeAdmission=$prototype.PSObject.Copy();$runtimeAdmission.OwnerConfiguration=$ownerPin
 $runtimeAdmissionPath=Join-Path $root 'financial-lifecycle-runtime-admission.json'
 $admissionBytes=[Text.UTF8Encoding]::new($false).GetBytes(($runtimeAdmission|ConvertTo-Json -Depth 16 -Compress));$file=[IO.File]::Open($runtimeAdmissionPath,'CreateNew','Write','None');try{$file.Write($admissionBytes);$file.Flush($true)}finally{$file.Dispose()}
 $runtimeAdmissionHash=(Get-FileHash -LiteralPath $runtimeAdmissionPath -Algorithm SHA256).Hash.ToLowerInvariant()
 $start=[Diagnostics.ProcessStartInfo]::new($gate.OwnerExecutable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=Split-Path -Parent $gate.OwnerExecutable.Path;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @('--lifecycle',$runtimeAdmissionPath,$runtimeAdmissionHash,$ownerFile,$evidence)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$null=$start.Environment.Remove($key)}}
 $start.Environment['TEMP']=Join-Path $root 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];$null=[IO.Directory]::CreateDirectory($start.Environment['TEMP'])
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not $process.Start()){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_START_FAILED'}
 $identity=[ordered]@{ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$process.Path;ImageSha256=(Get-FileHash -LiteralPath $process.Path -Algorithm SHA256).Hash.ToLowerInvariant()}
 if($identity.Image -cne $gate.OwnerExecutable.Path -or $identity.ImageSha256 -cne $gate.OwnerExecutable.Sha256){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ACTUAL_OWNER_IMAGE_MISMATCH'}
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'owner.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'owner.stderr.bin'),$budget))
 while(-not $process.WaitForExit(100)){
  if(-not $stopRequested -and ($timer.Elapsed.TotalSeconds -ge $resource.totalAttemptPhysicalSeconds -or $budget.Overflow -or @($captures|Where-Object {$_.Completion.IsCompletedSuccessfully -and $_.Completion.Result.FailureCategory}).Count)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root finite physical or console bound reached');$stopRequested=$true
  }
  if($timer.Elapsed.TotalSeconds -ge ($resource.totalAttemptPhysicalSeconds+$resource.cleanupReservePhysicalSeconds+60)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_NOT_JOINED_RESOURCES_RETAINED'}
 }
 $exitCode=$process.ExitCode
 if(Test-Path -LiteralPath $evidence){$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}
 if($exitCode -ne 0){throw ('FINANCIAL.LIFECYCLE.WRAPPER.OWNER_NONZERO_EXIT: '+$exitCode)}
 if($ownerEvidence.Contract -cne 'FinancialLifecycleOwnerEvidence.v1' -or $ownerEvidence.Completed -ne $true -or $ownerEvidence.Retired -ne $true -or $ownerEvidence.Joined -ne $true -or $ownerEvidence.FinancialReconciled -ne $true -or $ownerEvidence.FinancialLifecycleExecuted -ne $true){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ACTUAL_FINANCIAL_RESULT_REQUIRED'}
 if($ownerEvidence.SafeInfrastructureStop -ne $true){throw 'FINANCIAL.LIFECYCLE.WRAPPER.AUTHENTICATED_WRITER_JOIN_REQUIRED'}
}catch{$failure=$_.Exception.Message}
finally{
 $joined=$null -eq $process -or $process.HasExited
 $console=Join-Consoles $captures
 if($console.Failure -and -not $failure){$failure=$console.Failure}
 if(-not $ownerEvidence -and (Test-Path -LiteralPath $evidence)){try{$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}catch{}}
 $safe=$joined -and $console.Joined -and (($null -eq $process) -or $ownerEvidence.SafeInfrastructureStop -eq $true)
 try{
  if(-not $safe){throw 'FINANCIAL.LIFECYCLE.WRAPPER.UNPROVEN_WRITER_JOIN_PRIVATE_RESOURCES_RETAINED'}
  if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw 'FINANCIAL.LIFECYCLE.WRAPPER.NATS_NOT_JOINED'}
  if(Test-Path -LiteralPath $ownerFile){& $gate.PostgresInitializer.Path -Action Stop -ComponentRoot $root|Out-Null}
  elseif(Test-Path -LiteralPath (Join-Path $root 'postgres/data/postmaster.pid')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.PARTIAL_INITIALIZATION_REQUIRES_OWNED_RECOVERY'}
 }catch{$cleanupFailures+=$_.Exception.Message}
 if(Test-Path -LiteralPath $root){[ordered]@{Contract='FinancialLifecycleRootInvocation.v1';Admission=$gatePath;AdmissionSha256=$AdmissionSha256;Root=$root;Owner=$identity;OwnerJoined=$joined;ExitCode=$exitCode;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;SafeInfrastructureStop=$safe;UncertainResourcesRetained=((-not $safe) -or $cleanupFailures.Count -gt 0);Failure=$failure;CleanupFailures=@($cleanupFailures);StopRequested=$stopRequested;Evidence=$evidence;PhysicalSeconds=$timer.Elapsed.TotalSeconds;DevelopmentStarted=$false;StrategyEvaluated=$ownerEvidence.FinancialLifecycleExecuted;FinancialLifecycleExecuted=$ownerEvidence.FinancialLifecycleExecuted;HappyLifecycleQualified=$false}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $root 'root-invocation.json')}
 if($process -and $joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}
}
if($failure -or $cleanupFailures.Count){throw ('Financial lifecycle invocation failed; evidence retained at '+$root+'; '+$failure+'; '+($cleanupFailures -join ', '))}
Get-Content -LiteralPath $evidence -Raw
