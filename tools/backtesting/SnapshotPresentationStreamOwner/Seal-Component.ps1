param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
$rootPath=[IO.Path]::GetFullPath($Root);$draft=Get-Content -LiteralPath (Join-Path $rootPath 'materialization-DRAFT.json') -Raw|ConvertFrom-Json
function Pin($p){$item=Get-Item -LiteralPath $p;[ordered]@{Path=$item.FullName;Bytes=$item.Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Save($p,$o){if(Test-Path -LiteralPath $p){throw 'New immutable output required'};[IO.File]::WriteAllText($p,($o|ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false));Pin $p}
foreach($role in @('owner','child')){
 $dir=Join-Path $rootPath $role;$name=if($role-eq'owner'){'SnapshotPresentationStreamOwner'}else{'SnapshotPresentationStreamInvocation'};$entry=Join-Path $dir ($name+'.dll');$resolver=[Runtime.Loader.AssemblyDependencyResolver]::new($entry);$selection=[ordered]@{};$files=@(Get-ChildItem -LiteralPath $dir -Recurse -File|Sort-Object FullName)
 foreach($p in $files|Where-Object Extension -CEQ '.dll'){try{$n=[Reflection.AssemblyName]::GetAssemblyName($p.FullName).Name}catch{continue};if($n.EndsWith('.resources',[StringComparison]::Ordinal)){continue};$selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($n));if(-not$selected){throw ('PRESENTATION.PACKAGE.UNRESOLVED.'+$n)};if($selection.Contains($n)-and$selection[$n]-cne$selected){throw 'PRESENTATION.PACKAGE.AMBIGUOUS'};$selection[$n]=$selected}
 $manifest=Save (Join-Path $dir 'runtime-presentation.json') ([ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId='NormalPresentationComponent.v1';Qualification='ComponentOnly';RuntimeVersion='11.0.1';Files=@($files|ForEach-Object{Pin $_.FullName});EntryAssembly=(Pin $entry);AssemblySelection=$selection;RuntimeIdentifier='win-x64'})
 if($role-eq'owner'){$draft.AdmissionTemplate.OwnerPackage=$manifest}else{$draft.AdmissionTemplate.ChildPackage=$manifest}
}
$admission=Save (Join-Path $rootPath 'root-admission-DRAFT.json') $draft.AdmissionTemplate
[ordered]@{Root=$rootPath;Admission=$admission}|ConvertTo-Json -Depth 5
