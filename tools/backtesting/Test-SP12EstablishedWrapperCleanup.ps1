$ErrorActionPreference='Stop'
$wrapper=Join-Path $PSScriptRoot 'Invoke-SP12EstablishedPostgresPrivate.ps1';$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$errors);if($errors.Count){throw 'Wrapper parser failure'}
foreach($name in @('Join-BoundedProbeController','Join-BoundedProbeConsoles','Complete-BoundedProbeTerminal')){$node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name},$true);if(-not $node){throw 'Required production function missing'};. ([scriptblock]::Create($node.Extent.Text))}
$results=[Collections.Generic.List[object]]::new()
foreach($case in @(@{Name='FalseWaitEvenIfExited';Wait=$false;Exited=$true;Expected=$false},@{Name='TrueWaitButStillAlive';Wait=$true;Exited=$false;Expected=$false},@{Name='ActualJoinedObservation';Wait=$true;Exited=$true;Expected=$true})){
 $process=[pscustomobject]@{HasExited=$false;WaitResult=$case.Wait;ExitAfterWait=$case.Exited;KillCalls=0}
 $process|Add-Member ScriptMethod Kill {param($tree)$this.KillCalls++}
 $process|Add-Member ScriptMethod WaitForExit {param($milliseconds)$this.HasExited=$this.ExitAfterWait;return $this.WaitResult}
 $join=Join-BoundedProbeController $process 1;if($join.Joined -ne $case.Expected -or $process.KillCalls -ne 1){throw ('Join regression: '+$case.Name)}
 $called=[Collections.Generic.List[string]]::new();$terminal=Complete-BoundedProbeTerminal 'OriginalFailure' $join.Joined $true {$called.Add('Cleanup')} {param($primary,$cleanup,$retained)$called.Add('Recorded:'+ $primary)}
 if((-not $case.Expected -and $called.Contains('Cleanup')) -or -not $called.Contains('Recorded:OriginalFailure')){throw 'Uncertain live owner cleanup was not fenced'};$results.Add(@{Name=$case.Name;Passed=$true;CleanupSkipped=$terminal.UncertainResourcesRetained})
}
$recorded=[Collections.Generic.List[object]]::new();$terminal=Complete-BoundedProbeTerminal 'PrimarySourceFailure' $true $true {throw 'CleanupFailure'} {param($primary,$cleanup,$retained)$recorded.Add(@{Primary=$primary;Cleanup=@($cleanup)})}
if($terminal.PrimaryFailure -ne 'PrimarySourceFailure' -or $recorded[0].Primary -ne 'PrimarySourceFailure' -or $recorded[0].Cleanup[0] -ne 'CleanupFailure'){throw 'Primary failure was masked by cleanup'};$results.Add(@{Name='PrimaryAndCleanupRetained';Passed=$true})
$terminal=Complete-BoundedProbeTerminal 'PrimarySourceFailure' $true $false {throw 'MustNotRun'} {param($primary,$cleanup,$retained)$recorded.Add($retained)}
if(-not $terminal.UncertainResourcesRetained -or $terminal.CleanupFailures[0] -ne 'PhysicalJoinUncertainResourcesRetained'){throw 'Unjoined console physical effect was ignored'};$results.Add(@{Name='ConsoleUnjoinedRetainsResources';Passed=$true})
$terminal=Complete-BoundedProbeTerminal 'PrimarySourceFailure' $true $true {} {throw 'CannotWriteEvidence'}
if($terminal.PrimaryFailure -ne 'PrimarySourceFailure' -or $terminal.CleanupFailures[0] -notlike 'TerminalEvidenceWriteFailed:*'){throw 'Evidence failure masked primary'};$results.Add(@{Name='RecordFailureDoesNotMaskPrimary';Passed=$true})
if(-not ('Ifm.Sp12RootConsoleV2.Capture' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'BoundedRootConsoleCapture.cs')}
$consoleRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('../../.artifacts/sp12/wrapper-console-bindings/'+[Guid]::NewGuid().ToString('N'))));[IO.Directory]::CreateDirectory($consoleRoot)|Out-Null
$budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576);$capture=[Ifm.Sp12RootConsoleV2.Capture]::new([IO.MemoryStream]::new([byte[]](1,2,3)),(Join-Path $consoleRoot 'stream.bin'),$budget)
$joined=Join-BoundedProbeConsoles @($capture) 1000
if(-not $joined.Joined -or $joined.Failure -or $joined.Evidence[0].CapturedBytes -ne 3 -or -not $joined.Evidence[0].EofObserved){throw 'Actual console helper/PowerShell join binding failed'};$results.Add(@{Name='ActualConsoleHelperAndShellJoin';Passed=$true})
[ordered]@{Schema='IFM.SP12.EstablishedDatabaseWrapperCleanupTests.v1';Passed=$results.Count;Failed=0;Results=$results;WrapperSha256=(Get-FileHash -LiteralPath $wrapper -Algorithm SHA256).Hash.ToLowerInvariant();InfrastructureInvoked=$false;ActualProcessInvoked=$false;FinancialLifecycleExecuted=$false}|ConvertTo-Json -Depth 8
