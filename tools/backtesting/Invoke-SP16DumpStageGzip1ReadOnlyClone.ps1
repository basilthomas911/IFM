param([switch]$ValidateOnly)
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$clone=Join-Path $repo '.artifacts/sp16/source-v2-dump-readonly-inspection-v1'
$source=Join-Path $repo '.artifacts/w04/private/components/sp16-source-journal-b882045efeef4d04ac77a74b853f69a9'
$originalOwner=Get-Content (Join-Path $source 'postgres-owner.json') -Raw | ConvertFrom-Json
$originalPins=Get-Content (Join-Path $clone 'source-copy-pins.json') -Raw | ConvertFrom-Json
$seal=(Get-Content (Join-Path $repo '.artifacts/sp16/dump-stage-gzip1-diagnostic-v1/latest-seal-path.txt') -Raw).Trim()
$tool=Join-Path $seal 'tool/SnapshotDumpStageProbeGzip1.exe'
function Pin($p){$i=Get-Item -LiteralPath $p;@{Path=$i.FullName;Length=$i.Length;Sha256=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}}
function VerifyOriginal(){foreach($p in $originalPins){$actual=Pin (Join-Path $originalOwner.DataDirectory $p.RelativePath);if($actual.Length -ne $p.Bytes -or $actual.Sha256 -ne $p.Sha256){throw 'DUMP.CLONE.ORIGINAL_FILE_CHANGED'}};$actualCount=@(Get-ChildItem -LiteralPath $originalOwner.DataDirectory -File -Recurse).Count;if($actualCount -ne $originalPins.Count){throw 'DUMP.CLONE.ORIGINAL_ROSTER_CHANGED'};return $actualCount}
$verified=VerifyOriginal
if($verified -ne 1462){throw 'Exact1462 original source files required'}
if($ValidateOnly){Write-Output "Validated actual stopped-source pins=$verified; no infrastructure started";exit 0}
if(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object LocalPort -in @(15432,14222)){throw 'Private infrastructure not free'}
$out=Join-Path $clone ('diagnostic-'+[guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Path $out | Out-Null
$data=Join-Path $clone 'postgres-data';$bin=Split-Path $originalOwner.ExecutablePath -Parent;$ctl=Join-Path $bin 'pg_ctl.exe';$dump=Join-Path $bin 'pg_dump.exe'
if(Test-Path (Join-Path $data 'postmaster.pid')){throw 'DUMP.CLONE.STOPPED_PID_FILE_REQUIRED_ABSENT'}
$primary=$null;$cleanup=@();$pg=$null;$pgIdentity=$null;$child=$null;$started=$false;$startedNs=[DateTimeOffset]::UtcNow
function RunHidden($exe,$arguments,$name,$seconds){$so=Join-Path $out ($name+'.stdout');$se=Join-Path $out ($name+'.stderr');$p=Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $so -RedirectStandardError $se;$at=[Diagnostics.Stopwatch]::StartNew();while(!$p.WaitForExit(100)){if($at.Elapsed.TotalSeconds -gt $seconds -or (Get-Item $so).Length -gt 1048576 -or (Get-Item $se).Length -gt 1048576){$p.Kill($true);$p.WaitForExit();throw "DUMP.CLONE.$name.BOUNDED_PROCESS_FAILURE"}};if($p.ExitCode -ne 0){throw "DUMP.CLONE.$name.EXIT_$($p.ExitCode)"};return $p}
try{
 $null=RunHidden $ctl @('start','-D',('"'+$data+'"'),'-l',('"'+(Join-Path $out 'server.log')+'"'),'-o','"-h 127.0.0.1 -p 15432 -c default_transaction_read_only=on"','-w','-t','30') 'pg-start' 35
 $started=$true;$pgId=[int](Get-Content (Join-Path $data 'postmaster.pid') -TotalCount 1);$pg=Get-Process -Id $pgId
 if([IO.Path]::GetFullPath($pg.MainModule.FileName) -ne [IO.Path]::GetFullPath($originalOwner.ExecutablePath)){throw 'DUMP.CLONE.POSTMASTER_IMAGE'}
 $pgIdentity=@{ProcessId=$pg.Id;StartedUtcTicks=$pg.StartTime.ToUniversalTime().Ticks;ExecutablePath=$pg.MainModule.FileName}
 $dbReceipt=Get-Content (Join-Path $source 'claims/owned-backends/4cee1c417dee4cf38c3684b2652c123e/database-created.observed.json') -Raw | ConvertFrom-Json
 $request=@{Schema='IFM.SP16.ReadOnlyCloneDumpDiagnosticRequest.v1';OwnedCloneRoot=$clone;CloneDataDirectory=$data;OriginalDataDirectory=$originalOwner.DataDirectory;OutputDirectory=(Join-Path $out 'tool-output');AdministratorSecretFile=$originalOwner.AdministratorSecretFile;Administrator=$originalOwner.Administrator;Database=$dbReceipt.Facts.database;ExpectedSystemIdentifier=$originalOwner.PostgresSystemIdentifier;ExpectedDatabaseMarker=$dbReceipt.Facts.ownerMarker;Postgres=$pgIdentity;PgDump=(Pin $dump);OriginalCopyReceipt=(Pin (Join-Path $clone 'source-copy-pins.json'))}
 $requestPath=Join-Path $out 'request.json';$request|ConvertTo-Json -Depth 20|Set-Content -LiteralPath $requestPath -Encoding utf8NoBOM
 $pins=@(Get-ChildItem -LiteralPath (Join-Path $seal 'tool') -File -Recurse|ForEach-Object {Pin $_.FullName})+@((Pin $dump),(Pin $originalOwner.ExecutablePath),(Pin (Join-Path $clone 'source-copy-pins.json')),(Pin $requestPath))
 $admission=@{Schema='IFM.SP16.ReadOnlyCloneDumpDiagnosticAdmission.v1';Admitted=$true;RequestSha256=(Pin $requestPath).Sha256;Pins=$pins;DiagnosticOnly=$true;PerModeDeadlineSeconds=30;FinancialExecutionAllowed=$false;Authorization='Root delegated actual readonly clone diagnostic after INFRA_FREE; original never start'}
 $admissionPath=Join-Path $out 'root-delegated-admission.json';$admission|ConvertTo-Json -Depth 20|Set-Content -LiteralPath $admissionPath -Encoding utf8NoBOM
 $child=RunHidden $tool @(('"'+$requestPath+'"'),(Pin $requestPath).Sha256,('"'+$admissionPath+'"'),(Pin $admissionPath).Sha256) 'dump-probe' 95
}catch{$primary=$_.Exception.ToString()}
finally{
 if($started -or (Test-Path (Join-Path $data 'postmaster.pid'))){try{$null=RunHidden $ctl @('stop','-D',('"'+$data+'"'),'-m','fast','-w','-t','30') 'pg-stop' 35}catch{$cleanup+=$_.Exception.ToString()}}
 try{$after=VerifyOriginal}catch{$cleanup+=$_.Exception.ToString();$after=0}
 $listeners=@(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue|Where-Object LocalPort -in @(15432,14222)|Select-Object LocalAddress,LocalPort,OwningProcess)
 $pgAbsent=$null -eq $pg -or $null -eq (Get-Process -Id $pg.Id -ErrorAction SilentlyContinue)
 $receipt=@{Schema='IFM.SP16.DelegatedReadOnlyCloneDumpInvocation.v1';StartedAtUtc=$startedNs;FinishedAtUtc=[DateTimeOffset]::UtcNow;PrimaryFailure=$primary;CleanupFailures=$cleanup;Postgres=$pgIdentity;ClonePostgresAbsent=$pgAbsent;PrivateListeners=$listeners;OriginalFilesUnchanged=$after;OriginalDataStarted=$false;NatsStarted=$false;BusinessOrStrategyStarted=$false;FinancialExecutionAllowed=$false;Wrapper=(Pin $PSCommandPath);ComponentQualification=(Pin (Join-Path $seal 'qualification.json'));ActualOutputDirectory=$out}
 $receipt|ConvertTo-Json -Depth 20|Set-Content -LiteralPath (Join-Path $out 'delegated-invocation.json') -Encoding utf8NoBOM
 Write-Output $out
}
if($primary -or $cleanup.Count -or !$pgAbsent -or $listeners.Count -or $after -ne 1462){exit 2}
