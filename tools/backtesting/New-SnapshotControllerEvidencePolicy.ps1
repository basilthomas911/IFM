param([Parameter(Mandatory)][string]$AdministrativeResources,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$resourcePath=[IO.Path]::GetFullPath($AdministrativeResources);$destinationPath=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $destinationPath){throw 'Evidence policy destination must be new'}
$r=Get-Content -LiteralPath $resourcePath -Raw|ConvertFrom-Json
if($r.schemaVersion-ne 1){throw 'Unsupported resource schema'}
$p=[ordered]@{Schema='IFM.ControllerEvidencePolicy.v1';AdministrativeResourcesSha256=(Get-FileHash -LiteralPath $resourcePath -Algorithm SHA256).Hash.ToLowerInvariant();MaxRowsPerTable=4096;MaxTotalRows=16384;MaxObservationPayloadBytes=134217728;ObservationTimeoutSeconds=30;MaxTables=64;MaxDiagnostics=128;MaximumOriginalBytes=268435456;MaximumOriginalAggregateBytes=1073741824;BaseMemoryReserveBytes=1073741824;ArchiveRetentionReserveBytes=2147483648}
if(12*$p.MaxObservationPayloadBytes+3*$p.MaximumOriginalBytes+$p.BaseMemoryReserveBytes-gt $r.limits.processMemoryBytes){throw 'Insufficient declared memory reserve'}
if($p.MaximumOriginalAggregateBytes+$p.ArchiveRetentionReserveBytes-gt $r.limits.originalRetentionBytes){throw 'Insufficient declared original retention'}
if($p.ObservationTimeoutSeconds-gt $r.limits.ioTimeout.value-or $p.ObservationTimeoutSeconds-gt $r.limits.phaseTimeout.value){throw 'Insufficient physical observation budget'}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destinationPath))|Out-Null
[IO.File]::WriteAllText($destinationPath,($p|ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
[ordered]@{Path=$destinationPath;Bytes=(Get-Item -LiteralPath $destinationPath).Length;Sha256=(Get-FileHash -LiteralPath $destinationPath -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json
