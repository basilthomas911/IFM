param([Parameter(Mandatory)][string]$ComponentRoot)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$root=[IO.Path]::GetFullPath($ComponentRoot,$repo)
$allowed=(Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-')
if(-not $root.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Exact failed F3 private scope required'}
$owner=Get-Content (Join-Path $root 'pretrade-owner-execution.json') -Raw|ConvertFrom-Json
$retained=Get-Content (Join-Path $root 'pretrade-owner-execution.json.infrastructure-retained.json') -Raw|ConvertFrom-Json
$proofs=@(Get-ChildItem -LiteralPath $root -Recurse -Filter 'pretrade-construction-cleanup.json');$failures=@(Get-ChildItem -LiteralPath $root -Recurse -Filter 'pretrade-failure.json');$prepared=@(Get-ChildItem -LiteralPath (Join-Path $root 'claims/owned-backends') -Recurse -Filter 'backend-prepared.receipt.json')
if($proofs.Count -ne 1 -or $failures.Count -ne 1 -or $prepared.Count -ne 1){throw 'One authentic construction attempt required'}
$c=Get-Content $proofs[0].FullName -Raw|ConvertFrom-Json;$f=Get-Content $failures[0].FullName -Raw|ConvertFrom-Json;$b=Get-Content $prepared[0].FullName -Raw|ConvertFrom-Json;$pg=Get-Content (Join-Path $root 'postgres-owner.json') -Raw|ConvertFrom-Json
if($owner.Completed -or $owner.Retired -or $c.Subject.RunId -ne $owner.State.Current.RunId -or $c.Subject.ControlGeneration -ne $owner.State.Current.Generation -or -not $c.ConstructionOnly -or $c.NativeOrActorStartupEntered -or -not $c.ActualDisposalsJoined -or $c.OriginalResourcesRetained -or @($c.Errors).Count -or $c.Supervision.UnjoinedEffects -ne 0 -or $c.Supervision.OwnedExpectedWaits -ne 0 -or $c.Supervision.UntrackedPhysicalEffects -or $f.OriginalsRetained -or $f.Phase -ne 'Construct'){throw 'Actual joined pre-owner construction failure required'}
if(Get-Process -Id $f.Actual.ProcessId -ErrorAction SilentlyContinue){throw 'Child PID exists; no intervention without exact exited identity'}
function Require-Process($id){$p=Get-Process -Id $id.ProcessId -ErrorAction Stop;$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $id.ExecutablePath -or (Get-FileHash -LiteralPath $p.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $id.ExecutableSha256){throw 'Original process identity mismatch'};return $p}
$controller=Require-Process $retained.OriginalController;$null=Require-Process $b.NatsProcessIdentity
if($b.PostgresDatabase -notmatch '^ifm_backtest_[a-f0-9]{32}$' -or $b.RuntimePrincipal -notmatch '^ifm_bt_rt_[a-f0-9]{32}$'){throw 'Exact owned database/principal required'}
$out=Join-Path $root ('operator-quiescence-'+[Guid]::NewGuid().ToString('N'));$null=[IO.Directory]::CreateDirectory($out)
$bin=Join-Path $repo '.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin'
function Pg-Run([string]$Executable,[string[]]$Arguments){
 $s=[Diagnostics.ProcessStartInfo]::new((Join-Path $bin $Executable));$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true
 foreach($arg in $Arguments){$s.ArgumentList.Add($arg)};$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile);$p=[Diagnostics.Process]::Start($s);$stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync()
 try{if(-not $p.WaitForExit(120000)){throw 'Owned readonly/archive helper not joined'};$a=$stdout.GetAwaiter().GetResult();$e=$stderr.GetAwaiter().GetResult();if($p.ExitCode -ne 0){throw ('Owned helper failed: '+$e)};return $a}finally{$p.Dispose()}
}
$sql="BEGIN READ ONLY; SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'UserTables',(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%'),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$($b.RuntimePrincipal)')); COMMIT;"
$text=Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','15432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql);$db=$text|ConvertFrom-Json
if($db.Database -ne $b.PostgresDatabase -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne $pg.PostgresSystemIdentifier -or $db.UserTables -ne 0 -or $db.RuntimeSessions -ne 0){throw 'Genuine empty pre-application database and no runtime sessions required'}
[IO.File]::WriteAllText((Join-Path $out 'actual-empty-private-database.json'),($db|ConvertTo-Json));$dump=Join-Path $out 'complete-failed-private-database.dump';$null=Pg-Run 'pg_dump.exe' @('-h','127.0.0.1','-p','15432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'--format=custom','--file',$dump)
if((Get-Item -LiteralPath $dump).Length -lt 5){throw 'Preserved original database archive required'}
$gate=Get-Content (Join-Path $repo '.artifacts/f3-root/pretrade-packet-v5/owner-admission-reviewed.json') -Raw|ConvertFrom-Json
$signal=$gate.Infrastructure.ConsoleSignal;$n=$b.NatsProcessIdentity
if((Get-FileHash -LiteralPath $signal.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $signal.Sha256){throw 'Exact qualified signal helper required'}
$start=[Diagnostics.ProcessStartInfo]::new($signal.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;foreach($arg in @([string]$n.ProcessId,[string]$n.StartedUtcTicks,$n.ExecutablePath,$n.ExecutableSha256)){$start.ArgumentList.Add($arg)};$p=[Diagnostics.Process]::Start($start)
try{if(-not $p.WaitForExit(20000) -or $p.ExitCode -ne 0){throw 'Owned NATS graceful shutdown not joined'}}finally{$p.Dispose()}
if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw 'Private NATS still listening'}
& (Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1') -Action Stop -ComponentRoot $root|Out-Null
$controller=Require-Process $retained.OriginalController
# All private database/NATS writers are stopped; this remaining original process is the idle retention loop.
Stop-Process -Id $controller.Id -Force
if(-not $controller.WaitForExit(10000)){throw 'Idle original retention controller not joined'}
[ordered]@{Contract='F3.FailedConstructionOperatorQuiescence.v1';Root=$root;OriginalController=$retained.OriginalController;ControllerStoppedAfterPrivateWriters=$true;ActualConstructionOnly=$true;NativeOrFinancialActorsStarted=$false;ActualEmptyDatabase=$db;DatabaseArchive=$dump;ArchiveSha256=(Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash.ToLowerInvariant();NativeNeverStarted=$true;ChildAbsent=$true;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;FilesDeleted=$false;FinancialReconciledClaimed=$false;QualificationGranted=$false;Source=(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $out 'quiescence-proof.json')
Write-Output $out
