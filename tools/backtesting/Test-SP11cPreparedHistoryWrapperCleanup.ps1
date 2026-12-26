$ErrorActionPreference='Stop'
$wrapper=Join-Path $PSScriptRoot 'Invoke-SP11cPreparedHistoryPrivate.ps1';$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$errors);if($errors.Count){throw ($errors|ForEach-Object Message|Out-String)}
foreach($name in @('Join-BoundedProbeConsoles','Invoke-PreparationCleanupEvidence','Require-PreparationResourceDelta')){$node=$ast.Find({param($n)$n-is[Management.Automation.Language.FunctionDefinitionAst]-and$n.Name-eq$name},$true);if(-not$node){throw 'Required actual wrapper function missing'};. ([scriptblock]::Create($node.Extent.Text))}
$results=[Collections.Generic.List[object]]::new();$recorded=[Collections.Generic.List[object]]::new()
$x=Invoke-PreparationCleanupEvidence 'OriginalFailure' {throw 'CleanupFailure'} {param($p,$c)$recorded.Add(@{Primary=$p;Cleanup=@($c)})} $true
if($x.PrimaryFailure-ne'OriginalFailure'-or$recorded[0].Primary-ne'OriginalFailure'-or$recorded[0].Cleanup[0]-ne'CleanupFailure'){throw 'Primary/cleanup regression'};$results.Add('PrimaryAndCleanupRetained')
$called=[Collections.Generic.List[string]]::new();$x=Invoke-PreparationCleanupEvidence 'OriginalFailure' {$called.Add('Cleanup')} {param($p,$c)$called.Add('Recorded')} $false
if($called.Contains('Cleanup')-or-not$called.Contains('Recorded')-or$x.CleanupFailures[0]-ne'PREPARATION.WRAPPER.UNJOINED_RESOURCES_RETAINED'){throw 'Unjoined resource retention regression'};$results.Add('UnjoinedResourcesRetained')
$x=Invoke-PreparationCleanupEvidence 'OriginalFailure' {} {throw 'CannotRecord'} $true
if($x.PrimaryFailure-ne'OriginalFailure'-or$x.CleanupFailures[0]-notlike'EvidenceWriteFailed:*'){throw 'Evidence failure masked original'};$results.Add('RecordFailureRetained')
if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path (Join-Path $PSScriptRoot 'BoundedRootConsoleCapture.cs')}
$root=Join-Path $PSScriptRoot ('../../.artifacts/sp11c/preparation-wrapper-console/'+[Guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($root)|Out-Null
$budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(8);$capture=[Ifm.Sp12RootConsoleV2.Capture]::new([IO.MemoryStream]::new([byte[]](1,2,3)),(Join-Path $root 'good.bin'),$budget)
$joined=Join-BoundedProbeConsoles @($capture) 1000
if(-not$joined.Joined-or$joined.Failure-or$joined.Evidence[0].CapturedBytes-ne3){throw 'Actual bounded console join failed'};$results.Add('ActualBoundedConsoleJoin')
$budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(2);$capture=[Ifm.Sp12RootConsoleV2.Capture]::new([IO.MemoryStream]::new([byte[]](1,2,3,4)),(Join-Path $root 'overflow.bin'),$budget);$joined=Join-BoundedProbeConsoles @($capture) 1000
if(-not$budget.Overflow-or-not$joined.Failure-or(Get-Item (Join-Path $root 'overflow.bin')).Length-gt2){throw 'Console byte cap regression'};$results.Add('ActualConsoleCap')
$original=[pscustomobject]@{profileId='Original';totalAttemptPhysicalSeconds=1800;limits=[pscustomobject]@{databasePoolConnections=64;ioTimeout=[pscustomobject]@{value=120;unit='Seconds'}}}
$actual=$original|ConvertTo-Json -Depth 10|ConvertFrom-Json;$actual.profileId='Preparation';$actual.limits.databasePoolConnections=64;Require-PreparationResourceDelta $original $actual
if($original.limits.databasePoolConnections-ne64){throw 'Original provenance was modified'};$results.Add('OriginalResourceLimitsPreserved')
$actual.limits.ioTimeout.value=121;$rejected=$false;try{Require-PreparationResourceDelta $original $actual}catch{$rejected=$_.Exception.Message-eq'PREPARATION.WRAPPER.UNEXPECTED_RESOURCE_DELTA'}
if(-not$rejected){throw 'Unexpected physical resource growth accepted'};$results.Add('ResourceGrowthRejected')
$text=Get-Content -LiteralPath $wrapper -Raw
foreach($required in @("'PreparationOwnerAdmission.v1'","'NormalPreparedHistoryComponent.v1'","totalAttemptPhysicalSeconds-ne1800",'databasePoolConnections-ne$originalResource.limits.databasePoolConnections',"'--run'","Environment.Remove","-not`$physicallySafe")){if(-not$text.Contains($required)){throw ('Missing actual production guard: '+$required)}};$results.Add('ExactRoleBudgetInvocationAndEnvironment')
[ordered]@{Schema='IFM.SP11c.PreparationWrapperGuardTests.v1';Passed=$results.Count;Failed=0;Results=$results;WrapperSha256=(Get-FileHash -LiteralPath $wrapper -Algorithm SHA256).Hash.ToLowerInvariant();InfrastructureInvoked=$false;FinancialLifecycleExecuted=$false}|ConvertTo-Json -Depth 5
