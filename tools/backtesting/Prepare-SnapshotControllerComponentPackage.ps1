[CmdletBinding()]
param(
 [Parameter(Mandatory)][string]$ControllerOutput,
 [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$ExpectedControllerEntrySha256,
 [Parameter(Mandatory)][string]$WorkerManifest,
 [Parameter(Mandatory)][string]$SdkReceipt,
 [Parameter(Mandatory)][string]$Destination,
 [string]$DotnetRoot='C:\Program Files\dotnet'
)
$ErrorActionPreference='Stop'
# Preparation/static compatibility only. No builds, executable launches, sockets, migrations or strategy invocation.
function Pin([string]$Path){$resolved=[IO.Path]::GetFullPath($Path);$f=Get-Item -LiteralPath $resolved -ErrorAction Stop;[ordered]@{Path=$resolved;Bytes=$f.Length;Sha256=(Get-FileHash -LiteralPath $resolved -Algorithm SHA256).Hash.ToLowerInvariant()}}
function NoLinks([string]$Path){$cursor=[IO.Path]::GetFullPath($Path);while($cursor){if(Test-Path -LiteralPath $cursor){if(((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)-ne 0){throw 'CONTROLLER.PACKAGE.REPARSE_POINT'}};$parent=[IO.Path]::GetDirectoryName($cursor);if($parent -eq $cursor){break};$cursor=$parent}}
function Below([string]$Root,[string]$Path){$r=[IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar;$p=[IO.Path]::GetFullPath($Path);if(!$p.StartsWith($r,[StringComparison]::OrdinalIgnoreCase)){throw 'CONTROLLER.PACKAGE.OUTSIDE_OWNED_ROOT'};NoLinks $p}
function Verify($p){NoLinks $p.Path;$actual=Pin $p.Path;if($actual.Bytes -ne $p.Bytes -or $actual.Sha256 -cne $p.Sha256){throw 'CONTROLLER.PACKAGE.CHANGED_INPUT'}}
function ManagedName([string]$Path){$metadataStream=[IO.File]::OpenRead($Path);$pe=[System.Reflection.PortableExecutable.PEReader]::new($metadataStream);try{if(!$pe.HasMetadata){return $null};$reader=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe);if(!$reader.IsAssembly){return $null};return $reader.GetString($reader.GetAssemblyDefinition().Name)}finally{$pe.Dispose();$metadataStream.Dispose()}}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$artifactRoot=Join-Path $repo '.artifacts/sp11a';$target=[IO.Path]::GetFullPath($Destination);Below $artifactRoot $target
if(Test-Path -LiteralPath $target){throw 'CONTROLLER.PACKAGE.FRESH_ROOT_REQUIRED'}
$source=(Resolve-Path -LiteralPath $ControllerOutput).Path;NoLinks $source
$entrySource=Join-Path $source 'SnapshotControllerProbe.dll';$entryPin=Pin $entrySource
if($entryPin.Sha256 -cne $ExpectedControllerEntrySha256){throw 'CONTROLLER.PACKAGE.GREEN_BUILD_ENTRY_MISMATCH'}
foreach($name in @('SnapshotControllerProbe.exe','SnapshotControllerProbe.deps.json','SnapshotControllerProbe.runtimeconfig.json')){if(!(Test-Path -LiteralPath (Join-Path $source $name) -PathType Leaf)){throw ('CONTROLLER.PACKAGE.MISSING_ENTRY_ASSET:'+ $name)}}
$workerManifestPin=Pin $WorkerManifest;$worker=Get-Content -LiteralPath $WorkerManifest -Raw|ConvertFrom-Json -AsHashtable
if($worker.Version -ne 1 -or $worker.Contract -cne 'SnapshotSharedCSharp.v1' -or $worker.Qualification -cne 'ComponentOnly' -or $worker.ProfileId -cne 'SnapshotDecision.Runtime.v1' -or $worker.RuntimeIdentifier -cne [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier){throw 'CONTROLLER.PACKAGE.WORKER_BASELINE_CONTRACT'}
$workerRoot=Split-Path -Parent $workerManifestPin.Path
foreach($file in $worker.Files){Below $workerRoot $file.Path;Verify $file}
$sdkPin=Pin $SdkReceipt;$sdk=Get-Content -LiteralPath $SdkReceipt -Raw|ConvertFrom-Json -AsHashtable
$approved=@{'NATS.Client.Core'='9b9c544e06a6f9e2f90b46273b2b7d0545e4ed57b96e7d2a7790907e65e29f27';'NATS.Client.JetStream'='dbf00f49547430d954762145caed0354d454544365fdc60ebc8a8047ccf2a78c';'TomasAI.IFM.Framework.Messaging.Nats'='f4ccb05a2717fb3e39ca302eef13f1ebe598c0571f8ee9860d0809e68c02951d';'TomasAI.IFM.Application.Backtesting.CaseSupervision'='e2d0ca9df755ce87245924315065521e02b055c997b106f4b61eb6c9620e1cee'}
if($sdk.Schema -cne 'IFM.Backtesting.SP09aPinnedSdkQualification.v1' -or $sdk.Status -cne 'PassedComponentScopeOnly' -or $sdk.Scenarios -ne 25 -or $sdk.IndependentNativeJoins -ne 7 -or $sdk.PrivatePortAfterAll -ne 0){throw 'CONTROLLER.PACKAGE.SDK_QUALIFICATION_REQUIRED'}
foreach($name in $approved.Keys){if($sdk.Owners[$name] -cne $approved[$name]){throw 'CONTROLLER.PACKAGE.UNAPPROVED_SDK_OWNER'};$path=Join-Path $workerRoot ($name+'.dll');if((Pin $path).Sha256 -cne $approved[$name]){throw 'CONTROLLER.PACKAGE.WORKER_SDK_OWNER_MISMATCH'}}
$metadataStreams=@(Get-ChildItem -LiteralPath $source -File -Recurse);if($metadataStreams.Count -lt 4 -or $metadataStreams.Count -gt 4096 -or ($metadataStreams|Measure-Object Length -Sum).Sum -gt 4294967296){throw 'CONTROLLER.PACKAGE.INPUT_INVENTORY_BOUND'}
$sourcePins=@();foreach($file in $metadataStreams){Below $source $file.FullName;if($file.Length -gt 536870912){throw 'CONTROLLER.PACKAGE.INPUT_FILE_BOUND'};$sourcePins+=Pin $file.FullName}
New-Item -ItemType Directory -Path $target|Out-Null
foreach($file in $metadataStreams){$destinationFile=Join-Path $target ([IO.Path]::GetRelativePath($source,$file.FullName));New-Item -ItemType Directory -Path (Split-Path $destinationFile -Parent) -Force|Out-Null;Copy-Item -LiteralPath $file.FullName -Destination $destinationFile}
$entry=Join-Path $target 'SnapshotControllerProbe.dll';$resolver=[Runtime.Loader.AssemblyDependencyResolver]::new($entry)
$managed=@{};foreach($file in Get-ChildItem -LiteralPath $target -File -Recurse -Filter '*.dll'){$name=ManagedName $file.FullName;if($name -and !$name.EndsWith('.resources',[StringComparison]::Ordinal)){$managed[$name]=$true}}
$shared=@();foreach($name in @($managed.Keys|Sort-Object)){if($worker.AssemblySelection.ContainsKey($name)){$sourceSelected=$worker.AssemblySelection[$name];$destinationSelected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(!$destinationSelected){throw ('CONTROLLER.PACKAGE.MISSING_SELECTED_ASSET:'+ $name)};Below $target $destinationSelected;$before=Pin $destinationSelected;Copy-Item -LiteralPath $sourceSelected -Destination $destinationSelected -Force;$after=Pin $destinationSelected;if($after.Sha256 -cne (Pin $sourceSelected).Sha256){throw 'CONTROLLER.PACKAGE.SHARED_OWNER_COPY_MISMATCH'};$shared+=[ordered]@{Assembly=$name;ControllerBefore=$before;Controller=$after;Worker=(Pin $sourceSelected);SameBytes=$true}}}
foreach($name in $approved.Keys){$selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(!$selected -or (Pin $selected).Sha256 -cne $approved[$name]){throw ('CONTROLLER.PACKAGE.SDK_SELECTION_MISMATCH:'+ $name)}}
$selection=@{};foreach($name in @($managed.Keys|Sort-Object)){$selected=$resolver.ResolveAssemblyToPath([Reflection.AssemblyName]::new($name));if(!$selected){throw ('CONTROLLER.PACKAGE.UNRESOLVED_MANAGED_ASSET:'+ $name)};Below $target $selected;if((ManagedName $selected) -cne $name){throw 'CONTROLLER.PACKAGE.MANAGED_IDENTITY_MISMATCH'};$selection[$name]=$selected}
$frameworks=@{};$frameworkPins=@();$config=Get-Content -LiteralPath (Join-Path $target 'SnapshotControllerProbe.runtimeconfig.json') -Raw|ConvertFrom-Json -AsHashtable
$declared=@();if($config.runtimeOptions.frameworks){$declared=@($config.runtimeOptions.frameworks)}elseif($config.runtimeOptions.framework){$declared=@($config.runtimeOptions.framework)}else{throw 'CONTROLLER.PACKAGE.SHARED_FRAMEWORK_DECLARATION_MISSING'}
foreach($item in $declared){
 $directory=Join-Path (Join-Path (Join-Path $DotnetRoot 'shared') $item.name) $worker.RuntimeVersion
 if(!(Test-Path -LiteralPath $directory -PathType Container)){throw ('CONTROLLER.PACKAGE.EXACT_FRAMEWORK_MISSING:'+ $item.name)};NoLinks $directory
 foreach($file in Get-ChildItem -LiteralPath $directory -File){$frameworkPins+=Pin $file.FullName}
 $depsPath=Join-Path $directory ($item.name+'.deps.json');$frameworkDeps=Get-Content -LiteralPath $depsPath -Raw|ConvertFrom-Json -AsHashtable;$runtimeTarget=$frameworkDeps.runtimeTarget.name
 if(!$frameworkDeps.targets.ContainsKey($runtimeTarget)){throw 'CONTROLLER.PACKAGE.FRAMEWORK_RUNTIME_TARGET_MISSING'}
 foreach($library in $frameworkDeps.targets[$runtimeTarget].Values){if($library.runtime){foreach($asset in $library.runtime.Keys){$path=Join-Path $directory ([IO.Path]::GetFileName($asset));if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw 'CONTROLLER.PACKAGE.ACTIVATED_FRAMEWORK_ASSET_MISSING'};$name=ManagedName $path;if($name){$frameworks[$name]=$path}}}}
}
function Verify-RoleReferences($selected,$activeFrameworks,[string]$role){
 $count=0;foreach($name in @($selected.Keys|Sort-Object)){$metadataStream=[IO.File]::OpenRead($selected[$name]);$pe=[Reflection.PortableExecutable.PEReader]::new($metadataStream);try{$metadata=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe);foreach($handle in $metadata.AssemblyReferences){$reference=$metadata.GetAssemblyReference($handle);$dependency=$metadata.GetString($reference.Name);$resolved=if($selected.ContainsKey($dependency)){$selected[$dependency]}elseif($activeFrameworks.ContainsKey($dependency)){$activeFrameworks[$dependency]}else{throw ('CONTROLLER.PACKAGE.UNACTIVATED_OR_MISSING_DEPENDENCY:'+ $role+':'+$dependency)};$actual=[Reflection.AssemblyName]::GetAssemblyName($resolved);if($actual.Version -lt $reference.Version){throw ('CONTROLLER.PACKAGE.OLDER_ABI:'+ $role+':'+$dependency)};$count++}}finally{$pe.Dispose();$metadataStream.Dispose()}};return $count
}
$referenceCount=Verify-RoleReferences $selection $frameworks 'Controller'
$workerReferenceCount=Verify-RoleReferences $worker.AssemblySelection $frameworks 'WorkerValidatedInsideController'
foreach($sourcePin in $sourcePins){Verify $sourcePin};if((Pin $entry).Sha256 -cne $ExpectedControllerEntrySha256){throw 'CONTROLLER.PACKAGE.ENTRY_CHANGED_DURING_COPY'}
$provenance=[ordered]@{Version=1;Contract='SnapshotControllerComponentPackage.Provenance.v1';Role='Controller';Qualification='ComponentOnly';EntrySource=$entryPin;SourceOutput=$source;SourceFiles=$sourcePins;WorkerManifest=$workerManifestPin;SdkReceipt=$sdkPin;SdkUpstream=$sdk.ForkUpstream;SharedOwners=$shared;DeclaredFrameworks=$declared;FrameworkFiles=$frameworkPins;StaticAssemblyReferencesVerified=$referenceCount;WorkerReferencesVerifiedUnderControllerActivation=$workerReferenceCount;FrameworkResolution='ActivatedEntryRuntimeconfigAndFrameworkDepsOnly';RuntimeLoadVerificationPending=$true;LibraryRebuildPerformed=$false;ProcessesLaunched=0;StrategyInvoked=$false;BootstrapReady=$false;PreparationScript=(Pin $PSCommandPath)}
$provenance|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $target 'controller-package-provenance.json')
$files=@(Get-ChildItem -LiteralPath $target -File -Recurse|Sort-Object FullName|ForEach-Object {Pin $_.FullName});if($files.Count -gt 4096 -or ($files|ForEach-Object {$_.Bytes}|Measure-Object -Sum).Sum -gt 4294967296){throw 'CONTROLLER.PACKAGE.FINAL_INVENTORY_BOUND'}
$manifestPins=@();foreach($profileName in @('SnapshotDecision','StatefulSnapshotSequence','ApplicationLifecycle','FeedIntegration','SnapshotWorkflowResearchComparison')){$manifest=[ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId=$profileName+'.Runtime.v1';Qualification='ComponentOnly';RuntimeVersion=$worker.RuntimeVersion;Files=$files;EntryAssembly=(Pin $entry);AssemblySelection=$selection;RuntimeIdentifier=$worker.RuntimeIdentifier};$path=Join-Path $target ('runtime-package-'+$profileName+'.json');$manifest|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $path;$manifestPins+=Pin $path}
[ordered]@{Status='PreparedComponentOnly';ControllerRoot=$target;Entry=(Pin $entry);Apphost=(Pin (Join-Path $target 'SnapshotControllerProbe.exe'));Manifests=$manifestPins;SharedOwnerCount=$shared.Count;StaticAssemblyReferencesVerified=$referenceCount;Provenance=(Pin (Join-Path $target 'controller-package-provenance.json'));WorkerManifest=$workerManifestPin;ProcessesLaunched=0;StrategyInvoked=$false;BootstrapReady=$false}|ConvertTo-Json -Depth 7