param([Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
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
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Require-Pin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Length -lt 1 -or $pin.Length -gt 268435456 -or $pin.Sha256 -notmatch '^[0-9a-f]{64}$'){throw 'Bounded probe file pin required'}
 $path=[IO.Path]::GetFullPath($pin.Path)
 for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked admitted path forbidden'}}
 $item=Get-Item -LiteralPath $path
 if($item.PSIsContainer -or $item.Length -ne $pin.Length -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pin.Sha256){throw ('Bounded probe pin changed: '+$path)}
}
$admissionPath=[IO.Path]::GetFullPath($Admission,$repo)
if((Get-FileHash -LiteralPath $admissionPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $AdmissionSha256){throw 'Exact root admission hash required'}
if((Get-Item -LiteralPath $admissionPath).Length -gt 1048576){throw 'Admission byte limit'}
$value=Get-Content -LiteralPath $admissionPath -Raw|ConvertFrom-Json
if($value.Schema -ne 'IFM.SP16.NativeJournalRootAdmission.v1' -or $value.MaximumPrivateBytes -ne 4294967296 -or $value.MaximumProbeMilliseconds -ne 240000 -or $value.MaximumControllerMilliseconds -ne 300000 -or $value.MaximumInfrastructureMilliseconds -ne 420000 -or $value.MaximumConsoleBytes -ne 1048576 -or $value.ConsoleJoinMilliseconds -ne 10000 -or $value.CleanupReserveMilliseconds -ne 60000){throw 'Exact finite nonfinancial component policy required'}
if($value.FinancialProfileEnabled -ne $false -or $value.DevelopmentStarted -ne $false -or $value.StrategyEvaluationAllowed -ne $false){throw 'Financial, development and strategy admission forbidden'}
if(@($value.Pins).Count -lt 1 -or @($value.Pins).Count -gt 4096){throw 'Finite original pin roster required'}
if((@($value.Pins|ForEach-Object Length)|Measure-Object -Sum).Sum -gt 1073741824){throw 'Pinned bytes limit'}
foreach($pin in @($value.Pins)+@($value.ProbeAssembly,$value.SourceQualification,$value.ControllerExecutable,$value.Wrapper,$value.PrivatePostgresHelper,$value.ConsoleHelper,$value.NativeInvocation,$value.Calibration,$value.NormalComponentProfile,$value.NatsExecutable,$value.ConsoleSignal)+@($value.ConsoleDependencies)){Require-Pin $pin}
if([IO.Path]::GetFullPath($value.Wrapper.Path) -ne $PSCommandPath -or [IO.Path]::GetFullPath($value.PrivatePostgresHelper.Path) -ne [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1'))){throw 'Original root wrapper/helper required'}
if($ValidateOnly){[ordered]@{Schema='IFM.SP16.NativeJournalPreflight.v1';Admitted=$value.Admitted;ValidatedOnly=$true;InfrastructureStarted=$false;DatabaseAccessed=$false;FinancialLifecycleExecuted=$false;Pins=@($value.Pins).Count}|ConvertTo-Json;return}
if($value.Admitted -ne $true){throw 'Root must author a distinct true admission before invocation'}
if(Get-NetTCPConnection -State Listen -LocalPort 15432,14222 -ErrorAction SilentlyContinue){throw 'Private fixture port is occupied; existing services will not be reused'}
$component=[IO.Path]::GetFullPath((Join-Path $repo ('.artifacts/w04/private/components/sp16-source-journal-'+[Guid]::NewGuid().ToString('N'))))
$allowed=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/w04/private/components'))+[IO.Path]::DirectorySeparatorChar
if(-not $component.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $component)){throw 'Fresh owned component root required'}
$owner=Join-Path $component 'postgres-owner.json';$output=Join-Path $component 'native-journal-evidence.json';$process=$null;$exit=$null;$identity=$null;$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$started=[DateTime]::UtcNow;$primary=$null;$primaryRecord=$null;$terminal=$null
try{
 foreach($pin in $value.Pins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not ('Ifm.Sp12RootConsoleV2.Capture' -as [type])){Add-Type -Path $value.ConsoleHelper.Path}
 & $value.PrivatePostgresHelper.Path -Action Start -ComponentRoot $component | Out-Null
 $elapsed=([DateTime]::UtcNow-$started).TotalMilliseconds;$remaining=[Math]::Min($value.MaximumControllerMilliseconds,$value.MaximumInfrastructureMilliseconds-$elapsed-$value.CleanupReserveMilliseconds)
 if($remaining -lt 30000){throw 'Private setup exhausted the finite controller and cleanup reserve'}
 $start=[Diagnostics.ProcessStartInfo]::new($value.ControllerExecutable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=$repo;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @($owner,$output,$admissionPath,$AdmissionSha256)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$start.Environment.Remove($key)|Out-Null}}
 $start.Environment['TEMP']=Join-Path $component 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];[IO.Directory]::CreateDirectory($start.Environment['TEMP'])|Out-Null
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not $process.Start()){throw 'Owned source controller failed to start'}
 $identity=[ordered]@{ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$process.Path;ImageSha256=(Get-FileHash -LiteralPath $process.Path -Algorithm SHA256).Hash.ToLowerInvariant()}
 if($identity.Image -ne $value.ControllerExecutable.Path -or $identity.ImageSha256 -ne $value.ControllerExecutable.Sha256){throw 'Owned controller image identity changed'}
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new($value.MaximumConsoleBytes)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $component 'controller.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $component 'controller.stderr.bin'),$budget))
 $running=[Diagnostics.Stopwatch]::StartNew()
 while(-not $process.WaitForExit(100)){
  if($running.ElapsedMilliseconds -ge $remaining){throw 'Owned source controller physical deadline exceeded'}
  if($budget.Overflow){throw 'Owned source controller console byte cap exceeded'}
  foreach($capture in $captures){if($capture.Completion.IsCompletedSuccessfully -and $capture.Completion.Result.FailureCategory){throw 'Owned source controller console capture failed'}}
 }
 $exit=$process.ExitCode;if($exit -ne 0){throw ('Owned nonfinancial source controller exit '+$exit)}
}catch{$primaryRecord=$_;$primary=[ordered]@{Category=$_.Exception.GetType().Name;Message=$_.Exception.Message;ErrorId=$_.FullyQualifiedErrorId}}
finally{
 $join=Join-BoundedProbeController $process 10000
 $console=Join-BoundedProbeConsoles $captures $value.ConsoleJoinMilliseconds
 if($process -and $join.Joined){try{$exit=$process.ExitCode}catch{}}
 if($join.Failure -and -not $primary){$primary=[ordered]@{Category='PhysicalJoin';Message=$join.Failure}}
 if($console.Failure -and -not $primary){$primary=[ordered]@{Category='ConsoleCapture';Message=$console.Failure}}
 try{
  $terminal=Complete-BoundedProbeTerminal $primary $join.Joined $console.Joined {
   if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw 'Source NATS join unproven; resources retained'}
   if(Test-Path -LiteralPath $owner){& $value.PrivatePostgresHelper.Path -Action Stop -ComponentRoot $component | Out-Null}
   elseif(Test-Path -LiteralPath (Join-Path $component 'postgres/data/postmaster.pid')){
    Require-Pin $value.PostgresExecutable;Require-Pin $value.PostgresControlExecutable
    $data=[IO.Path]::GetFullPath((Join-Path $component 'postgres/data'));$lines=Get-Content -LiteralPath (Join-Path $data 'postmaster.pid');$ownedPid=[int]$lines[0];$owned=Get-Process -Id $ownedPid -ErrorAction Stop
    if($lines.Count -lt 2 -or [IO.Path]::GetFullPath($lines[1]) -ne $data -or [IO.Path]::GetFullPath($owned.Path) -ne [IO.Path]::GetFullPath($value.PostgresExecutable.Path) -or $owned.StartTime.ToUniversalTime() -lt $started){throw 'Partial initialization process ownership is unproven'}
    $stop=[Diagnostics.ProcessStartInfo]::new($value.PostgresControlExecutable.Path);$stop.UseShellExecute=$false;$stop.CreateNoWindow=$true;foreach($arg in @('-D',$data,'-m','fast','-w','stop')){$stop.ArgumentList.Add($arg)};$stopped=[Diagnostics.Process]::Start($stop)
    try{if(-not $stopped.WaitForExit(30000) -or $stopped.ExitCode -ne 0 -or (Test-Path -LiteralPath (Join-Path $data 'postmaster.pid')) -or (Get-NetTCPConnection -State Listen -LocalPort 15432 -ErrorAction SilentlyContinue)){throw 'Partial initialization shutdown was not joined'}}finally{$stopped.Dispose()}
   }
  } {param($failure,$cleanupFailures,$retained)
   if(Test-Path -LiteralPath $component){[ordered]@{Schema='IFM.SP16.NativeJournalRootInvocation.v2';AdmissionPath=$admissionPath;AdmissionSha256=$AdmissionSha256;ComponentRoot=$component;Controller=$identity;ControllerExitCode=$exit;ControllerJoined=$join.Joined;ControllerJoinFailure=$join.Failure;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;PrimaryFailure=$failure;CleanupFailures=@($cleanupFailures);UncertainResourcesRetained=$retained;StartedUtc=$started.ToString('O');FinishedUtc=[DateTime]::UtcNow.ToString('O');FinancialLifecycleExecuted=$false;DevelopmentStarted=$false;StrategyEvaluated=$false;OriginalClusterUsed=$false}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $component 'root-invocation.json')}
  }
 }finally{if($process -and $join.Joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}}
}
if($primaryRecord){throw $primaryRecord}
if($primary -or @($terminal.CleanupFailures).Count){throw ('Owned source component failed; primary and cleanup evidence retained: '+$component)}
$sourceEvidence=Get-Item -LiteralPath $output
[ordered]@{Schema='IFM.SP16.NativeJournalRootSummary.v1';ComponentRoot=$component;EvidencePath=$output;EvidenceBytes=$sourceEvidence.Length;EvidenceSha256=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant();ControllerExitCode=$exit;ActualSourceAcceptanceQualified=$false;FinancialLifecycleExecuted=$false;DevelopmentStarted=$false}|ConvertTo-Json
