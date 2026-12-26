param([Parameter(Mandatory)][string]$PreviousWorkerManifest,[Parameter(Mandatory)][string]$WorkerAssembly,[Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$WorkerSha256,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
function Pin($p){[ordered]@{Path=[IO.Path]::GetFullPath($p);Bytes=(Get-Item -LiteralPath $p).Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($pin){$a=Pin $pin.Path;if($a.Bytes-ne $pin.Bytes-or $a.Sha256-cne $pin.Sha256){throw 'WORKER.DELTA.PIN_CHANGED'}}
function NoLinks($path){for($p=[IO.Path]::GetFullPath($path);$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p)-and((Get-Item -LiteralPath $p -Force).Attributes-band [IO.FileAttributes]::ReparsePoint)){throw 'WORKER.DELTA.LINK'}}}
function Relocate($v,$old,$next){if($v-is [string]){if($v.StartsWith($old+'\',[StringComparison]::OrdinalIgnoreCase)){return $next+$v.Substring($old.Length)};return $v};if($v-is [Collections.IDictionary]){$r=[ordered]@{};foreach($k in $v.Keys){$r[$k]=Relocate $v[$k] $old $next};return $r};if($v-is [Collections.IEnumerable]){return ,@($v|ForEach-Object{Relocate $_ $old $next})};return $v}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$target=[IO.Path]::GetFullPath($Destination,$repo);$allowed=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/sp11a'))+[IO.Path]::DirectorySeparatorChar
if(-not $target.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $target)){throw 'WORKER.DELTA.FRESH_OWNED_ROOT'};NoLinks $target
$previous=Pin $PreviousWorkerManifest;$old=Split-Path -Parent $previous.Path;$manifest=Get-Content -LiteralPath $previous.Path -Raw|ConvertFrom-Json -AsHashtable
if($manifest.Qualification-cne 'ComponentOnly'-or $manifest.Contract-cne 'SnapshotSharedCSharp.v1'){throw 'WORKER.DELTA.COMPONENT_REQUIRED'}
$entry=Pin $WorkerAssembly;NoLinks $WorkerAssembly;if($entry.Sha256-cne $WorkerSha256-or [IO.Path]::GetFileName($entry.Path)-cne 'SnapshotWorker.dll'){throw 'WORKER.DELTA.ENTRY_PIN'}
foreach($file in $manifest.Files){Verify $file;NoLinks $file.Path;$relative=[IO.Path]::GetRelativePath($old,$file.Path);if($relative.StartsWith('..')-or [IO.Path]::IsPathRooted($relative)){throw 'WORKER.DELTA.SOURCE_SCOPE'}}
New-Item -ItemType Directory $target|Out-Null
foreach($file in $manifest.Files){$relative=[IO.Path]::GetRelativePath($old,$file.Path);$out=Join-Path $target $relative;New-Item -ItemType Directory -Force (Split-Path -Parent $out)|Out-Null;Copy-Item -LiteralPath $file.Path -Destination $out}
$entryAssets=@();foreach($name in @('SnapshotWorker.dll','SnapshotWorker.exe','SnapshotWorker.pdb','SnapshotWorker.deps.json','SnapshotWorker.runtimeconfig.json')){$asset=Join-Path (Split-Path -Parent $entry.Path) $name;if(Test-Path -LiteralPath $asset){$entryAssets+=Pin $asset;Copy-Item -LiteralPath $asset -Destination (Join-Path $target $name)}}
$manifests=@();foreach($name in @('SnapshotDecision','StatefulSnapshotSequence','ApplicationLifecycle','FeedIntegration','SnapshotWorkflowResearchComparison')){
 $profile=Join-Path $target "profiles/$name/profile.json";$data=Get-Content -LiteralPath $profile -Raw|ConvertFrom-Json -AsHashtable;$updated=Relocate $data $old $target
 if($name-in @('SnapshotDecision','StatefulSnapshotSequence','SnapshotWorkflowResearchComparison')){$resource=Get-Content -LiteralPath $updated.resources.path -Raw|ConvertFrom-Json;if($resource.limits.cleanupTimeout.value-lt 30){throw 'WORKER.DELTA.AUDIT_CLEANUP_BOUND'};$updated.audit.shutdownTimeoutMilliseconds=30000}
 $updated|ConvertTo-Json -Depth 40|Set-Content -LiteralPath $profile
}
$files=@($manifest.Files|ForEach-Object{Pin (Join-Path $target ([IO.Path]::GetRelativePath($old,$_.Path)))})
foreach($name in @('SnapshotDecision','StatefulSnapshotSequence','ApplicationLifecycle','FeedIntegration','SnapshotWorkflowResearchComparison')){$source=Join-Path $old "runtime-package-$name.json";$data=Get-Content -LiteralPath $source -Raw|ConvertFrom-Json -AsHashtable;$updated=Relocate $data $old $target;$updated.Files=$files;$updated.EntryAssembly=Pin (Join-Path $target SnapshotWorker.dll);$path=Join-Path $target "runtime-package-$name.json";$updated|ConvertTo-Json -Depth 45 -Compress|Set-Content -LiteralPath $path;$manifests+=Pin $path}
Verify $previous;foreach($asset in $entryAssets){Verify $asset}
[ordered]@{Contract='SnapshotWorkerPreparedEvidenceAndAuditBudgetDelta.v1';PreviousManifest=$previous;ReplacementEntry=$entry;EntryAssets=$entryAssets;RuntimeCoreDomainSdkUnchanged=$true;ChangedCodeOwners=@('SnapshotWorker');AuditShutdownProfiles=@('SnapshotDecision','StatefulSnapshotSequence','SnapshotWorkflowResearchComparison');AuditShutdownMilliseconds=30000;Manifests=$manifests;LibraryRebuildPerformed=$false;StrategyInvoked=$false}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $target worker-evidence-delta-provenance.json)
Write-Output $target
