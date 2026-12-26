param([Parameter(Mandatory)][string]$ComponentRoot,[switch]$EvidenceOnly)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$root=[IO.Path]::GetFullPath($ComponentRoot,$repo)
$allowed=(Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-')
if(-not $root.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Exact failed F3 private scope required'}
$retained=Get-Content (Join-Path $root 'pretrade-owner-execution.json.retained.json') -Raw|ConvertFrom-Json
function One([string]$name){$v=@(Get-ChildItem -LiteralPath $root -Recurse -File -Filter $name);if($v.Count -ne 1){throw ('One original '+$name+' required')};$v[0].FullName}
$failurePath=One 'pretrade-failure.json';$cleanupPath=One 'pretrade-cleanup-failed.json';$launchPath=One 'actual-launch.json';$envelopePath=One 'envelope.json';$preparedPath=One 'backend-prepared.receipt.json'
$f=Get-Content $failurePath -Raw|ConvertFrom-Json;$cleanup=Get-Content $cleanupPath -Raw|ConvertFrom-Json;$launch=Get-Content $launchPath -Raw|ConvertFrom-Json;$e=Get-Content $envelopePath -Raw|ConvertFrom-Json;$b=Get-Content $preparedPath -Raw|ConvertFrom-Json;$pg=Get-Content (Join-Path $root 'postgres-owner.json') -Raw|ConvertFrom-Json
if($root -cne (Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-bde1d081771e4d32a12b797ada15931c')){throw 'Exact reviewed unentered-bootstrap scope required'}
if($f.Phase -ne 'ActualSetup' -or -not $f.OriginalsRetained -or $f.Failure -notmatch 'ACCESS.UNDECLARED' -or $f.Failure -notmatch 'FinancialAggregateBootstrap.cs:line 31' -or $cleanup.Failure -notmatch 'EM.RECOVERY.CURRENT_OWNER_REQUIRED'){throw 'Exact failed native startup before financial actor setup required'}
if($f.Subject.RunId -ne $e.Subject.RunId -or $f.Subject.Generation -ne $e.Subject.ControlGeneration -or $f.WorkerToken -ne $e.Worker.WorkerToken -or $retained.State.Current.RunId -ne $e.Subject.RunId -or $retained.State.Current.Generation -ne $e.Subject.ControlGeneration -or $retained.State.Current.Phase -ne 'Terminal'){throw 'Exact closed original controller required'}
foreach($name in @('pretrade-actual-startup.json','pretrade-before-financial.json','pretrade-result.json','emulator-ledger.json')){if(@(Get-ChildItem -LiteralPath $root -Recurse -File -Filter $name).Count){throw ('Bootstrap evidence present: '+$name)}}
function Require-Process($id){$p=Get-Process -Id $id.ProcessId -ErrorAction Stop;$null=$p.SafeHandle;$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $id.ExecutablePath -or (Get-FileHash -LiteralPath $p.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $id.ExecutableSha256){throw 'Original process identity mismatch'};return $p}
$controller=Require-Process $retained.OriginalController;$child=Require-Process $launch;$null=Require-Process $b.NatsProcessIdentity;$null=Require-Process $pg
if($b.PostgresDatabase -notmatch '^ifm_backtest_[a-f0-9]{32}$' -or $b.RuntimePrincipal -notmatch '^ifm_bt_rt_[a-f0-9]{32}$'){throw 'Exact owned database/principal required'}
$out=Join-Path $root ('operator-quiescence-'+[Guid]::NewGuid().ToString('N'));$null=[IO.Directory]::CreateDirectory($out)
function Pin([string]$path){$i=Get-Item -LiteralPath $path;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify-Pin($pin){$v=Pin $pin.Path;if($v.Bytes -ne $pin.Bytes -or $v.Sha256 -cne $pin.Sha256){throw 'Reviewed file pin changed'}}
$gate=Get-Content (Join-Path $repo '.artifacts/f3-root/pretrade-packet-v13/owner-admission-reviewed.json') -Raw|ConvertFrom-Json
$review=Get-Content (Join-Path $repo '.artifacts/f3-root/pretrade-packet-v13/root-launch-reviewed.json') -Raw|ConvertFrom-Json
Verify-Pin $review.OwnerAdmission;Verify-Pin $gate.ChildPackage;Verify-Pin $gate.OwnerPackage
if(-not $review.RootAdmitted -or $review.LifecycleAllowed -or $review.OrderSubmissionAllowed -or $review.StrategyEvaluationAllowed -or $review.DevelopmentAllowed -or $e.Worker.Package.Sha256 -ne $gate.ChildPackage.Sha256 -or $e.AdapterPackage.Sha256 -ne $gate.ChildPackage.Sha256){throw 'Exact reviewed pretrade packages required'}
foreach($packagePin in @($gate.ChildPackage,$gate.OwnerPackage)){$package=Get-Content $packagePin.Path -Raw|ConvertFrom-Json;foreach($file in $package.Files){Verify-Pin $file}}
if($launch.ProcessId -ne $f.Actual.ProcessId -or $launch.ProcessStartedUtcTicks -ne $f.Actual.ProcessStartedUtcTicks -or $launch.ExecutablePath -ne $f.Actual.ExecutablePath -or $launch.ExecutableSha256 -ne $f.Actual.ExecutableSha256){throw 'Original child identity mismatch'}
Verify-Pin $e.NativeRecipe;$nativeRecipe=Get-Content $e.NativeRecipe.Path -Raw|ConvertFrom-Json;Verify-Pin $nativeRecipe.NativeExecutable
$nativePath=[IO.Path]::GetFullPath($nativeRecipe.NativeExecutable.Path)
$nativeObservedPath=One 'market-data-process.json';$nativeObserved=Get-Content -LiteralPath $nativeObservedPath -Raw|ConvertFrom-Json
if($nativeObserved.RunId -ne $e.Subject.RunId -or $nativeObserved.Generation -ne $e.Subject.ControlGeneration -or $nativeObserved.Controller.ProcessId -ne $launch.ProcessId -or $nativeObserved.Controller.StartedUtcTicks -ne $launch.ProcessStartedUtcTicks -or $nativeObserved.Worker.ExecutablePath -ne $nativePath -or $nativeObserved.ExecutableSha256 -ne $nativeRecipe.NativeExecutable.Sha256 -or -not $nativeObserved.ProviderFree){throw 'Exact original provider-free native process evidence required'}
$nativeId=[pscustomobject]@{ProcessId=$nativeObserved.Worker.ProcessId;StartedUtcTicks=$nativeObserved.Worker.StartedUtcTicks;ExecutablePath=$nativePath;ExecutableSha256=$nativeObserved.ExecutableSha256};$nativeProcess=Require-Process $nativeId
$bin=Split-Path -Parent $gate.Infrastructure.PostgresDump.Path
foreach($name in @('psql.exe','pg_dump.exe','pg_restore.exe','pg_ctl.exe')){$pin=@($review.Pins|Where-Object {$_.Path -eq (Join-Path $bin $name)});if($pin.Count -ne 1){throw 'Reviewed PostgreSQL helper required'};Verify-Pin $pin[0]}

function Pg-Run([string]$Executable,[string[]]$Arguments){
 $s=[Diagnostics.ProcessStartInfo]::new((Join-Path $bin $Executable));$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true
 foreach($arg in $Arguments){$s.ArgumentList.Add($arg)};$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile);$p=[Diagnostics.Process]::Start($s);$stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync()
 try{if(-not $p.WaitForExit(120000)){throw 'Owned readonly/archive helper not joined'};$a=$stdout.GetAwaiter().GetResult();$e=$stderr.GetAwaiter().GetResult();if($p.ExitCode -ne 0){throw ('Owned helper failed: '+$e)};return $a}finally{$p.Dispose()}
}
$sql="BEGIN READ ONLY; SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'DataDirectory',current_setting('data_directory'),'UserTables',(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%'),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$($b.RuntimePrincipal)'),'ActiveOtherClientSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND backend_type='client backend' AND (state<>'idle' OR xact_start IS NOT NULL)),'Sessions',(SELECT json_agg(json_build_object('Pid',pid,'Principal',usename,'State',state,'TransactionOpen',xact_start IS NOT NULL,'BackendStarted',backend_start)) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid())); COMMIT;"
$text=Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','15432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql);$db=$text|ConvertFrom-Json
if($db.Database -ne $b.PostgresDatabase -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne $pg.PostgresSystemIdentifier -or $db.UserTables -ne 0 -or $db.ActiveOtherClientSessions -ne 0 -or [IO.Path]::GetFullPath($db.DataDirectory) -ne [IO.Path]::GetFullPath($pg.DataDirectory)){throw 'Genuine empty pre-application database and no runtime sessions required'}
[IO.File]::WriteAllText((Join-Path $out 'actual-empty-private-database.json'),($db|ConvertTo-Json));$dump=Join-Path $out 'complete-failed-private-database.dump';$null=Pg-Run 'pg_dump.exe' @('-h','127.0.0.1','-p','15432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'--format=custom','--file',$dump)
if((Get-Item -LiteralPath $dump).Length -lt 5){throw 'Preserved original database archive required'}
$listing=Pg-Run 'pg_restore.exe' @('--list',$dump)
[IO.File]::WriteAllText((Join-Path $out 'archive-list.txt'),$listing)
$proof=[ordered]@{Contract='F3.FailedArchiveAdmissionOperatorReview.v1';Root=$root;OriginalController=$retained.OriginalController;ActualChild=$launch;ActualEmptyDatabase=$db;DatabaseArchive=(Pin $dump);ArchiveList=(Pin (Join-Path $out 'archive-list.txt'));ParentPackage=$gate.OwnerPackage;ChildPackage=$gate.ChildPackage;Failure=(Pin $failurePath);CleanupFailure=(Pin $cleanupPath);Launch=(Pin $launchPath);Envelope=(Pin $envelopePath);NativeArchiveAdmissionFailedBeforeFinancialActorSetup=$true;FinancialActorsStarted=$false;FilesDeleted=$false;FinancialReconciledClaimed=$false;QualificationGranted=$false;ProcessesStopped=$false;Source=(Pin $PSCommandPath)}
$proof.ActualNative=$nativeId;$proof.NativeStartReceipt=Pin $nativeObservedPath
$reviewPath=Join-Path $out 'operator-review.json';[IO.File]::WriteAllText($reviewPath,($proof|ConvertTo-Json -Depth 12))
if($EvidenceOnly){Write-Output $reviewPath;return}
# Only this exact original child, stopped at the pre-bootstrap exception, is terminated.
# The archive and source/package/OS identity proof above precede any process change.
$child=Require-Process $launch;$child.Kill($false)
if(-not $child.WaitForExit(10000)){throw 'Original pre-financial-startup child not joined'}
if(-not $nativeProcess.WaitForExit(10000)){throw 'Original native job member not joined after original child handle closure'}
foreach($p in @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($nativePath)) -ErrorAction SilentlyContinue)){if($p.Path -eq $nativePath){throw 'Native image remains live after original child stop; retain private infrastructure'}}
$afterText=Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','15432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql)
$after=$afterText|ConvertFrom-Json
if($after.UserTables -ne 0 -or $after.RuntimeSessions -ne 0 -or $after.ActiveOtherClientSessions -ne 0 -or $after.SystemIdentifier -ne $db.SystemIdentifier){throw 'Actual joined child and empty private database required'}
[IO.File]::WriteAllText((Join-Path $out 'after-child-join-database.json'),($after|ConvertTo-Json -Depth 8))
$gate=Get-Content (Join-Path $repo '.artifacts/f3-root/pretrade-packet-v13/owner-admission-reviewed.json') -Raw|ConvertFrom-Json
$signal=$gate.Infrastructure.ConsoleSignal;$n=$b.NatsProcessIdentity
if((Get-FileHash -LiteralPath $signal.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $signal.Sha256){throw 'Exact qualified signal helper required'}
$start=[Diagnostics.ProcessStartInfo]::new($signal.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;foreach($arg in @([string]$n.ProcessId,[string]$n.StartedUtcTicks,$n.ExecutablePath,$n.ExecutableSha256)){$start.ArgumentList.Add($arg)};$p=[Diagnostics.Process]::Start($start)
try{if(-not $p.WaitForExit(20000) -or $p.ExitCode -ne 0){throw 'Owned NATS graceful shutdown not joined'}}finally{$p.Dispose()}
if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw 'Private NATS still listening'}
& (Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1') -Action Stop -ComponentRoot $root|Out-Null
$controller=Require-Process $retained.OriginalController
# All private database/NATS writers are stopped; this remaining original process is the idle retention loop.
$controller.Kill($false)
if(-not $controller.WaitForExit(10000)){throw 'Idle original retention controller not joined'}
[ordered]@{Contract='F3.FailedArchiveAdmissionOperatorQuiescence.v1';Root=$root;OriginalController=$retained.OriginalController;ActualChild=$launch;ControllerStoppedAfterPrivateWriters=$true;NativeArchiveAdmissionFailedBeforeFinancialActorSetup=$true;FinancialActorsStarted=$false;ActualEmptyDatabase=$db;DatabaseArchive=$dump;ArchiveSha256=(Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash.ToLowerInvariant();ChildStoppedAfterArchive=$true;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;FilesDeleted=$false;FinancialReconciledClaimed=$false;QualificationGranted=$false;Source=(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $out 'quiescence-proof.json')
Write-Output $out
