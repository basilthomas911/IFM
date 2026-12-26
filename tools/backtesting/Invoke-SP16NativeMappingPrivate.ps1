param([Parameter(Mandatory)][string]$Recipe,[Parameter(Mandatory)][string]$RecipeSha256,[Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$ValidateOnly)
$ErrorActionPreference="Stop"
function Join-BoundedProbeController($Process,[int]$Milliseconds=10000){
 if($null -eq $Process){return [pscustomobject]@{Joined=$true;Failure=$null}}
 try{if($Process.HasExited){return [pscustomobject]@{Joined=$true;Failure=$null}};$Process.Kill($true);$observed=$Process.WaitForExit($Milliseconds);if(-not $observed -or -not $Process.HasExited){return [pscustomobject]@{Joined=$false;Failure='OwnedControllerJoinUncertain'}};return [pscustomobject]@{Joined=$true;Failure=$null}}
 catch{return [pscustomobject]@{Joined=$false;Failure=$_.Exception.GetType().Name}}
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
function Complete-BoundedProbeTerminal($PrimaryFailure,[bool]$ControllerJoined,[bool]$ConsolesJoined,[scriptblock]$Cleanup,[scriptblock]$Record){
 $failures=@();$retained=-not($ControllerJoined -and $ConsolesJoined)
 if($retained){$failures+='PhysicalJoinUncertainResourcesRetained'}else{try{& $Cleanup}catch{$failures+=$_.Exception.Message}}
 try{& $Record $PrimaryFailure $failures $retained}catch{$failures+='TerminalEvidenceWriteFailed: '+$_.Exception.GetType().Name}
 return [pscustomobject]@{PrimaryFailure=$PrimaryFailure;CleanupFailures=$failures;UncertainResourcesRetained=$retained}
}
function Require-MappingPin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 268435456 -or $pin.Sha256 -notmatch '^[0-9a-f]{64}$'){throw 'Exact bounded mapping file pin required'}
 for($part=$pin.Path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked path forbidden'}}
 $item=Get-Item -LiteralPath $pin.Path;if($item.Length -ne $pin.Bytes -or (Get-FileHash -LiteralPath $pin.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pin.Sha256){throw ('Mapping original pin changed: '+$pin.Path)}
}
$Recipe=[IO.Path]::GetFullPath($Recipe);$Admission=[IO.Path]::GetFullPath($Admission)
if((Get-Item -LiteralPath $Recipe).Length -gt 1048576 -or (Get-FileHash -LiteralPath $Recipe -Algorithm SHA256).Hash.ToLowerInvariant() -ne $RecipeSha256){throw 'Exact bounded recipe hash required'}
$value=Get-Content -LiteralPath $Recipe -Raw|ConvertFrom-Json
if($value.Schema -ne 'IFM.SP16.NativeMappingOnlyRecipe.v1' -or -not $value.NoActors -or -not $value.NoDatabase -or -not $value.NoStrategy -or -not $value.NoBroker -or -not $value.NoFinancialLifecycle){throw 'Explicit mapping-only recipe required'}
Require-MappingPin $value.Invocation;Require-MappingPin $value.Executable;Require-MappingPin $value.Wrapper;Require-MappingPin $value.ConsoleHelper
if([IO.Path]::GetFullPath($value.Wrapper.Path) -ne $PSCommandPath){throw "Exact original mapping wrapper required"}
if((Get-Item -LiteralPath $Admission).Length -gt 65536 -or (Get-FileHash -LiteralPath $Admission -Algorithm SHA256).Hash.ToLowerInvariant() -ne $AdmissionSha256){throw 'Exact original root admission hash required'}
$admit=Get-Content -LiteralPath $Admission -Raw|ConvertFrom-Json
if($admit.Schema -ne 'IFM.SP16.NativeMappingAdmission.v2' -or $admit.Profile -ne 'NativeMappingOnly' -or $admit.FinancialExecutionPermitted -or -not $admit.MappingComponentQualified -or $admit.NativeHistoryInitialization -ne 'EmptyNativeHistoryForMapping.v1'){throw 'Exact nonfinancial mapping admission required'}
$request=Get-Content -LiteralPath $value.Invocation.Path -Raw|ConvertFrom-Json
if($request.Pins.Count -lt 1 -or $request.Pins.Count -gt 4096 -or ($request.Pins|Measure-Object Bytes -Sum).Sum -gt 1073741824){throw 'Finite original pinned roster required'}
foreach($pin in @($request.Pins)+@($request.PhysicalProfile)){Require-MappingPin $pin}
$profile=Get-Content -LiteralPath $request.PhysicalProfile.Path -Raw|ConvertFrom-Json
if($profile.profileId -ne 'SP16.NativeMappingOnly.v1' -or $profile.totalAttemptPhysicalSeconds -ne 240 -or $profile.cleanupReservePhysicalSeconds -ne 60){throw 'Exact original finite physical profile required'}
if($ValidateOnly){[ordered]@{Schema='IFM.SP16.NativeMappingPreflight.v1';RootAdmitted=$admit.RootAdmitted;ValidatedOnly=$true;NativeStarted=$false;DatabaseAccessed=$false;StrategyEvaluated=$false;PinnedFiles=$request.Pins.Count}|ConvertTo-Json;return}
if(-not $admit.RootAdmitted){throw 'Distinct true Root admission required'}
$root=[IO.Path]::GetDirectoryName($Recipe);$terminalPath=Join-Path $root 'root-native-invocation.json';if((Test-Path -LiteralPath $terminalPath) -or (Test-Path -LiteralPath $value.Output)){throw 'One-shot new invocation/evidence required'}
$helper=$value.ConsoleHelper.Path;if(-not ('Ifm.Sp12RootConsoleV2.Capture' -as [type])){Add-Type -Path $helper}
$process=$null;$identity=$null;$captures=@();$primary=$null;$exit=$null;$held=[Collections.Generic.List[IO.FileStream]]::new();$started=[DateTime]::UtcNow
try{
 foreach($pin in @($request.Pins)+@($request.PhysicalProfile)){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 $start=[Diagnostics.ProcessStartInfo]::new($value.Executable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=$request.Request.MutableDirectory;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @($value.Invocation.Path,$value.Invocation.Sha256,$Admission,$value.Output)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$start.Environment.Remove($key)|Out-Null}}
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not $process.Start()){throw 'Owned mapping controller failed to start'}
 $identity=[ordered]@{ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$process.Path;ImageSha256=(Get-FileHash -LiteralPath $process.Path -Algorithm SHA256).Hash.ToLowerInvariant()}
 if($identity.Image -ne $value.Executable.Path -or $identity.ImageSha256 -ne $value.Executable.Sha256){throw 'Actual mapping controller identity mismatch'}
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'controller.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'controller.stderr.bin'),$budget))
 while(-not $process.WaitForExit(100)){if(([DateTime]::UtcNow-$started).TotalSeconds -gt 255 -or $budget.Overflow){throw 'Owned mapping controller physical/console budget exceeded'}}
 $exit=$process.ExitCode;if($exit -ne 0){throw ('Owned mapping controller exit '+$exit)}
}catch{$primary=[ordered]@{Category=$_.Exception.GetType().Name;Message=$_.Exception.Message}}
finally{
 $join=Join-BoundedProbeController $process 15000;$console=Join-BoundedProbeConsoles $captures 10000
 if($process -and $join.Joined){$exit=$process.ExitCode}
 $terminal=Complete-BoundedProbeTerminal $primary $join.Joined $console.Joined {
  if(Test-Path -LiteralPath $value.Output){$result=Get-Content -LiteralPath $value.Output -Raw|ConvertFrom-Json;foreach($native in $result.ActualNativeProcesses){if(Get-Process -Id $native.ProcessId -ErrorAction SilentlyContinue){throw ('Native PID remains or was reused; absence unproven: '+$native.ProcessId)}}}
 } {param($failure,$cleanupFailures,$retained)
  [ordered]@{Schema='IFM.SP16.NativeMappingRootInvocation.v1';Recipe=$Recipe;RecipeSha256=$RecipeSha256;Admission=$Admission;AdmissionSha256=$AdmissionSha256;Controller=$identity;ControllerExitCode=$exit;ControllerJoined=$join.Joined;ControllerJoinFailure=$join.Failure;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;PrimaryFailure=$failure;CleanupFailures=@($cleanupFailures);UncertainResourcesRetained=$retained;StartedUtc=$started.ToString('O');FinishedUtc=[DateTime]::UtcNow.ToString('O');DatabaseAccessed=$false;StrategyEvaluated=$false;FinancialLifecycleExecuted=$false}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $terminalPath
 }
 foreach($file in $held){$file.Dispose()};if($process -and $join.Joined){$process.Dispose()}
}
if($primary -or $console.Failure -or @($terminal.CleanupFailures).Count){throw ('Actual mapping invocation failed; original evidence retained at '+$terminalPath)}
Get-Content -LiteralPath $value.Output -Raw
