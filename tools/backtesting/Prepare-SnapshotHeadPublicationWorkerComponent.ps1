param([Parameter(Mandatory)][string]$PreviousWorkerManifest,[Parameter(Mandatory)][string]$ReplacementAssembly,[Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$ReplacementSha256,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
function Pin($p){[ordered]@{Path=[IO.Path]::GetFullPath($p);Bytes=(Get-Item -LiteralPath $p).Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($pin){$a=Pin $pin.Path;if($a.Bytes-ne $pin.Bytes-or $a.Sha256-cne $pin.Sha256){throw 'WORKER.DELTA.PIN_CHANGED'}}
function NoLinks($path){for($p=[IO.Path]::GetFullPath($path);$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p)-and((Get-Item -LiteralPath $p -Force).Attributes-band [IO.FileAttributes]::ReparsePoint)){throw 'WORKER.DELTA.LINK'}}}
function Relocate($v,$old,$next){if($v-is [string]){if($v.StartsWith($old+'\',[StringComparison]::OrdinalIgnoreCase)){return $next+$v.Substring($old.Length)};return $v};if($v-is [Collections.IDictionary]){$r=[ordered]@{};foreach($k in $v.Keys){$r[$k]=Relocate $v[$k] $old $next};return $r};if($v-is [Collections.IEnumerable]){return ,@($v|ForEach-Object{Relocate $_ $old $next})};return $v}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$target=[IO.Path]::GetFullPath($Destination,$repo);$allowed=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/sp11a'))+[IO.Path]::DirectorySeparatorChar
if(-not $target.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $target)){throw 'WORKER.DELTA.FRESH_OWNED_ROOT'};NoLinks $target
$previous=Pin $PreviousWorkerManifest;$old=Split-Path -Parent $previous.Path;$manifest=Get-Content -LiteralPath $previous.Path -Raw|ConvertFrom-Json -AsHashtable
if($manifest.Qualification-cne 'ComponentOnly'-or $manifest.Contract-cne 'SnapshotSharedCSharp.v1'){throw 'WORKER.DELTA.COMPONENT_REQUIRED'}
$runtime=Pin $ReplacementAssembly;NoLinks $ReplacementAssembly;if($runtime.Sha256-cne $ReplacementSha256-or [IO.Path]::GetFileName($runtime.Path)-cne 'TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll'){throw 'WORKER.DELTA.RUNTIME_PIN'}
if(-not @($manifest.Files|Where-Object {[IO.Path]::GetFileName($_.Path)-ceq 'TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.dll'}).Count){throw 'WORKER.DELTA.OWNER_NOT_SELECTED_BY_ROLE'}
foreach($file in $manifest.Files){Verify $file;NoLinks $file.Path;$relative=[IO.Path]::GetRelativePath($old,$file.Path);if($relative.StartsWith('..')-or [IO.Path]::IsPathRooted($relative)){throw 'WORKER.DELTA.SOURCE_SCOPE'}}
New-Item -ItemType Directory $target|Out-Null
foreach($file in $manifest.Files){$relative=[IO.Path]::GetRelativePath($old,$file.Path);$out=Join-Path $target $relative;New-Item -ItemType Directory -Force (Split-Path -Parent $out)|Out-Null;Copy-Item -LiteralPath $file.Path -Destination $out}
Copy-Item -LiteralPath $runtime.Path -Destination (Join-Path $target ([IO.Path]::GetFileName($runtime.Path)))
$pdb=[IO.Path]::ChangeExtension($runtime.Path,'.pdb');if((Test-Path -LiteralPath $pdb)-and(Test-Path -LiteralPath (Join-Path $target ([IO.Path]::GetFileName($pdb))))){Copy-Item -LiteralPath $pdb -Destination (Join-Path $target ([IO.Path]::GetFileName($pdb)))}
$manifests=@();foreach($name in @('SnapshotDecision','StatefulSnapshotSequence','ApplicationLifecycle','FeedIntegration','SnapshotWorkflowResearchComparison')){
 $profile=Join-Path $target "profiles/$name/profile.json";$data=Get-Content -LiteralPath $profile -Raw|ConvertFrom-Json -AsHashtable;$updated=Relocate $data $old $target;$updated|ConvertTo-Json -Depth 40|Set-Content -LiteralPath $profile
}
$files=@($manifest.Files|ForEach-Object{Pin (Join-Path $target ([IO.Path]::GetRelativePath($old,$_.Path)))})
foreach($name in @('SnapshotDecision','StatefulSnapshotSequence','ApplicationLifecycle','FeedIntegration','SnapshotWorkflowResearchComparison')){$source=Join-Path $old "runtime-package-$name.json";$data=Get-Content -LiteralPath $source -Raw|ConvertFrom-Json -AsHashtable;$updated=Relocate $data $old $target;$updated.Files=$files;$updated.EntryAssembly=Pin (Join-Path $target SnapshotWorker.dll);$path=Join-Path $target "runtime-package-$name.json";$updated|ConvertTo-Json -Depth 45 -Compress|Set-Content -LiteralPath $path;$manifests+=Pin $path}
Verify $previous;Verify $runtime
[ordered]@{Contract='SnapshotWorkerHeadPublicationOnlyDelta.v1';PreviousManifest=$previous;ReplacementAssembly=$runtime;ReplacementPersistencePdbCopied=(Test-Path -LiteralPath (Join-Path $target TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.pdb));WorkerEntryUnchanged=$true;RuntimeCoreDomainSdkUnchanged=$true;ChangedCodeOwners=@('TomasAI.IFM.Application.Backtesting.CaseControl.Persistence');ProfilePathsRelocatedOnly=$true;Manifests=$manifests;LibraryRebuildPerformed=$false;StrategyInvoked=$false}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $target head-publication-delta-provenance.json)
Write-Output $target
