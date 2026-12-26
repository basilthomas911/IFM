param([Parameter(Mandatory)][string]$Recipe,[Parameter(Mandatory)][string]$RecipeSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Open-Pin($pin){
 if(-not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 268435456 -or $pin.Sha256 -notmatch '^[0-9a-f]{64}$'){throw 'SDK bounded pin required'}
 for($part=[IO.Path]::GetFullPath($pin.Path);$part;$part=[IO.Path]::GetDirectoryName($part)){if((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK linked pin forbidden'}}
 $file=[IO.File]::Open($pin.Path,'Open','Read','Read')
 try{if($file.Length -ne $pin.Bytes -or [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($file)) -ne $pin.Sha256){throw ('SDK pin changed: '+$pin.Path)};return $file}catch{$file.Dispose();throw}
}
$held=[Collections.Generic.List[IO.FileStream]]::new();$process=$null;$captures=@();$identity=$null;$primary=$null;$exit=$null;$joined=$false;$consoleJoined=$false;$actual=$null
$recipePath=[IO.Path]::GetFullPath($Recipe,$repo)
if((Get-Item -LiteralPath $recipePath).Length -gt 1048576 -or (Get-FileHash -LiteralPath $recipePath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $RecipeSha256){throw 'SDK exact recipe required'}
$r=Get-Content -LiteralPath $recipePath -Raw|ConvertFrom-Json
if($r.Schema -ne 'IFM.SP12.NativeEpochSdkRecipe.v1' -or $r.RootAdmitted -ne $false -or -not $r.NoDatabase -or -not $r.NoNats -or -not $r.NoBroker -or -not $r.NoWorkflow -or -not $r.NoFinancialActivation){throw 'SDK nonfinancial recipe required'}
$input=Get-Content -LiteralPath $r.Invocation.Path -Raw|ConvertFrom-Json
$mutable=[IO.Path]::GetFullPath($input.Request.MutableDirectory)
if(-not [IO.Path]::GetFullPath($r.Output).StartsWith($mutable+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $r.Output)){throw 'SDK fresh owned output required'}
$terminal=Join-Path $mutable 'root-native-sdk-invocation.json';$admission=Join-Path $mutable 'root-native-sdk-admission.json'
if((Test-Path -LiteralPath $terminal) -or (Test-Path -LiteralPath $admission)){throw 'SDK fresh root invocation required'}
try{
 foreach($p in @($r.Invocation,$r.Admission,$r.Executable)+@($input.Pins)+@($input.PhysicalProfile)){$held.Add((Open-Pin $p))}
 if($ValidateOnly){[ordered]@{Validated=$true;Started=$false;Pins=$held.Count}|ConvertTo-Json;return}
 $a=Get-Content -LiteralPath $r.Admission.Path -Raw|ConvertFrom-Json
 if($a.RootAdmitted -ne $false -or $a.RequestSha256 -ne $r.Invocation.Sha256 -or $a.FinancialExecutionPermitted -ne $false -or $a.Scope -ne 'NativeEpochSdkOnly'){throw 'SDK false admission required'}
 $a.RootAdmitted=$true;$a|ConvertTo-Json|Set-Content -LiteralPath $admission
 Add-Type -Path (Join-Path $PSScriptRoot 'BoundedRootConsoleCapture.cs')
 Add-Type -Path (Join-Path $PSScriptRoot 'PresentationProcessIdentityCapture.cs')
 $start=[Diagnostics.ProcessStartInfo]::new($r.Executable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=$repo;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @($r.Invocation.Path,$r.Invocation.Sha256,$admission,$r.Output)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$start.Environment.Remove($key)|Out-Null}}
 $start.Environment['TEMP']=Join-Path $mutable 'root-temp';$start.Environment['TMP']=$start.Environment['TEMP'];[IO.Directory]::CreateDirectory($start.Environment['TEMP'])|Out-Null
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;$watch=[Diagnostics.Stopwatch]::StartNew();if(-not $process.Start()){throw 'SDK controller start failed'}
 $identity=[Ifm.Sp17ProcessIdentity.PresentationProcessIdentityCapture]::Capture($process,$r.Executable.Path,$r.Executable.Sha256,5000,[Threading.CancellationToken]::None)
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $mutable 'root.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $mutable 'root.stderr.bin'),$budget))
 while(-not $process.WaitForExit(100)){if($watch.ElapsedMilliseconds -gt 300000){throw 'SDK original240s plus60s cleanup deadline'};if($budget.Overflow){throw 'SDK console limit'};if($process.PrivateMemorySize64 -gt 4294967296){throw 'SDK parent memory limit'}}
 $exit=$process.ExitCode;if($exit -ne 0){throw ('SDK controller exit '+$exit)}
 $actual=Get-Content -LiteralPath $r.Output -Raw|ConvertFrom-Json
 if(-not $actual.Passed -or $actual.FinancialLifecycleExecuted -or $actual.StrategyEvaluated -or $actual.FinancialNativeSessionOwnerQualified -or $actual.DecodedRecords -ne 20 -or -not $actual.SourceTaskJoined){throw 'SDK narrow actual result rejected'}
 foreach($child in $actual.ActualNativeProcesses){$live=Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue;if($live -and $live.StartTime.ToUniversalTime().Ticks -eq $child.StartedUtcTicks){throw 'SDK original child still live'}}
}catch{$primary=$_.Exception.ToString()}
finally{
 if($process){try{if(-not $process.HasExited){$process.Kill($true)};$joined=$process.WaitForExit(10000);if($joined){$exit=$process.ExitCode}}catch{if(-not $primary){$primary=$_.Exception.ToString()}}}
 if($captures.Count){$tasks=[Threading.Tasks.Task[]]@($captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks);try{$null=$all.Wait(5000)}catch{};if(-not $all.IsCompleted){foreach($capture in $captures){$capture.CancelAndCloseInput()};try{$null=$all.Wait(5000)}catch{}};$consoleJoined=$all.IsCompletedSuccessfully -and @($captures|Where-Object {-not $_.Completion.Result.EofObserved -or $_.Completion.Result.FailureCategory -or $_.Completion.Result.Overflow}).Count -eq 0}
 if(-not $ValidateOnly){[ordered]@{Schema='IFM.SP12.NativeEpochSdkRootInvocation.v1';Controller=$identity;ExitCode=$exit;ControllerJoined=$joined;ConsolesJoined=$consoleJoined;PrimaryFailure=$primary;ActualResult=$actual;RecipeSha256=$RecipeSha256;OriginalClusterStarted=$false;FinancialLifecycleExecuted=$false;Passed=($null -eq $primary -and $joined -and $consoleJoined -and $actual.Passed)}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath $terminal}
 if($process -and $joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}
}
if($primary -or -not $joined -or -not $consoleJoined){throw ('SDK root invocation failed; retained evidence: '+$terminal)}
Get-Content -LiteralPath $terminal -Raw
