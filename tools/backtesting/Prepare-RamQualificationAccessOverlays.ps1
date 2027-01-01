param([string]$BasePackage='D:\IFM\Backtesting\ApplicationIntegration-v24\ram-qualification-v29\package-v1\base',[string]$WorkDirectory='C:\IFMBuild\IntegrationV26\ram-w04-overlays')
$ErrorActionPreference='Stop'
$source=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if(!(Test-Path -LiteralPath "$BasePackage\SnapshotRamQualificationRunner.dll")){throw 'Fresh runner package required'}
if(Test-Path -LiteralPath $WorkDirectory){throw 'Fresh overlay work directory required'}
New-Item -ItemType Directory -Path $WorkDirectory|Out-Null
$managed=@(Get-ChildItem -LiteralPath $BasePackage -Filter '*.dll'|ForEach-Object {try{$n=[Reflection.AssemblyName]::GetAssemblyName($_.FullName);[pscustomobject]@{Path=$_.FullName;Name=$n.Name}}catch [BadImageFormatException]{}})
function Globs($dir,[string]$s){($s.Split(';')|Where-Object Length|ForEach-Object {[IO.Path]::GetFullPath((Join-Path $dir $_))}) -join ';'}
function Item($doc,$group,$type,$include,$exclude=''){$n=$doc.CreateElement($type);$n.SetAttribute('Include',$include);if($exclude){$n.SetAttribute('Exclude',$exclude)};[void]$group.AppendChild($n);$n}
$projects=@();$outputs=@{}
foreach($name in @('StorageInfraV2','ApplicationStorageInfraV2','MessagingInfraV3','Emulator')){
 $dir=Join-Path $source ('TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/'+$name)
 $original=Get-ChildItem -LiteralPath $dir -Filter '*.csproj'|Select-Object -First 1;[xml]$old=Get-Content -LiteralPath $original.FullName -Raw
 $assembly=[string](@($old.Project.PropertyGroup.AssemblyName|Where-Object {$_})[0]);$projectDir=Join-Path $WorkDirectory $name
 New-Item -ItemType Directory -Path $projectDir|Out-Null;$out=Join-Path $projectDir 'output';$project=Join-Path $projectDir 'Current.AccessOverlay.csproj'
 $doc=[xml]'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><LangVersion>14.0</LangVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems><AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath><TreatWarningsAsErrors>false</TreatWarningsAsErrors></PropertyGroup><ItemGroup /></Project>'
 foreach($kv in @{AssemblyName=$assembly;OutputPath=$out+'\'}.GetEnumerator()){$n=$doc.CreateElement($kv.Key);$n.InnerText=$kv.Value;[void]$doc.Project.PropertyGroup.AppendChild($n)}
 $g=$doc.SelectSingleNode('/Project/ItemGroup');
 $ownerProject=Join-Path $source ($assembly+'/'+$assembly+'.csproj')
 [xml]$owner=Get-Content -LiteralPath $ownerProject -Raw
 foreach($friend in $owner.Project.ItemGroup.InternalsVisibleTo){
  if(!$friend.Include){continue}
  $friendName=([string]$friend.Include).Replace('$(MSBuildProjectName)',[IO.Path]::GetFileNameWithoutExtension($ownerProject))
  if($friendName.Contains('$(')){throw 'Unresolved normal-owner friend expression'}
  $node=$doc.ImportNode($friend,$true);$node.SetAttribute('Include',$friendName);[void]$g.AppendChild($node)
 }
 foreach($u in $old.Project.ItemGroup.Using){if($u.Include){[void](Item $doc $g 'Using' ([string]$u.Include))}}
[void](Item $doc $g 'FrameworkReference' 'Microsoft.AspNetCore.App')
 foreach($c in $old.Project.ItemGroup.Compile){if($c.Include){[void](Item $doc $g 'Compile' (Globs $dir $c.Include) (Globs $dir ([string]$c.Exclude)))}}
 [void](Item $doc $g 'Compile' ($dir+'\**\*.cs') ($dir+'\obj\**;'+$dir+'\bin\**'))
 foreach($r in $managed){if($r.Name -eq $assembly){continue};$hint=$r.Path
  if($name -eq 'ApplicationStorageInfraV2' -and $r.Name -eq 'TomasAI.IFM.Framework.Storage'){$hint=$outputs['TomasAI.IFM.Framework.Storage']}
  $n=Item $doc $g 'Reference' $r.Name;$h=$doc.CreateElement('HintPath');$h.InnerText=$hint;[void]$n.AppendChild($h);$h=$doc.CreateElement('Private');$h.InnerText='false';[void]$n.AppendChild($h)
 }
 $doc.Save($project);$outputs[$assembly]=Join-Path $out ($assembly+'.dll')
 $projects+=[pscustomobject]@{Name=$name;Assembly=$assembly;OriginalProject=$original.FullName;Project=$project;Output=$outputs[$assembly]}
}
[ordered]@{Contract='RAM.W04.CurrentOverlayBuildInputs.v1';Scope='Input inventory only';Base=$BasePackage;Source=$source;Projects=$projects;References=$managed;LegacyBinReferences=$false}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $WorkDirectory 'inputs.json')
$projects|ForEach-Object { 'dotnet build "'+$_.Project+'" -c Debug --nologo -m:1 -p:UseSharedCompilation=false' }
