param()
$ComponentRoot='D:\IFM\Backtesting\B3-Control\b3-prepared-readiness-2910cc0281dc4e5badff94c1741de840'
$ErrorActionPreference='Stop'
function NoLinks([string]$path){$cursor=Get-Item -LiteralPath $path;while($cursor){if($cursor.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Reparse point forbidden in exact private evidence scope'};if($cursor -is [IO.FileInfo]){$cursor=$cursor.Directory}else{$cursor=$cursor.Parent}}}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$root=[IO.Path]::GetFullPath($ComponentRoot,$repo)
$allowed='D:\IFM\Backtesting\B3-Control\b3-prepared-readiness-'
NoLinks $root
if(-not $root.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Exact failed B3 private scope required'}
$retained=Get-Content (Join-Path $root 'pretrade-owner-execution.json.retained.json') -Raw|ConvertFrom-Json
function One([string]$name){$v=@(Get-ChildItem -LiteralPath $root -Recurse -File -Filter $name);if($v.Count -ne 1){throw ('One original '+$name+' required')};$v[0].FullName}

$failurePath=One 'pretrade-failure.json';$cleanupPath=One 'pretrade-cleanup-failed.json';$launchPath=One 'actual-launch.json';$envelopePath=One 'envelope.json';$preparedPath=One 'backend-prepared.receipt.json'
$f=Get-Content $failurePath -Raw|ConvertFrom-Json;$cleanup=Get-Content $cleanupPath -Raw|ConvertFrom-Json;$launch=Get-Content $launchPath -Raw|ConvertFrom-Json;$e=Get-Content $envelopePath -Raw|ConvertFrom-Json;$b=Get-Content $preparedPath -Raw|ConvertFrom-Json;$pg=Get-Content (Join-Path $root 'postgres-owner.json') -Raw|ConvertFrom-Json
if($root -cne 'D:\IFM\Backtesting\B3-Control\b3-prepared-readiness-2910cc0281dc4e5badff94c1741de840'){throw 'Exact reviewed unentered-bootstrap scope required'}
if($f.Phase -ne 'ActualSetup' -or -not $f.OriginalsRetained -or $f.Failure -notmatch 'FINANCIAL.DEFINITION.NORMAL_ADD_REJECTED:ACCESS.NATS.UNDECLARED_RESOURCE' -or $cleanup.Failure -notmatch 'PRETRADE.INITIAL.BEFORE_FINANCIAL_STARTUP_REQUIRED'){throw 'Exact denied normal securities-add partial startup required'}
if($f.Subject.RunId -ne $e.Subject.RunId -or $f.Subject.Generation -ne $e.Subject.ControlGeneration -or $f.WorkerToken -ne $e.Worker.WorkerToken -or $retained.State.Current.RunId -ne $e.Subject.RunId -or $retained.State.Current.Generation -ne $e.Subject.ControlGeneration -or $retained.State.Current.Phase -ne 'Terminal'){throw 'Exact closed original controller required'}
foreach($name in @('pretrade-actual-startup.json','pretrade-before-financial.json','pretrade-result.json','emulator-ledger.json')){if(@(Get-ChildItem -LiteralPath $root -Recurse -File -Filter $name).Count){throw ('Bootstrap evidence present: '+$name)}}
function Require-Process($id){$p=Get-Process -Id $id.ProcessId -ErrorAction Stop;$null=$p.SafeHandle;$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $id.ExecutablePath -or (Get-FileHash -LiteralPath $p.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $id.ExecutableSha256){throw 'Original process identity mismatch'};return $p}
$controller=Require-Process $retained.OriginalController;$child=Require-Process $launch;$null=Require-Process $b.NatsProcessIdentity;$null=Require-Process $pg
if($b.PostgresDatabase -notmatch '^ifm_backtest_[a-f0-9]{32}$' -or $b.RuntimePrincipal -notmatch '^ifm_bt_rt_[a-f0-9]{32}$'){throw 'Exact owned database/principal required'}
$out=Join-Path $root ('operator-quiescence-'+[Guid]::NewGuid().ToString('N'));$null=[IO.Directory]::CreateDirectory($out)
function Pin([string]$path){$i=Get-Item -LiteralPath $path;$stream=[IO.FileStream]::new($i.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete));try{$hash=[Security.Cryptography.SHA256]::HashData($stream);[ordered]@{Path=$i.FullName;Bytes=$stream.Length;Sha256=[Convert]::ToHexString($hash).ToLowerInvariant()}}finally{$stream.Dispose()}}
function CopyObserved([string]$source,[string]$target){$s=[IO.FileStream]::new($source,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete));try{$d=[IO.FileStream]::new($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);try{$s.CopyTo($d)}finally{$d.Dispose()}}finally{$s.Dispose()}}
function Verify-Pin($pin){$v=Pin $pin.Path;if($v.Bytes -ne $pin.Bytes -or $v.Sha256 -cne $pin.Sha256){throw 'Reviewed file pin changed'}}
$metadataCounts=[ordered]@{'portfolio.schema_version'=1;'portfolio_financial.schema_version'=1;'reference_configuration.lookup_definition'=12;'reference_configuration.parameter_area'=5;'reference_configuration.parameter_component'=12;'reference_configuration.parameter_revision_fence'=1;'reference_configuration.parameter_schema_version'=16}
function AssertRows($db){if(@($db.Tables).Count -le 0){throw 'Actual schema inventory required'};foreach($t in $db.Tables){if($t.schemaname -notmatch '^[a-z0-9_]+$' -or $t.tablename -notmatch '^[a-z0-9_]+$'){throw 'Unsafe table identifier'}}}
function MetadataRows {$rows=[ordered]@{};foreach($t in @($db.Tables|Where-Object {$_.rows -gt 0})){$key=$t.schemaname+'.'+$t.tablename;$sqlRows='BEGIN READ ONLY; SET LOCAL statement_timeout=''30s''; SELECT json_agg(j ORDER BY j::text) FROM(SELECT to_jsonb(t) j FROM '+$key+' t)q; COMMIT;';$raw=Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sqlRows);$rows[$key]=@($raw|ConvertFrom-Json)};return $rows}
$gate=Get-Content (Join-Path $repo '.artifacts/basic-morning-bull-b3-v1/root-packet-v11/owner-admission.json') -Raw|ConvertFrom-Json
$review=Get-Content (Join-Path $repo '.artifacts/basic-morning-bull-b3-v1/root-packet-v11/root-launch.json') -Raw|ConvertFrom-Json
Verify-Pin $review.OwnerAdmission;Verify-Pin $gate.ChildPackage;Verify-Pin $gate.OwnerPackage
if(-not $review.RootAdmitted -or $review.LifecycleAllowed -or $review.OrderSubmissionAllowed -or $review.StrategyEvaluationAllowed -or $review.DevelopmentAllowed -or $e.Worker.Package.Sha256 -ne $gate.ChildPackage.Sha256 -or $e.AdapterPackage.Sha256 -ne $gate.ChildPackage.Sha256){throw 'Exact reviewed pretrade packages required'}
foreach($packagePin in @($gate.ChildPackage,$gate.OwnerPackage)){$package=Get-Content $packagePin.Path -Raw|ConvertFrom-Json;foreach($file in $package.Files){Verify-Pin $file}}
if($launch.ProcessId -ne $f.Actual.ProcessId -or $launch.ProcessStartedUtcTicks -ne $f.Actual.ProcessStartedUtcTicks -or $launch.ExecutablePath -ne $f.Actual.ExecutablePath -or $launch.ExecutableSha256 -ne $f.Actual.ExecutableSha256){throw 'Original child identity mismatch'}
Verify-Pin $e.NativeRecipe;$nativeRecipe=Get-Content $e.NativeRecipe.Path -Raw|ConvertFrom-Json;Verify-Pin $nativeRecipe.NativeExecutable
$nativePath=[IO.Path]::GetFullPath($nativeRecipe.NativeExecutable.Path);$nativeEvidence=Get-Content (One 'pretrade-child-evidence.json') -Raw|ConvertFrom-Json;$native=$nativeEvidence.ActualNative;$native|Add-Member ExecutableSha256 $nativeRecipe.NativeExecutable.Sha256 -Force;$null=Require-Process $native
$diagnostic=Get-Content (One 'pretrade-startup-ownership-failure.json') -Raw|ConvertFrom-Json
if($diagnostic.ActualActorCount -ne 36 -or -not $diagnostic.ActorsReady -or $diagnostic.AccountBridgeConstructed -or $diagnostic.AccountBridgeHealthy -or $diagnostic.Observations.Observations -ne 0 -or $diagnostic.Observations.UnsettledOrders -ne 0 -or $diagnostic.Observations.UnsettledAccounts -ne 0 -or -not $diagnostic.ActualNormalTransport.Started -or -not $diagnostic.ActualNormalTransport.Running -or -not $diagnostic.BrokerCallbackRuntime.BusinessBootstrapActive){throw 'Exact active partial financial startup required'}
$orders=@($diagnostic.BrokerCallbackRuntime.Actors|Where-Object {$_.ActorId.Name -in @('BrokerOrderCommand','BrokerOrderEvent')});if($orders.Count -ne 2 -or @($orders|Where-Object {$_.Accepted -ne 0 -or $_.QueueDepth -ne 0}).Count){throw 'Order handlers must have accepted no work'}

if($controller.Id -ne 35440 -or $child.Id -ne 49356 -or $native.ProcessId -ne 13076 -or $b.NatsProcessIdentity.ProcessId -ne 37380 -or $pg.Port -ne 16432 -or $pg.ProcessId -ne 37784){throw 'Exact D2910 identities required'}
$bin=Split-Path -Parent $gate.Infrastructure.PostgresDump.Path
foreach($name in @('psql.exe','pg_dump.exe','pg_restore.exe','pg_ctl.exe')){$pin=@($review.Pins|Where-Object {$_.Path -eq (Join-Path $bin $name)});if($pin.Count -ne 1){throw 'Reviewed PostgreSQL helper required'};Verify-Pin $pin[0]}

function Pg-Run([string]$Executable,[string[]]$Arguments){
 $s=[Diagnostics.ProcessStartInfo]::new((Join-Path $bin $Executable));$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true
 foreach($arg in $Arguments){$s.ArgumentList.Add($arg)};$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile);$p=[Diagnostics.Process]::Start($s);$stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync()
 try{if(-not $p.WaitForExit(120000)){throw 'Owned readonly/archive helper not joined'};$a=$stdout.GetAwaiter().GetResult();$e=$stderr.GetAwaiter().GetResult();if($p.ExitCode -ne 0){throw ('Owned helper failed: '+$e)};return $a}finally{$p.Dispose()}
}
$sql="BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout='30s'; SET LOCAL lock_timeout='5s'; SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'DataDirectory',current_setting('data_directory'),'UserTables',(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%'),'Tables',(SELECT json_agg(x) FROM(SELECT schemaname,tablename,((xpath('/row/c/text()',query_to_xml(format('SELECT count(*) AS c FROM %I.%I',schemaname,tablename),false,true,'')))[1]::text)::bigint AS rows FROM pg_tables WHERE schemaname NOT IN('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%' ORDER BY schemaname,tablename)x),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$($b.RuntimePrincipal)'),'ActiveOtherClientSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND backend_type='client backend' AND (state<>'idle' OR xact_start IS NOT NULL)),'Sessions',(SELECT json_agg(json_build_object('Pid',pid,'Principal',usename,'State',state,'TransactionOpen',xact_start IS NOT NULL,'BackendStarted',backend_start)) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid())); COMMIT;"
$text=Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql);$db=$text|ConvertFrom-Json;[IO.File]::WriteAllText((Join-Path $out 'actual-private-table-counts.json'),($db|ConvertTo-Json -Depth 12))
if($db.Database -ne $b.PostgresDatabase -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne $pg.PostgresSystemIdentifier -or $db.ActiveOtherClientSessions -ne 0 -or [IO.Path]::GetFullPath($db.DataDirectory) -ne [IO.Path]::GetFullPath($pg.DataDirectory)){throw 'Authentic zero-row private schema and no active writer required; original row evidence retained'}
[IO.File]::WriteAllText((Join-Path $out 'actual-empty-private-database.json'),($db|ConvertTo-Json));$dump=Join-Path $out 'complete-failed-private-database.dump';$null=Pg-Run 'pg_dump.exe' @('-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'--format=custom','--file',$dump)
if((Get-Item -LiteralPath $dump).Length -lt 5){throw 'Preserved original database archive required'}
$decoded=Join-Path $out 'complete-archive-decoded.sql';$null=Pg-Run 'pg_restore.exe' @('--no-owner','--no-privileges','--file',$decoded,$dump)
$listing=Pg-Run 'pg_restore.exe' @('--list',$dump)
[IO.File]::WriteAllText((Join-Path $out 'archive-list.txt'),$listing)
AssertRows $db
$metadataBefore=MetadataRows
[IO.File]::WriteAllText((Join-Path $out 'metadata-before.json'),($metadataBefore|ConvertTo-Json -Depth 100))
$proof=[ordered]@{Contract='B3.D2910PartialStartupOperatorEvidence.v1';Root=$root;OriginalController=$retained.OriginalController;ActualChild=$launch;ActualEmptyDatabase=$db;DatabaseArchive=(Pin $dump);ArchiveList=(Pin (Join-Path $out 'archive-list.txt'));ArchiveDecoded=(Pin $decoded);StartupDiagnostics=(Pin (One 'pretrade-startup-ownership-failure.json'));FinancialAuthorityInferred=$false;ActivePartialStartup=$true;ParentPackage=$gate.OwnerPackage;ChildPackage=$gate.ChildPackage;Failure=(Pin $failurePath);CleanupFailure=(Pin $cleanupPath);Launch=(Pin $launchPath);Envelope=(Pin $envelopePath);PartialActorSetupEntered=$true;ActualNative=$native;FilesDeleted=$false;FinancialReconciledClaimed=$false;QualificationGranted=$false;ProcessesStopped=$false;Source=(Pin $PSCommandPath)}
$reviewPath=Join-Path $out 'operator-review.json';[IO.File]::WriteAllText($reviewPath,($proof|ConvertTo-Json -Depth 12))

if(-not $retained.NoNewBusinessPermission){throw 'Retained controller must explicitly deny new business'}
$n=$b.NatsProcessIdentity
if((Get-FileHash -LiteralPath $n.ConfigPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $n.ConfigSha256){throw 'Original NATS config changed'}
$config=[IO.File]::ReadAllText($n.ConfigPath)
if($config -notmatch 'store_dir\s*:\s*"([^"]+)"'){throw 'Exact NATS store missing'}
$store=[IO.Path]::GetFullPath($Matches[1].Replace('\\','\'))
if(-not $store.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'NATS store outside exact private root'}
NoLinks $store
$copy=Join-Path $out 'nats-before-stop';$null=[IO.Directory]::CreateDirectory($copy)
$originalFiles=@(Get-ChildItem -LiteralPath $store -File -Recurse | Sort-Object FullName)
$copies=@(foreach($file in $originalFiles){NoLinks $file.FullName;$before=Pin $file.FullName;$relative=[IO.Path]::GetRelativePath($store,$file.FullName);$target=Join-Path $copy $relative;$null=[IO.Directory]::CreateDirectory((Split-Path -Parent $target));CopyObserved $file.FullName $target;$saved=Pin $target;$after=Pin $file.FullName;if($before.Bytes -ne $after.Bytes -or $before.Sha256 -cne $after.Sha256 -or $before.Bytes -ne $saved.Bytes -or $before.Sha256 -cne $saved.Sha256){throw 'NATS live disk copy changed; no stop allowed'};[ordered]@{Original=$before;Copy=$saved}})
$lastFiles=@(Get-ChildItem -LiteralPath $store -File -Recurse | Sort-Object FullName)
if(($originalFiles.FullName|ConvertTo-Json -Compress) -cne ($lastFiles.FullName|ConvertTo-Json -Compress)){throw 'NATS file roster changed'}
$afterDb=(Pg-Run 'psql.exe' @('-X','-q','-t','-A','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql))|ConvertFrom-Json
if(($afterDb.Tables|ConvertTo-Json -Compress) -cne ($db.Tables|ConvertTo-Json -Compress) -or $afterDb.ActiveOtherClientSessions -ne 0){throw 'Database changed during evidence capture'}
AssertRows $afterDb
$metadataAfter=MetadataRows
if(($metadataBefore|ConvertTo-Json -Depth 100 -Compress) -cne ($metadataAfter|ConvertTo-Json -Depth 100 -Compress)){throw 'Metadata changed during archive'}
$proof.MetadataRows=$metadataBefore;$proof.MetadataCounts=$metadataCounts;$proof.MetadataSourcePins=@(Pin (Join-Path $repo 'TomasAI.IFM.Application.Storage/PortfolioDb/Schema/PortfolioSchemaSql.cs');Pin (Join-Path $repo 'TomasAI.IFM.Application.Storage/ConfigurationDb/Schema/ConfigurationSchemaSql.cs');Pin (Join-Path $repo 'TomasAI.IFM.Application.Storage/ConfigurationDb/Schema/ConfigurationSchemaDb.cs');Pin (Join-Path $repo 'TomasAI.IFM.Application.Contracts.Reference/ParameterSets/Models/ParameterSchemaRegistry.cs'));$proof.MetadataMeaning='All observed nonempty table contents retained in full, including genuine account/deployment/source state; no metadata-only, zero-financial-state or retirement claim';$proof.NatsDiskCopy=$copies;$proof.AllNonemptyTableContents=$metadataBefore;$proof.NatsCopyMeaning='Stable observed live disk bytes; not an atomic server-memory snapshot';$proof.NatsConfig=Pin $n.ConfigPath;$proof.RetainedControl=Pin (Join-Path $root 'pretrade-owner-execution.json.retained.json');$proof.NoNewBusinessPermission=$true;$proof.AfterDatabase=$afterDb;$proof.EvidenceComplete=$true;$proof.LedgerFileAbsent=$true
[IO.File]::WriteAllText($reviewPath,($proof|ConvertTo-Json -Depth 100))
Write-Output $reviewPath
