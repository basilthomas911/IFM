param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop';$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
function PinRole($path){$f=Get-Item -LiteralPath $path;[ordered]@{Path=$f.FullName;Bytes=$f.Length;Sha256=(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()}}
function NewJson($path,$value){if(Test-Path -LiteralPath $path){throw 'NEW_FILE_REQUIRED'};[IO.File]::WriteAllText($path,($value|ConvertTo-Json -Depth 80),[Text.UTF8Encoding]::new($false));PinRole $path}
$base=Join-Path $repo '.artifacts/sp11a/bootstrap-candidate-v13-20261220T0015387538112Z';$baseline=Get-Content -LiteralPath (Join-Path $base 'worker/runtime-bootstrap-SnapshotDecision.json') -Raw|ConvertFrom-Json
$roles=[ordered]@{}
foreach($role in @('owner','child')){
 $directory=Join-Path $Root $role;$entry=Join-Path $directory $(if($role-ceq'owner'){'SnapshotNormalAuditOwner.dll'}else{'SnapshotNormalAuditInvocation.dll'});$resolver=[Runtime.Loader.AssemblyDependencyResolver]::new($entry);$selection=[ordered]@{};$files=@(Get-ChildItem -LiteralPath $directory -File -Recurse|Sort-Object FullName)
 foreach($file in $files|Where-Object Extension -CEQ '.dll'){
  try{$name=[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name}catch{continue};if($name.EndsWith('.resources',[StringComparison]::Ordinal)){continue}
  $selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(-not$selected){throw ('NORMAL.PACKAGE.MISSING_SELECTION.'+$name)};$selection[$name]=$selected
 }
 $roles[$role]=NewJson (Join-Path $directory 'runtime-component-normal.json') ([ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId='NormalAuditComponent.v1';Qualification='ComponentOnly';RuntimeVersion=$baseline.RuntimeVersion;Files=@($files|ForEach-Object{PinRole $_.FullName});EntryAssembly=(PinRole $entry);AssemblySelection=$selection;RuntimeIdentifier=$baseline.RuntimeIdentifier})
}
$inputs=Join-Path $Root 'inputs';$null=New-Item -ItemType Directory -Path $inputs
$old=Get-Content -LiteralPath (Join-Path $repo '.artifacts/sp11b/normal-audit-package-v1/20261219T2358578233120Z/inputs/component-profile-v3.json') -Raw|ConvertFrom-Json
$old|Add-Member -NotePropertyName ExternalProviders -NotePropertyValue ([ordered]@{FmpEnabled=$false})
foreach($name in @($old.Sdk.Owners.PSObject.Properties.Name)){$old.Sdk.Owners.$name=PinRole (Join-Path $Root ('child/'+$name+'.dll'))}
$profile=NewJson (Join-Path $inputs 'component-profile.json') $old
$source=PinRole (Join-Path $repo '.artifacts/sp11b/normal-audit-package-v1/20261219T2358578233120Z/inputs/committed-sources.json')
$roles|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $Root 'role-pins.json')
[ordered]@{Root=$Root;Roles=$roles;Profile=$profile;Sources=$source}|ConvertTo-Json -Depth 8
