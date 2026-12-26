param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
function PinOwned($p){$f=Get-Item -LiteralPath $p;[ordered]@{Path=$f.FullName;Bytes=$f.Length;Sha256=(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()}}
function ConvertOwned($v){ if($null-eq$v){return $null};if($v-is[Collections.IDictionary]){$r=[ordered]@{};foreach($k in $v.Keys){$r[[char]::ToUpperInvariant($k[0])+$k.Substring(1)]=ConvertOwned $v[$k]};return $r};if($v-is[Management.Automation.PSCustomObject]){$r=[ordered]@{};foreach($p in $v.PSObject.Properties){$r[[char]::ToUpperInvariant($p.Name[0])+$p.Name.Substring(1)]=ConvertOwned $p.Value};return $r};if($v-is[Collections.IEnumerable]-and$v-isnot[string]){return ,@($v|ForEach-Object{ConvertOwned $_})};return $v }
function SaveOwned($p,$v){if(Test-Path -LiteralPath $p){throw 'NEW_FILE_REQUIRED'};[IO.File]::WriteAllText($p,((ConvertOwned $v)|ConvertTo-Json -Depth 60),[Text.UTF8Encoding]::new($false));PinOwned $p}
$worker=Join-Path $repo '.artifacts/sp11a/bootstrap-candidate-v11-20261219T2305528364543Z/worker'
$baseline=Get-Content -LiteralPath (Join-Path $worker 'runtime-bootstrap-SnapshotDecision.json') -Raw|ConvertFrom-Json
$p=Get-Content -LiteralPath (Join-Path $worker 'profiles/SnapshotDecision/profile.json') -Raw|ConvertFrom-Json
$effects=SaveOwned (Join-Path $Root 'inputs/component-effects.json') ([ordered]@{Version=1;Contract='NormalAuditEffects.v1';AuditAppend=$true;AuditProjection=$true;OwnedNats=$true;StrategyEvaluation=$false;FinancialCommit=$false;NativeMarketData=$false;DevelopmentResources=$false})
$profile=SaveOwned (Join-Path $Root 'inputs/component-profile.json') ([ordered]@{Version=1;Contract='NormalAuditComponent.v1';Resources=$p.resources;EffectPolicy=$effects;Sdk=(Get-Content -LiteralPath (Join-Path $worker 'profiles/FeedIntegration/profile.json') -Raw|ConvertFrom-Json).sdk;Audit=$p.audit;Payload=$p.transportLimits;Nats=[ordered]@{DispatcherCount=1;DispatcherCapacity=32;SubscriptionCapacity=32;MaxAckPending=32;MaxMessages=32;ThresholdMessages=16};MaximumEvents=32;MaximumPolls=128;PollMilliseconds=50;MaximumArtifactBytes=67108864})
$pkg=Join-Path $Root 'package';$entry=Join-Path $pkg 'SnapshotNormalAuditInvocation.dll';$resolver=[Runtime.Loader.AssemblyDependencyResolver]::new($entry);$selection=[ordered]@{};$files=@(Get-ChildItem -LiteralPath $pkg -Recurse -File|Sort-Object FullName)
foreach($file in $files|Where-Object Extension -CEQ '.dll'){
 try{$name=[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name}catch{continue}
 if($name.EndsWith('.resources',[StringComparison]::Ordinal)){continue}
 $selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(-not$selected){throw "NORMAL.PACKAGE.UNRESOLVED.$name"}
 if($selection.Contains($name)-and$selection[$name]-cne$selected){throw 'NORMAL.PACKAGE.AMBIGUOUS'};$selection[$name]=$selected
}
$manifest=SaveOwned (Join-Path $pkg 'runtime-component-normal-audit.json') ([ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId='NormalAuditComponent.v1';Qualification='ComponentOnly';RuntimeVersion=$baseline.RuntimeVersion;Files=@($files|ForEach-Object{PinOwned $_.FullName});EntryAssembly=(PinOwned $entry);AssemblySelection=$selection;RuntimeIdentifier=$baseline.RuntimeIdentifier})
$artifact=PinOwned (Join-Path $Root 'inputs/committed-sources.json')
$draft=SaveOwned (Join-Path $Root 'root-admission-DRAFT.json') ([ordered]@{Schema='IFM.SP11b.NormalAuditAdmissionDraft.v1';RootAdmitted=$false;ComponentProfile=$profile;ConsumedPackage=$manifest;CommittedSources=$artifact;RequiredOriginalBudget='Fresh controller-owned original AttemptBudgetIdentity, never reset by driver';RequiredRuntimeBindings='Fresh W04-owned PG127.0.0.1:15432/NATS127.0.0.1:14222, distinct namespace/principals; derive real RuntimeBindingRequest/provision receipt';RequiredCredentials='Normal Development/Production credential variables injected privately, no Development resource access';IndependentReview='Pending';StrategyEvaluationPermitted=$false;FinancialExecutionPermitted=$false;InvocationContract='NormalAuditInvocation.v1';Command='SnapshotNormalAuditInvocation.exe --execute <Root-admitted-manifest> <exactSHA> <NEW-evidence>'})
[ordered]@{Root=$Root;Manifest=$manifest;Profile=$profile;Draft=$draft;Files=$files.Count}|ConvertTo-Json -Depth 8
