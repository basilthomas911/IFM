param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
$path=Join-Path $PSScriptRoot '../Invoke-SP17PrivateRecordedStream.ps1'
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Wrapper syntax invalid'}
foreach($name in @('Resolve-PresentationExitFailure','Join-BoundedProbeConsoles','Invoke-PresentationCleanupEvidence','Request-PresentationOwnerStopAndJoin')){
 $f=$ast.Find({param($n)$n-is[Management.Automation.Language.FunctionDefinitionAst]-and$n.Name-ceq$name},$true)
 if(-not$f){throw ('Missing production helper '+$name)};Invoke-Expression $f.Extent.Text
}
$checks=[Collections.Generic.List[string]]::new()
function Check($condition,$name){if(-not$condition){throw $name};$checks.Add($name)}
Check ((Resolve-PresentationExitFailure '' 2)-ceq'PRESENTATION.WRAPPER.OWNER_NONZERO_EXIT:2') 'NonzeroExitIsPrimaryFailure'
Check ((Resolve-PresentationExitFailure 'Original' 2)-ceq'Original') 'OriginalPrimaryPreserved'
Check ($null-eq(Resolve-PresentationExitFailure '' 0)) 'ZeroExitNoFailure'
$r=Invoke-PresentationCleanupEvidence 'Original' {throw 'Cleanup'} {param($p,$c)}
Check ($r.PrimaryFailure-ceq'Original'-and$r.CleanupFailures.Count-eq1) 'CleanupCannotMaskPrimary'
$script:called=$false;$r=Invoke-PresentationCleanupEvidence 'Original' {$script:called=$true} {param($p,$c)} $false
Check (-not$script:called-and$r.CleanupFailures.Count-eq1) 'UnjoinedOwnerDoesNotStopResources'
$r=Join-BoundedProbeConsoles @()
Check ($r.Joined-and-not$r.Failure) 'NoCapturesJoinTruthful'
$failed=[Threading.Tasks.Task]::FromException[object]([IO.IOException]::new('Controlled'))
$r=Join-BoundedProbeConsoles @([pscustomobject]@{Completion=$failed}) 20
Check ($r.Joined-and$r.Failure-ceq'ConsoleEvidenceIncomplete') 'FaultedConsoleCannotPass'
$parent=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()));$scope=Join-Path $parent ('ifm-sp17-wrapper-guard-'+[Guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($scope)|Out-Null
try{
 $p=[pscustomobject]@{HasExited=$false;JoinedResult=$false;Calls=0};$p|Add-Member ScriptMethod WaitForExit {param($ms)$this.Calls++;return $this.JoinedResult}
 $r=Request-PresentationOwnerStopAndJoin $p $scope 1;Check (-not$r.Joined-and$r.StopRequested-and$p.Calls-eq1-and(Test-Path -LiteralPath (Join-Path $scope 'normal-owner-stop.request'))) 'FailureRequestsStopButFalseWaitCannotClaimJoin'
 $p.JoinedResult=$true;$r=Request-PresentationOwnerStopAndJoin $p $scope 1;Check ($r.Joined-and$p.Calls-eq2) 'SameOwnedWaitResultIsObserved'
 $rejected=$false;try{Request-PresentationOwnerStopAndJoin $p $scope 60001}catch{$rejected=$true};Check $rejected 'StopWaitCannotExpandBound'
}finally{if(-not[IO.Path]::GetFullPath($scope).StartsWith($parent+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Temporary scope changed'};[IO.Directory]::Delete($scope,$true)}
[ordered]@{Schema='SP17.Wrapper.Guards.v1';Passed=$checks.Count;Checks=@($checks);ActualInfrastructureStarted=$false}|ConvertTo-Json|Set-Content -LiteralPath $Output
