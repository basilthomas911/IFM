param([Parameter(Mandatory)][string]$Root,[string]$PackageName='package-v2')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
function PinNew($p){$f=Get-Item -LiteralPath $p;[ordered]@{Path=$f.FullName;Bytes=$f.Length;Sha256=(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()}}
function SaveNew($p,$v){if(Test-Path -LiteralPath $p){throw 'NEW_FILE_REQUIRED'};[IO.File]::WriteAllText($p,($v|ConvertTo-Json -Depth 60),[Text.UTF8Encoding]::new($false));PinNew $p}
$pkg=Join-Path $Root $PackageName;$entry=Join-Path $pkg 'SnapshotNormalAuditInvocation.dll';$resolver=[Runtime.Loader.AssemblyDependencyResolver]::new($entry);$selection=[ordered]@{};$files=@(Get-ChildItem -LiteralPath $pkg -Recurse -File|Sort-Object FullName)
foreach($file in $files|Where-Object Extension -CEQ '.dll'){
 try{$name=[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name}catch{continue}
 if($name.EndsWith('.resources',[StringComparison]::Ordinal)){continue}
 $selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(-not$selected){throw "NORMAL.PACKAGE.UNRESOLVED.$name"};if($selection.Contains($name)-and$selection[$name]-cne$selected){throw 'NORMAL.PACKAGE.AMBIGUOUS'};$selection[$name]=$selected
}
$baseline=Get-Content -LiteralPath (Join-Path $repo '.artifacts/sp11a/bootstrap-candidate-v11-20261219T2305528364543Z/worker/runtime-bootstrap-SnapshotDecision.json') -Raw|ConvertFrom-Json
$manifest=SaveNew (Join-Path $pkg 'runtime-component-normal-audit.json') ([ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId='NormalAuditComponent.v1';Qualification='ComponentOnly';RuntimeVersion=$baseline.RuntimeVersion;Files=@($files|ForEach-Object{PinNew $_.FullName});EntryAssembly=(PinNew $entry);AssemblySelection=$selection;RuntimeIdentifier=$baseline.RuntimeIdentifier})
$draft=Get-Content -LiteralPath (Join-Path $Root 'root-admission-DRAFT-v3.json') -Raw|ConvertFrom-Json;$draft.ConsumedPackage=$manifest;$draft.IndependentReview='Pending; new termination-supervision38 component tests pass. No normal invocation admitted.'
$draftPin=SaveNew (Join-Path $Root 'root-admission-DRAFT-v4.json') $draft
[ordered]@{Package=$manifest;Draft=$draftPin}|ConvertTo-Json -Depth 8
