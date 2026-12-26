param([Parameter(Mandatory)][string]$BatchManifest,[Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$BatchManifestSha256,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
if(-not $ValidateOnly){throw 'DRAFT.VALIDATION_ONLY_REQUIRED'}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Pin($path){$p=[IO.Path]::GetFullPath($path,$repo);[ordered]@{Path=$p;Bytes=(Get-Item -LiteralPath $p).Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function NoLinks($path){for($p=[IO.Path]::GetFullPath($path);$p;$p=[IO.Path]::GetDirectoryName($p)){if((Test-Path -LiteralPath $p)-and((Get-Item -LiteralPath $p -Force).Attributes-band [IO.FileAttributes]::ReparsePoint)){throw 'SP10.BATCH.LINK'}}}
function Verify($pin,[long]$maximum){if(-not $pin-or $pin.Bytes-lt 1-or $pin.Bytes-gt $maximum-or $pin.Sha256-cnotmatch '^[0-9a-f]{64}$'){throw 'SP10.BATCH.PIN_SHAPE'};NoLinks $pin.Path;$actual=Pin $pin.Path;if($actual.Bytes-ne $pin.Bytes-or $actual.Sha256-cne $pin.Sha256){throw 'SP10.BATCH.PIN_CHANGED'}}
$manifestPin=Pin $BatchManifest;if($manifestPin.Bytes-gt 1048576-or $manifestPin.Sha256-cne $BatchManifestSha256){throw 'SP10.BATCH.MANIFEST_PIN'};NoLinks $manifestPin.Path
$m=Get-Content -LiteralPath $manifestPin.Path -Raw|ConvertFrom-Json
if($m.Schema-cne 'IFM.SP10.PrivateSnapshotBatch.v1'-or @($m.Cases).Count-lt 1-or @($m.Cases).Count-gt 32-or $m.MaximumControllerPhysicalSeconds-lt 1-or $m.MaximumControllerPhysicalSeconds-gt 86400-or $m.MaximumLogBytes-lt 1-or $m.MaximumLogBytes-gt 16777216){throw 'SP10.BATCH.FINITE_RECIPE'}
Verify $m.ControllerExecutable 1048576
$versionedRoot=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/sp11a'))+[IO.Path]::DirectorySeparatorChar
if(-not $m.ControllerExecutable.Path.StartsWith($versionedRoot,[StringComparison]::OrdinalIgnoreCase)-or [IO.Path]::GetFileName($m.ControllerExecutable.Path)-cne 'SnapshotControllerProbe.exe'){throw 'SP10.BATCH.VERSIONED_CONTROLLER'}
$ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if($m.MaximumBatchDiskBytes-lt 1-or $m.MaximumBatchOriginalBytes-lt 1-or $m.MaximumBatchOriginalBytes-gt $m.MaximumBatchDiskBytes){throw 'SP10.BATCH.RETENTION_RECIPE'}
$nextOriginalReserve=0L;$freeReserve=0L
foreach($case in $m.Cases){
 if($case.CaseId-cnotmatch '^[A-Za-z0-9._-]{1,80}$'-or -not $ids.Add($case.CaseId)){throw 'SP10.BATCH.CASE_ID'}
 Verify $case.Admission 1048576;Verify $case.CaseFile 33554432;Verify $case.ClockFile 1048576
 $bundle=Split-Path -Parent $case.CaseFile.Path
 if([IO.Path]::GetFileName($case.CaseFile.Path)-cne 'case.json'-or [IO.Path]::GetFileName($case.ClockFile.Path)-cne 'clock.json'-or (Split-Path -Parent $case.ClockFile.Path)-cne $bundle){throw 'SP10.BATCH.CASE_LAYOUT'}
 $gate=Get-Content -LiteralPath $case.Admission.Path -Raw|ConvertFrom-Json
 if($gate.Schema-cne 'IFM.SP11a.BootstrapAdmission.v2'-or $gate.BootstrapQualified-ne $false-or $gate.FinancialExecutionPermitted-ne $false){throw 'SP10.BATCH.ADMISSION_V2'}
 foreach($name in @('ControllerManifest','WorkerManifest','Profile','EffectPolicy','AdministrativeResources','SupervisionQualification','ControlQualification','SharedSourceQualification','ControllerEvidencePolicy')){Verify $gate.$name 16777216}
 $resource=Get-Content -LiteralPath $gate.AdministrativeResources.Path -Raw|ConvertFrom-Json
 $policy=Get-Content -LiteralPath $gate.ControllerEvidencePolicy.Path -Raw|ConvertFrom-Json
 if($policy.Schema-cne 'IFM.ControllerEvidencePolicy.v1'-or $policy.AdministrativeResourcesSha256-cne $gate.AdministrativeResources.Sha256-or $m.MaximumBatchDiskBytes-gt $resource.limits.diskBytes-or $m.MaximumBatchOriginalBytes-gt $resource.limits.originalRetentionBytes){throw 'SP10.BATCH.RETENTION_RESOURCE_IDENTITY'}
 $nextOriginalReserve=[Math]::Max($nextOriginalReserve,[long]$policy.MaximumOriginalAggregateBytes);$freeReserve=[Math]::Max($freeReserve,[long]$resource.limits.freeSpaceReserveBytes)
 $controller=Get-Content -LiteralPath $gate.ControllerManifest.Path -Raw|ConvertFrom-Json
 if(-not @($controller.Files|Where-Object {$_.Path-ceq $m.ControllerExecutable.Path-and $_.Sha256-ceq $m.ControllerExecutable.Sha256-and $_.Bytes-eq $m.ControllerExecutable.Bytes})){throw 'SP10.BATCH.CONTROLLER_ADMISSION_IDENTITY'}
 $roster=Join-Path $bundle 'source-artifacts.json'
 if(Test-Path -LiteralPath $roster){Verify $case.SourceArtifactRoster 1048576;if($case.SourceArtifactRoster.Path-cne $roster){throw 'SP10.BATCH.SOURCE_ROSTER'};$sources=@(Get-Content -LiteralPath $roster -Raw|ConvertFrom-Json);if($sources.Count-gt 128){throw 'SP10.BATCH.SOURCE_COUNT'};$total=0;foreach($source in $sources){Verify $source 1048576;$total+=$source.Bytes;if($total-gt 33554432){throw 'SP10.BATCH.SOURCE_BYTES'};if(-not $source.Path.StartsWith($bundle+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SP10.BATCH.SOURCE_SCOPE'}}}elseif($case.SourceArtifactRoster){throw 'SP10.BATCH.UNEXPECTED_ROSTER'}
}
if($ValidateOnly){[ordered]@{Schema='IFM.SP10.PrivateSnapshotDraftBatchValidation.v1';Manifest=$manifestPin;Cases=$m.Cases.Count;DraftOnly=$true;BootstrapQualified=$false;InfrastructureStarted=$false;StrategyInvoked=$false}|ConvertTo-Json -Depth 6;return}
