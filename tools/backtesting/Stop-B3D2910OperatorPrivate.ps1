param([Parameter(Mandatory)][string]$EvidencePath,[Parameter(Mandatory)][string]$EvidenceSha256,[switch]$ExecuteApproved)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$root='D:\IFM\Backtesting\B3-Control\b3-prepared-readiness-2910cc0281dc4e5badff94c1741de840'
function Pin([string]$path){$i=Get-Item -LiteralPath $path;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($pin){$v=Pin $pin.Path;if($v.Bytes -ne $pin.Bytes -or $v.Sha256 -cne $pin.Sha256){throw 'Original retained file pin changed'}}
function NoLinks([string]$path){$c=Get-Item -LiteralPath $path;while($c){if($c.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'No reparse point allowed'};if($c -is [IO.FileInfo]){$c=$c.Directory}else{$c=$c.Parent}}}
NoLinks $root;NoLinks $EvidencePath
$evidencePin=Pin $EvidencePath
if($evidencePin.Sha256 -cne $EvidenceSha256 -or -not $evidencePin.Path.StartsWith($root+'\operator-quiescence-',[StringComparison]::OrdinalIgnoreCase)){throw 'Exact reviewed D2910 evidence required'}
$q=Get-Content -LiteralPath $EvidencePath -Raw|ConvertFrom-Json
if($q.Contract -cne 'B3.D2910PartialStartupOperatorEvidence.v1' -or $q.Root -cne $root -or -not $q.EvidenceComplete -or -not $q.NoNewBusinessPermission -or -not $q.LedgerFileAbsent -or $q.ProcessesStopped -or $q.FinancialReconciledClaimed -or $q.QualificationGranted){throw 'Complete preserved operator evidence required'}
foreach($pin in @($q.Source,$q.Failure,$q.CleanupFailure,$q.Envelope,$q.Launch,$q.RetainedControl,$q.DatabaseArchive,$q.ArchiveList,$q.NatsConfig,$q.ParentPackage,$q.ChildPackage,$q.ArchiveDecoded,$q.StartupDiagnostics)){Verify $pin}
foreach($copy in $q.NatsDiskCopy){Verify $copy.Copy}
$diagnostic=Get-Content -LiteralPath $q.StartupDiagnostics.Path -Raw|ConvertFrom-Json
if(-not $q.ActivePartialStartup -or $diagnostic.ActualActorCount -ne 36 -or -not $diagnostic.ActorsReady -or $diagnostic.AccountBridgeConstructed -or $diagnostic.AccountBridgeHealthy -or $diagnostic.Observations.Observations -ne 0 -or $diagnostic.Observations.UnsettledOrders -ne 0 -or $diagnostic.Observations.UnsettledAccounts -ne 0){throw 'Exact retained active partial startup required'}
$orders=@($diagnostic.BrokerCallbackRuntime.Actors|Where-Object {$_.ActorId.Name -in @('BrokerOrderCommand','BrokerOrderEvent')});if($orders.Count -ne 2 -or @($orders|Where-Object {$_.Accepted -ne 0 -or $_.QueueDepth -ne 0}).Count){throw 'No broker-order work may have been accepted'}
$f=Get-Content -LiteralPath $q.Failure.Path -Raw|ConvertFrom-Json;if($f.Failure -notmatch 'FINANCIAL.DEFINITION.NORMAL_ADD_REJECTED:ACCESS.NATS.UNDECLARED_RESOURCE'){throw 'Exact denied normal-add before-prefix failure required'}
foreach($name in @('pretrade-partial-startup-cleanup.json','pretrade-construction-cleanup.json')){if(@(Get-ChildItem -LiteralPath $root -Recurse -File -Filter $name).Count){throw 'Successful child cleanup receipt changes operator ownership assumptions'}}
$retained=Get-Content -LiteralPath $q.RetainedControl.Path -Raw|ConvertFrom-Json
if($retained.State.Current.Phase -ne 'Terminal' -or -not $retained.NoNewBusinessPermission){throw 'Original control must remain terminal without new business permission'}
$pg=Get-Content -LiteralPath (Join-Path $root 'postgres-owner.json') -Raw|ConvertFrom-Json
$prepared=@(Get-ChildItem -LiteralPath (Join-Path $root 'claims') -Recurse -File -Filter 'backend-prepared.receipt.json')
if($prepared.Count -ne 1){throw 'One exact private backend receipt required'}
$b=Get-Content -LiteralPath $prepared[0].FullName -Raw|ConvertFrom-Json
if($b.PostgresDatabase -cne 'ifm_backtest_10730f72042b979666845d3d228ed06d' -or $b.RuntimePrincipal -cne 'ifm_bt_rt_10730f72042b979666845d3d228ed06d'){throw 'Exact D2910 database required'}
$gate=Get-Content (Join-Path $repo '.artifacts/basic-morning-bull-b3-v1/root-packet-v11/owner-admission.json') -Raw|ConvertFrom-Json
$review=Get-Content (Join-Path $repo '.artifacts/basic-morning-bull-b3-v1/root-packet-v11/root-launch.json') -Raw|ConvertFrom-Json
Verify $review.OwnerAdmission;Verify $gate.Infrastructure.ConsoleSignal
$initializer=$review.PostgresInitializer;Verify $initializer;if([IO.Path]::GetFullPath($initializer.Path) -cne (Join-Path $PSScriptRoot 'Invoke-B3PrivatePostgres-D.ps1')){throw 'Exact pinned B3 PG helper required'}
if($review.DevelopmentAllowed -or $review.StrategyEvaluationAllowed -or $review.OrderSubmissionAllowed -or $review.LifecycleAllowed){throw 'Original reviewed intent changed'}
$bin=Split-Path -Parent $gate.Infrastructure.PostgresDump.Path
foreach($name in @('psql.exe','pg_ctl.exe')){$p=@($review.Pins|Where-Object{$_.Path -eq (Join-Path $bin $name)});if($p.Count -ne 1){throw 'One reviewed PG helper required'};Verify $p[0]}
function Original($id){$p=Get-Process -Id $id.ProcessId -ErrorAction SilentlyContinue;if(-not $p){return $null};$null=$p.SafeHandle;$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $id.ExecutablePath -or (Get-FileHash -LiteralPath $p.Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $id.ExecutableSha256){throw 'PID/start/image identity changed'};return $p}
foreach($id in @($q.OriginalController,$q.ActualChild,$q.ActualNative,$b.NatsProcessIdentity,$pg)){$null=Original $id}
# ActualEmptyDatabase is the immutable legacy evidence field name; it is NOT an empty database.
$actualDatabase=$q.ActualEmptyDatabase
$metadataCounts=[ordered]@{};foreach($key in $q.AllNonemptyTableContents.PSObject.Properties.Name){if($key -notmatch '^[a-z0-9_]+\.[a-z0-9_]+$'){throw 'Unsafe observed table name'};$metadataCounts[$key]=@($q.AllNonemptyTableContents.$key).Count}
$allowedPortfolioDefinitions=@()
foreach($t in $actualDatabase.Tables){if($t.schemaname -in @('portfolio','portfolio_financial','trade','trade_plan') -and $t.tablename -ne 'schema_version' -and -not ($t.schemaname -eq 'portfolio' -and $t.tablename -in $allowedPortfolioDefinitions)  -and $t.rows -ne 0){throw 'Financial/order/position/authority rows must be absent'}}
if(@($q.AllNonemptyTableContents.PSObject.Properties.Name|Where-Object {$_ -notin @('portfolio.schema_version','portfolio_financial.schema_version','reference_configuration.lookup_definition','reference_configuration.parameter_area','reference_configuration.parameter_component','reference_configuration.parameter_revision_fence','reference_configuration.parameter_schema_version')}).Count){throw 'Only exact observed configuration seed tables may be nonempty'}
foreach($pin in $q.MetadataSourcePins){Verify $pin}
function ReadDb {
 $metadataSql=($metadataCounts.Keys|ForEach-Object{"('$_',(SELECT json_agg(j ORDER BY j::text) FROM(SELECT to_jsonb(t) j FROM $_ t)z))"}) -join ','
 $sql="BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout='30s'; SET LOCAL lock_timeout='5s'; SELECT json_build_object('Database',current_database(),'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'DataDirectory',current_setting('data_directory'),'ActiveOtherClientSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND backend_type='client backend' AND(state<>'idle' OR xact_start IS NOT NULL)),'Metadata',(SELECT json_object_agg(k,v) FROM (VALUES $metadataSql) preserved(k,v)),'Tables',(SELECT json_agg(x) FROM(SELECT schemaname,tablename,((xpath('/row/c/text()',query_to_xml(format('SELECT count(*) AS c FROM %I.%I',schemaname,tablename),false,true,'')))[1]::text)::bigint AS rows FROM pg_tables WHERE schemaname NOT IN('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%' ORDER BY schemaname,tablename)x)); COMMIT;"
 $s=[Diagnostics.ProcessStartInfo]::new((Join-Path $bin 'psql.exe'));$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($a in @('-X','-q','-t','-A','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$b.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql)){$s.ArgumentList.Add($a)};$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile);$p=[Diagnostics.Process]::Start($s);$o=$p.StandardOutput.ReadToEndAsync();$er=$p.StandardError.ReadToEndAsync();try{if(-not $p.WaitForExit(45000)){throw 'Readonly DB helper not joined'};if($p.ExitCode -ne 0){throw ('Readonly DB helper failed: '+$er.GetAwaiter().GetResult())};$db=$o.GetAwaiter().GetResult()|ConvertFrom-Json}finally{$p.Dispose()}
 if($db.Database -cne $b.PostgresDatabase -or $db.SystemIdentifier -cne $pg.PostgresSystemIdentifier -or [IO.Path]::GetFullPath($db.DataDirectory) -ne [IO.Path]::GetFullPath($pg.DataDirectory) -or $db.ActiveOtherClientSessions -ne 0 -or ($db.Tables|ConvertTo-Json -Compress) -cne ($actualDatabase.Tables|ConvertTo-Json -Compress)){throw 'Authentic unchanged preserved partial-startup state required'};foreach($t in $db.Tables){$key=$t.schemaname+'.'+$t.tablename;$want=@($actualDatabase.Tables|Where-Object {($_.schemaname+'.'+$_.tablename) -ceq $key})[0].rows;if($t.rows -ne $want){throw 'Actual preserved row count changed'}};foreach($key in $metadataCounts.Keys){if((ConvertTo-Json -InputObject @($db.Metadata.$key) -Depth 100 -Compress) -cne (ConvertTo-Json -InputObject @($q.AllNonemptyTableContents.$key) -Depth 100 -Compress)){throw 'Retained metadata contents changed'}};return $db
}
foreach($name in @('pretrade-actual-startup.json','pretrade-before-financial.json','pretrade-result.json','financial-owners-bound.json','emulator-ledger.json')){if(@(Get-ChildItem -LiteralPath (Join-Path $root 'runtime') -Recurse -File -Filter $name).Count){throw ('Unexpected financial startup evidence: '+$name)}}
if($q.OriginalController.ProcessId -ne 35440 -or $q.ActualChild.ProcessId -ne 49356 -or $q.ActualNative.ProcessId -ne 13076 -or $b.NatsProcessIdentity.ProcessId -ne 37380 -or $pg.Port -ne 16432 -or $pg.ProcessId -ne 37784){throw 'Exact D2910-only operator target required'}
$before=ReadDb
if(-not $ExecuteApproved){[ordered]@{Contract='B3.D2910QuiescenceStopReview.v1';Source=(Pin $PSCommandPath);BeforeEvidence=$evidencePin;Database=$before;NoProcessesStopped=$true;Plan='Stop exact original native then child; verify unchanged flat/no-authority DB; gracefully stop exact NATS; preserve stopped NATS bytes; stop exact private PG; join original idle retained controller';FinancialReconciledClaimed=$false;QualificationGranted=$false}|ConvertTo-Json -Depth 100;return}
function JoinOriginal($id){$p=Original $id;if($p){$p.Kill($false);if(-not $p.WaitForExit(10000)){throw 'Exact original process did not join'}}}
JoinOriginal $q.ActualNative
JoinOriginal $q.ActualChild
$after=ReadDb
$n=$b.NatsProcessIdentity;$np=Original $n
if($np){$signal=$gate.Infrastructure.ConsoleSignal;$s=[Diagnostics.ProcessStartInfo]::new($signal.Path);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;foreach($a in @([string]$n.ProcessId,[string]$n.StartedUtcTicks,$n.ExecutablePath,$n.ExecutableSha256)){$s.ArgumentList.Add($a)};$p=[Diagnostics.Process]::Start($s);try{if(-not $p.WaitForExit(20000) -or $p.ExitCode -ne 0){throw 'Original NATS graceful signal failed'}}finally{$p.Dispose()};if(-not $np.WaitForExit(10000)){throw 'Original NATS did not join'}}
$config=[IO.File]::ReadAllText($q.NatsConfig.Path);if($config -notmatch 'store_dir\s*:\s*"([^"]+)"'){throw 'Original NATS store missing'};$store=[IO.Path]::GetFullPath($Matches[1].Replace('\\','\'));if(-not $store.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Store outside exact D2910 root'};NoLinks $store
$out=Join-Path (Split-Path -Parent $EvidencePath) ('approved-stop-'+[Guid]::NewGuid().ToString('N'));$dest=Join-Path $out 'nats-after-stop';$null=[IO.Directory]::CreateDirectory($dest)
$copies=@(foreach($f in @(Get-ChildItem -LiteralPath $store -Recurse -File)){NoLinks $f.FullName;$source=Pin $f.FullName;$to=Join-Path $dest ([IO.Path]::GetRelativePath($store,$f.FullName));$null=[IO.Directory]::CreateDirectory((Split-Path -Parent $to));[IO.File]::Copy($f.FullName,$to,$false);$copy=Pin $to;if($source.Bytes -ne $copy.Bytes -or $source.Sha256 -cne $copy.Sha256){throw 'Stopped NATS copy mismatch'};[ordered]@{Original=$source;Copy=$copy}})
$null=Original $pg
& $initializer.Path -Action Stop -ComponentRoot $root -Port 16432|Out-Null
JoinOriginal $q.OriginalController
foreach($port in @(16432,15222)){if(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue){throw 'Private listener remains'}}
$proof=[ordered]@{Contract='B3.D2910OperatorForceQuiescence.v1';Root=$root;Source=(Pin $PSCommandPath);BeforeEvidence=$evidencePin;ActualPreservedDatabaseAfterChildJoin=$after;OperatorForceJoin=$true;NormalFinancialRetirementClaimed=$false;OriginalWrapperMayStillBeWithinDeadline=$true;WrapperInfrastructureReleaseAuthority=$false;NatsStoppedCopy=$copies;NativeAndChildJoined=$true;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;OriginalControllerJoined=$true;OriginalDatabaseArchive=$q.DatabaseArchive;OriginalArchiveList=$q.ArchiveList;OriginalArchiveDecoded=$q.ArchiveDecoded;FilesDeleted=$false;FinancialReconciledClaimed=$false;QualificationGranted=$false}
$path=Join-Path $out 'quiescence-proof.json';[IO.File]::WriteAllText($path,($proof|ConvertTo-Json -Depth 100));Write-Output $path
