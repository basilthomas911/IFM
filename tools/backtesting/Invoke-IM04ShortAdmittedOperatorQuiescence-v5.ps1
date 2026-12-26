param([switch]$Execute,[switch]$SelfTest)
$ErrorActionPreference='Stop'
if($Execute -and $SelfTest){throw 'SelfTest cannot execute'}
$taskRoot='D:\IFM\Backtesting\B3-Control\financial-lifecycle-cd24ed7d168b4d468dfc7f4fa235096e'
$run='ebc47bcf-ac89-47bf-b369-a2bbdbd47746';$namespace='714673d2759c1a43b0398da91f9349c4'
$mutable=Join-Path $taskRoot ('runtime/runs/'+$namespace)
$evidenceBase='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z'
$gatePath=Join-Path $evidenceBase 'short-profit-financial-admission-v7/invocation/root-launch.json'
function Hash($p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}
function NoLinks($p){for($part=[IO.Path]::GetFullPath($p);$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked path refused'}}}
function Read($p){NoLinks $p;Get-Content -LiteralPath $p -Raw|ConvertFrom-Json -Depth 100}
function Pin($p){NoLinks $p.Path;if((Get-Item -LiteralPath $p.Path).Length -ne $p.Bytes -or (Hash $p.Path) -ne $p.Sha256){throw 'Pinned file changed'}}
function ExactProcess($id){$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};$p=Get-Process -Id $id.ProcessId -ErrorAction Stop;$null=$p.SafeHandle;if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $id.ExecutablePath -or (Hash $p.Path) -ne $id.ExecutableSha256){throw 'Original process changed'};return $p}
function Gone($id){$p=Get-Process -Id $id.ProcessId -ErrorAction SilentlyContinue;$ticks=if($id.ProcessStartedUtcTicks){$id.ProcessStartedUtcTicks}else{$id.StartedUtcTicks};if($p -and $p.StartTime.ToUniversalTime().Ticks -eq $ticks){throw 'Original child/native still alive'}}
function Files($root){NoLinks $root;$q=[Collections.Generic.Queue[string]]::new();$q.Enqueue($root);while($q.Count){foreach($f in Get-ChildItem -LiteralPath $q.Dequeue() -Force){if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked source refused'};if($f.PSIsContainer){$q.Enqueue($f.FullName)}else{$f}}}}
if((Hash $gatePath) -ne '3554ce43b4e70ef2478c866d0dd96ccf117d0906a8f60361712f03192ee9721b'){throw 'Exact reviewed gate required'}
$gate=Read $gatePath;$pg=Read (Join-Path $taskRoot 'postgres-owner.json');$retained=Read (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json')
$protocol=Join-Path $mutable 'financial-lifecycle-protocol'
$worker=Read (Join-Path $protocol 'financial-retained-original-lifetime.json');$ownership=Read (Join-Path $protocol 'financial-worker-ownership.json');$provision=Read (Join-Path $mutable 'financial-inputs/provisioning.json')
$unresolved=Read (Join-Path $mutable 'aggregate-unresolved-originals.json');$wrapper=Read (Join-Path $taskRoot 'root-invocation.json')
function RequireEvidence($w,$proof){
 if($w.Contract -ne 'FinancialRetainedOriginalLifetime.v1' -or $w.Subject.RunId -ne $run -or $w.Subject.ControlGeneration -ne 1 -or $w.Supervision.Identity.StartOperationId -ne 'cd24ed7d-168b-4d46-8dfc-7f4fa235096e' -or $w.Supervision.Identity.SubmittedRequestSha256 -ne '4115a4b46b2a0589d5b040b250edb15d164d42c9d20201bccb7eef54e440ad50' -or $w.Supervision.AdmissionClosed -ne $true -or -not $w.Supervision.Failure -or $w.Supervision.OwnedExpectedWaits -ne 0 -or $w.Supervision.UntrackedPhysicalEffects -ne $false){throw 'Original failed closed-admission lifetime required'}
 if($proof.StopRequested -ne $true -or $proof.Root -ne $taskRoot -or $proof.AdmissionSha256 -ne '3554ce43b4e70ef2478c866d0dd96ccf117d0906a8f60361712f03192ee9721b' -or -not (Test-Path -LiteralPath (Join-Path $taskRoot 'normal-owner-stop.request'))){throw 'Existing stop request required'}
 if($retained.NoNewBusinessPermission -ne $true -or $retained.OriginalController.ProcessId -ne 29584 -or $retained.OriginalController.ProcessStartedUtcTicks -ne 639337537725600048 -or $w.Actual.ProcessId -ne 41508 -or $w.Actual.ProcessStartedUtcTicks -ne 639337537833952552 -or $w.Actual.ExecutableSha256 -ne 'd92b3ca30a7804355530e0586edd106cba09a3d9ca16d4f2a0f803e12c2d699d' -or $ownership.Subject.RunId -ne $run -or ($ownership.Package|ConvertTo-Json -Compress) -ne ($gate.ChildPackage|ConvertTo-Json -Compress)){throw 'Exact parent/worker/package required'}
 if($provision.Claim.RunId -ne $run -or $provision.Claim.NamespaceKey -ne $namespace -or $provision.Claim.MutableDirectory -ne $mutable -or $pg.ComponentRoot -ne $taskRoot -or $pg.Port -ne 16432 -or $pg.ProcessId -ne 31916 -or $pg.PostgresSystemIdentifier -ne '7723025304511924384' -or $provision.NatsProcessIdentity.ProcessId -ne 47504 -or $provision.NatsProcessIdentity.StartedUtcTicks -ne 639337537777834252 -or $provision.NatsProcessIdentity.ServerId -ne 'NDZ5YWKNSP2GRZ73VHKP4SN3AQME4I4DF3CYTWARLZVQ434Q3L7AUWRC'){throw 'Exact infrastructure required'}
 if($unresolved.Subject.RunId -ne $run -or $unresolved.ActualNative.ProcessId -ne 47932 -or $unresolved.ActualNative.StartedUtcTicks -ne 639337537914893313){throw 'Original native identity required'}
}
RequireEvidence $worker $wrapper
function RequireTerminalFence(){
 $control=Join-Path $taskRoot 'financial-lifecycle-controller';$head=Read (Join-Path $control 'head.json');if($head.Sha256 -notmatch '^[a-f0-9]{64}$'){throw 'Exact controller head required'};$path=Join-Path $control ('snapshots/'+$head.Sha256+'.json');if((Hash $path) -ne $head.Sha256){throw 'Controller envelope hash mismatch'};$envelope=Read $path;$state=$envelope.StateJson|ConvertFrom-Json -Depth 100;$current=$state.Current
 if($envelope.Epoch -ne 1 -or $envelope.ControllerId -ne '211b1879-7bc8-4fc6-b712-ba4ececd382c' -or $current.RunId -ne $run -or $current.Generation -ne 1 -or $current.OwnerEpoch -ne 1 -or $current.StartOperationId -ne 'cd24ed7d-168b-4d46-8dfc-7f4fa235096e' -or $current.Phase -ne 'Terminal' -or $current.Outcome -ne 'Failed' -or $current.Reconciliation -ne 'Incomplete' -or $current.Worker -ne 'Unjoined' -or $current.WorkerIdentity.ProcessId -ne 41508){throw 'Original failed terminal controller fence required'}
 return @{Revision=$head.Revision;EnvelopeSha256=$head.Sha256;Phase=$current.Phase;Outcome=$current.Outcome;OriginalManagedWorker=$current.Worker;ControllerAdmissionClosed=$current.AdmissionClosed;SupervisorAdmissionClosed=$true}
}
$terminalFence=RequireTerminalFence
if($SelfTest){$n=0;foreach($field in @('AdmissionClosed','StopRequested','WorkerIdentity')){$a=$worker|ConvertTo-Json -Depth 100|ConvertFrom-Json -Depth 100;$b=$wrapper|ConvertTo-Json -Depth 100|ConvertFrom-Json -Depth 100;switch($field){'AdmissionClosed'{$a.Supervision.AdmissionClosed=$false};'StopRequested'{$b.StopRequested=$false};'WorkerIdentity'{$a.Actual.ProcessStartedUtcTicks++}};$rejected=$false;try{RequireEvidence $a $b}catch{$rejected=$true};if(-not $rejected){throw 'Negative guard failed'};$n++};@{SelfTest=$true;NegativeChecks=$n;ProcessesStopped=0;DatabaseCommands=0}|ConvertTo-Json;return}
foreach($pin in @($gate.OwnerExecutable,$gate.ParentPackage,$gate.ChildPackage,$gate.PostgresInitializer)){Pin $pin}
foreach($package in @($gate.ParentPackage,$gate.ChildPackage)){foreach($pin in (Read $package.Path).Files){Pin $pin}}
$null=ExactProcess $retained.OriginalController;$null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg;$null=ExactProcess $ownership.Actual;$nativeIdentity=$unresolved.ActualNative; $nativeImageHash='4602fd324e4b8abbab7c8bdd8b836448c1701dc827fb8e40e6f414c415ba27d4'; $nativeIdentity|Add-Member -NotePropertyName ExecutableSha256 -NotePropertyValue $nativeImageHash -Force; $null=ExactProcess $nativeIdentity
if((Hash $provision.NatsProcessIdentity.ConfigPath) -ne $provision.NatsProcessIdentity.ConfigSha256){throw 'Owned NATS config changed'}
function Helper($name){$p=@($gate.Pins|Where-Object {[IO.Path]::GetFileName($_.Path) -eq $name});if($p.Count -ne 1){throw 'Pinned helper missing'};Pin $p[0];return $p[0]}
$psql=Helper 'psql.exe';$dump=Helper 'pg_dump.exe';$signal=Helper 'CaseResource.ConsoleSignal.exe'
foreach($pin in $gate.Pins|Where-Object {[IO.Path]::GetDirectoryName($_.Path) -eq [IO.Path]::GetDirectoryName($signal.Path)}){Pin $pin}
function Broker(){
 $ledger=Read (Join-Path $mutable 'broker/emulator-ledger.json')
 if($ledger.AccountAlias -ne 'IFM-BACKTEST-ESDAILY-QUALIFICATION' -or $ledger.Cash -ne 100000 -or @($ledger.Orders).Count -ne 0 -or @($ledger.Positions).Count -ne 0 -or @($ledger.Operations).Count -ne 0 -or @($ledger.Observations).Count -ne 0 -or $ledger.Quarantines){throw 'Actual flat funded broker ledger required'}
 return @{Cash=$ledger.Cash;Orders=0;Positions=0;Operations=0;JournalRecords=@($ledger.Journal).Count;LedgerSha256=(Hash (Join-Path $mutable 'broker/emulator-ledger.json'))}
}
$broker=Broker
function RunHelper($image,[string[]]$arguments,[switch]$Secret){$s=[Diagnostics.ProcessStartInfo]::new($image);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($a in $arguments){$s.ArgumentList.Add($a)};if($Secret){$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile)};$p=[Diagnostics.Process]::Start($s);try{$o=$p.StandardOutput.ReadToEndAsync();$e=$p.StandardError.ReadToEndAsync();if(-not $p.WaitForExit(30000)){throw 'Helper not joined'};$text=$o.GetAwaiter().GetResult();$errors=$e.GetAwaiter().GetResult();if($p.ExitCode -ne 0 -or $text.Length+$errors.Length -gt 1048576){throw 'Helper failed'};return $text}finally{$s.Environment.Remove('PGPASSWORD')|Out-Null;$p.Dispose()}}
function Database(){
 $sql=@"
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$($provision.Claim.RuntimePrincipal)'),'ActiveOtherSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND (state<>'idle' OR xact_start IS NOT NULL)),'PreparedTransactions',(SELECT count(*) FROM pg_prepared_xacts WHERE database=current_database()),'Orders',(SELECT count(*) FROM portfolio.accepted_trade_order)+(SELECT count(*) FROM portfolio_financial.emulator_order)+(SELECT count(*) FROM trade.trade_order),'Fills',(SELECT count(*) FROM trade.trade_fill)+(SELECT count(*) FROM trade.order_execution_fill),'Positions',(SELECT count(*) FROM trade.trade_position)+(SELECT count(*) FROM trade.strategy_position_current),'ActiveEncumbrances',(SELECT count(*) FROM portfolio_financial.financial_encumbrance WHERE status NOT IN('Cancelled','Released','Settled','Retired','Closed')),'SetupOperationReceipts',(SELECT count(*) FROM portfolio_financial.financial_operation_receipt),'CancelledEncumbrances',(SELECT count(*) FROM portfolio_financial.financial_encumbrance WHERE status='Cancelled'),'Cash',(SELECT coalesce(sum(b.balance),0) FROM portfolio_financial.ledger_account_balance b JOIN portfolio_financial.ledger_account a USING(book_id,account_id) WHERE a.category='Cash'),'TrialBalanceDifference',(SELECT coalesce(sum(debit-credit),0) FROM portfolio_financial.ledger_entry),'Outbox',(SELECT count(*) FROM public.event_projector_outbox),'Decisions',(SELECT count(*) FROM trade.es_daily_strategy_operator_decision));
COMMIT;
"@
 $text=RunHelper $psql.Path @('-X','-q','-t','-A','-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql) -Secret;$db=$text|ConvertFrom-Json
 if($db.Database -ne $provision.Claim.PostgresDatabase -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne '7723025304511924384' -or $db.ActiveOtherSessions -ne 0 -or $db.Orders -ne 0 -or $db.Fills -ne 0 -or $db.Positions -ne 0 -or $db.Cash -ne 100000 -or $db.TrialBalanceDifference -ne 0 -or $db.PreparedTransactions -ne 0){throw 'Actual database is not idle zero-order funded state'};return $db
}
$db=Database
if(-not $Execute){@{Preview=$true;Root=$taskRoot;OriginalWorkerPhysicallyJoined=$false;ForcedPhysicalTerminationPlanned=$true;TerminalControllerFence=$terminalFence;OriginalManagedDisposeClaimed=$false;FinancialReconciledClaimed=$false;Broker=$broker;Database=$db;ProcessesStopped=0;DatabaseCommands='ReadOnlyOnly'}|ConvertTo-Json -Depth 10;return}
# Only the root agent executes the following exact-scope operator action after review.
$archive=Join-Path $evidenceBase ('operator-quiescence-short-admitted-'+[Guid]::NewGuid().ToString('N'));NoLinks $evidenceBase;$null=[IO.Directory]::CreateDirectory($archive)
$acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetAccessRuleProtection($true,$false)
foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))};Set-Acl -LiteralPath $archive -AclObject $acl
function WriteNew($p,$v){$f=[IO.File]::Open($p,'CreateNew','Write','None');try{$f.Write([Text.UTF8Encoding]::new($false).GetBytes(($v|ConvertTo-Json -Depth 100)));$f.Flush($true)}finally{$f.Dispose()}}
$ledgerBefore=@{};foreach($f in Files (Join-Path $taskRoot 'financial-lifecycle-controller')|Where-Object {$_.Extension -eq '.json'}){$ledgerBefore[$f.FullName]=Hash $f.FullName}
WriteNew (Join-Path $archive 'intent.json') @{Contract='IM.ShortAdmitted.OperatorQuiescenceIntent.v1';Root=$taskRoot;RunId=$run;NoControllerStateEdits=$true;FinancialSetupMustRemainPreserved=$true;OriginalManagedDisposeClaimed=$false;FinancialReconciledClaimed=$false}
try{
 WriteNew (Join-Path $archive 'actual-flat-funded-setup.json') @{Database=$db;Broker=$broker;OriginalLifetimeSha256=(Hash (Join-Path $protocol 'financial-retained-original-lifetime.json'))}
 $dumpPath=Join-Path $archive 'complete-private-database.dump';$null=RunHelper $dump.Path @('-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'--format=custom','--file',$dumpPath) -Secret
 $f=[IO.File]::OpenRead($dumpPath);try{$b=[byte[]]::new(5);$f.ReadExactly($b);if([Text.Encoding]::ASCII.GetString($b) -ne 'PGDMP'){throw 'Preserved database archive missing'}}finally{$f.Dispose()}
 $null=Database;$null=Broker;$null=ExactProcess $ownership.Actual;$nativeIdentity=$unresolved.ActualNative; $nativeImageHash='4602fd324e4b8abbab7c8bdd8b836448c1701dc827fb8e40e6f414c415ba27d4'; $nativeIdentity|Add-Member -NotePropertyName ExecutableSha256 -NotePropertyValue $nativeImageHash -Force; $null=ExactProcess $nativeIdentity;RequireEvidence (Read (Join-Path $protocol 'financial-retained-original-lifetime.json')) (Read (Join-Path $taskRoot 'root-invocation.json'))

 $null=RequireTerminalFence
 # Explicit operator physical termination, never successful managed cleanup. Preserve the failed ledger.
 $native=ExactProcess $nativeIdentity;$child=ExactProcess $ownership.Actual
 function RequireOriginalChildren($actualOwner,$allowedNative){
  foreach($c in @(Get-CimInstance Win32_Process -Filter ('ParentProcessId='+$actualOwner.Id))){
   if($allowedNative -and $c.ProcessId -eq $allowedNative.ProcessId -and $c.ExecutablePath -eq $allowedNative.ExecutablePath){$null=ExactProcess $allowedNative;continue}
   if($c.ExecutablePath -ne (Join-Path $env:WINDIR 'System32/conhost.exe') -or [Math]::Abs(($c.CreationDate.ToUniversalTime()-$actualOwner.StartTime.ToUniversalTime()).TotalSeconds) -gt 1 -or (Get-AuthenticodeSignature -LiteralPath $c.ExecutablePath).Status -ne 'Valid'){throw 'Unexpected original worker/native child'}
  }
 }
 RequireOriginalChildren $child $nativeIdentity
 RequireOriginalChildren $native $null
 # The pre-stop logical DB dump preserves live PostgreSQL data. Copy immutable JSON evidence before termination; final complete file copy includes every file after all writers stop.
 $beforeCopies=[Collections.Generic.List[object]]::new();foreach($f in Files $taskRoot|Where-Object {$_.Extension -eq '.json' -and -not $_.FullName.StartsWith((Join-Path $taskRoot 'postgres')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)}){$rel=[IO.Path]::GetRelativePath($taskRoot,$f.FullName);$dest=Join-Path (Join-Path $archive 'before-stop-files') $rel;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest));Copy-Item -LiteralPath $f.FullName -Destination $dest;$sha=Hash $f.FullName;if((Hash $dest) -ne $sha){throw 'Pre-stop evidence copy mismatch'};$beforeCopies.Add(@{RelativePath=$rel;Sha256=$sha})};WriteNew (Join-Path $archive 'before-stop-files-manifest.json') $beforeCopies.ToArray()
 $null=RequireTerminalFence;$null=Database;$stableBroker=Broker;if($stableBroker.LedgerSha256 -ne $broker.LedgerSha256){throw 'Broker changed before termination'}
 $native=ExactProcess $nativeIdentity;$child=ExactProcess $ownership.Actual
 RequireOriginalChildren $child $nativeIdentity;RequireOriginalChildren $native $null
 $native.Kill();if(-not $native.WaitForExit(10000)){throw 'Exact native not OS joined'}
 $child=ExactProcess $ownership.Actual;$child.Kill();if(-not $child.WaitForExit(10000)){throw 'Exact worker not OS joined'}
 Gone $nativeIdentity;Gone $ownership.Actual
 $afterDb=Database;if($afterDb.RuntimeSessions -ne 0){throw 'Runtime sessions remain after physical worker join'};$afterBroker=Broker;if($afterBroker.LedgerSha256 -ne $broker.LedgerSha256){throw 'Broker ledger changed'}
 $afterDump=Join-Path $archive 'after-physical-worker-join.dump';$null=RunHelper $dump.Path @('-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'--format=custom','--file',$afterDump) -Secret
 $f=[IO.File]::OpenRead($afterDump);try{$b=[byte[]]::new(5);$f.ReadExactly($b);if([Text.Encoding]::ASCII.GetString($b) -ne 'PGDMP'){throw 'After-worker dump missing'}}finally{$f.Dispose()}
 $null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg;$null=ExactProcess $retained.OriginalController
 $null=RunHelper $signal.Path @([string]$provision.NatsProcessIdentity.ProcessId,[string]$provision.NatsProcessIdentity.StartedUtcTicks,$provision.NatsProcessIdentity.ExecutablePath,$provision.NatsProcessIdentity.ExecutableSha256)
 if(Get-Process -Id 47504 -ErrorAction SilentlyContinue){throw 'Private NATS still live'}
 Pin $gate.PostgresInitializer;$null=RunHelper (Get-Command pwsh).Source @('-NoProfile','-File',$gate.PostgresInitializer.Path,'-Action','Stop','-ComponentRoot',$taskRoot,'-Port','16432')
 if((Get-Process -Id 31916 -ErrorAction SilentlyContinue) -or (Get-NetTCPConnection -State Listen -LocalPort 16432,$gate.PrivateNatsPort -ErrorAction SilentlyContinue)){throw 'Private writers/ports remain live'}
 foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Original controller ledger changed'}}
 $parent=ExactProcess $retained.OriginalController
 foreach($child in @(Get-CimInstance Win32_Process -Filter 'ParentProcessId=29584')){if($child.ExecutablePath -ne (Join-Path $env:WINDIR 'System32/conhost.exe') -or [Math]::Abs(($child.CreationDate.ToUniversalTime()-$parent.StartTime.ToUniversalTime()).TotalSeconds) -gt 1 -or (Get-AuthenticodeSignature -LiteralPath $child.ExecutablePath).Status -ne 'Valid'){throw 'Unexpected original parent child'}}
 $parent.Kill();if(-not $parent.WaitForExit(10000)){throw 'Exact idle parent not joined'}
 $copyRoot=Join-Path $archive 'retained-files';$copies=[Collections.Generic.List[object]]::new()
 foreach($source in Files $taskRoot){$relative=[IO.Path]::GetRelativePath($taskRoot,$source.FullName);if($relative.StartsWith('..') -or [IO.Path]::IsPathFullyQualified($relative)){throw 'Archive path escaped'};$destination=Join-Path $copyRoot $relative;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination));Copy-Item -LiteralPath $source.FullName -Destination $destination;$sha=Hash $source.FullName;if((Hash $destination) -ne $sha){throw 'Preserved file mismatch'};$copies.Add(@{RelativePath=$relative;Bytes=$source.Length;Sha256=$sha})}
 foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Controller ledger changed'}}
 WriteNew (Join-Path $archive 'retained-files-manifest.json') $copies.ToArray()
 WriteNew (Join-Path $archive 'operator-quiescence-proof.json') @{Contract='IM.ShortAdmitted.OperatorQuiescence.v1';Root=$taskRoot;RunId=$run;OperatorQuiesced=$true;ForcedPhysicalTermination=$true;OriginalWorkerOsJoined=$true;OriginalManagedJoinProven=$false;AfterWorkerDump=$afterDump;AfterWorkerDumpSha256=(Hash $afterDump);DatabaseAfterWorkerStop=$afterDb;HappyLifecycleQualified=$false;OriginalManagedDisposeClaimed=$false;FinancialReconciledClaimed=$false;ControllerRetirementClaimed=$false;OriginalControllerLedgerUnchanged=$true;ActualFlatFundedSetup=$db;Broker=$broker;FinancialSetupPreserved=$true;DatabaseDump=$dumpPath;DumpSha256=(Hash $dumpPath);FilesCopied=$copies.Count;DatabasesDropped=$false;FilesDeleted=$false;OriginalFilesRetainedInPlace=$true;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;ExactIdleParentStoppedLast=$true;SourceSha256=(Hash $PSCommandPath)}
 @{OperatorQuiesced=$true;Proof=(Join-Path $archive 'operator-quiescence-proof.json');FinancialReconciledClaimed=$false;OriginalManagedDisposeClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false}|ConvertTo-Json
}catch{WriteNew (Join-Path $archive 'operator-quiescence-incomplete.json') @{Contract='IM.ShortAdmitted.OperatorQuiescenceIncomplete.v1';Root=$taskRoot;RunId=$run;Failure=$_.Exception.Message;FinancialReconciledClaimed=$false;OriginalManagedDisposeClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false};throw}
