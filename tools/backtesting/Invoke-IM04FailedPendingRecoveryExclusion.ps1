param([switch]$Execute,[switch]$SelfTest)
$ErrorActionPreference='Stop'
if($Execute -and $SelfTest){throw 'SelfTest cannot execute'}
$taskRoot='D:\IFM\Backtesting\B3-Control\financial-lifecycle-9825e07b48ce4a2aa374d4e7e66d6de9'
$evidenceRoot='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\minimal-pending-recovery-v2'
$run='cfd312d5-d378-4063-b5fd-45d8beac13be';$namespace='c465e9bc56729579b1292795c6ab6b0c'
$mutable=Join-Path $taskRoot ('runtime/runs/'+$namespace);$protocol=Join-Path $mutable 'financial-lifecycle-protocol'
$gatePath='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\minimal-profit-financial-admission-v1\invocation\root-launch.json'
$ledgerPath=Join-Path $mutable 'broker/emulator-ledger.json';$originalLedger=Join-Path $evidenceRoot 'original-ledger.json'
$ledgerSha='790d9b65d0a7c00f2050160c85179d7ecf542d2002c459fa31c1a630945cf37f'
function Hash([string]$Path){$s=[IO.File]::Open($Path,'Open','Read','Read');try{[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($s))}finally{$s.Dispose()}}
function NoLinks([string]$Path){for($p=[IO.Path]::GetFullPath($Path);$p;$p=[IO.Path]::GetDirectoryName($p)){if(([IO.File]::GetAttributes($p)-band[IO.FileAttributes]::ReparsePoint)){throw 'Linked path refused'}}}
function Read([string]$Path){NoLinks $Path;[IO.File]::ReadAllText($Path)|ConvertFrom-Json -Depth 100}
function FilePin([string]$Path){NoLinks $Path;[ordered]@{Path=[IO.Path]::GetFullPath($Path);Bytes=([IO.FileInfo]::new($Path)).Length;Sha256=Hash $Path}}
function Pin($Value){$p=FilePin $Value.Path;if($p.Bytes-ne$Value.Bytes-or$p.Sha256-cne$Value.Sha256){throw 'Pinned file changed'}}
function NormalizeProcess($Value){[pscustomobject]@{ProcessId=[int]$Value.ProcessId;ProcessStartedUtcTicks=[long]$(if($Value.ProcessStartedUtcTicks){$Value.ProcessStartedUtcTicks}else{$Value.StartedUtcTicks});ExecutablePath=[string]$Value.ExecutablePath;ExecutableSha256=[string]$Value.ExecutableSha256}}
function ExactProcess($Value){$id=NormalizeProcess $Value;$p=Get-Process -Id $id.ProcessId -ErrorAction Stop;$null=$p.SafeHandle;if($p.StartTime.ToUniversalTime().Ticks-ne$id.ProcessStartedUtcTicks-or$p.Path-cne$id.ExecutablePath-or(Hash $p.Path)-cne$id.ExecutableSha256){$p.Dispose();throw 'Original process identity changed'};return $p}
function RequireAbsent($Value){$id=NormalizeProcess $Value;$p=Get-Process -Id $id.ProcessId -ErrorAction SilentlyContinue;if($p){try{if($p.StartTime.ToUniversalTime().Ticks-eq$id.ProcessStartedUtcTicks){throw 'Original submitter remains alive'}}finally{$p.Dispose()}}}
if((Hash $gatePath)-cne'911c3a5ae733c78f99e414c558f09244998c7fbb60db35ee32453f4ce5590214'){throw 'Exact reviewed original gate required'}
$gate=Read $gatePath;$pg=Read (Join-Path $taskRoot 'postgres-owner.json');$provision=Read (Join-Path $mutable 'financial-inputs/provisioning.json')
$retained=Read (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json')
$worker=Read (Join-Path $protocol 'financial-retained-original-lifetime.json');$ownership=Read (Join-Path $protocol 'financial-worker-ownership.json')
$unresolved=Read (Join-Path $mutable 'aggregate-unresolved-originals.json');$wrapper=Read (Join-Path $taskRoot 'root-invocation.json')
$native=NormalizeProcess $unresolved.ActualNative;$native.ExecutableSha256='4602fd324e4b8abbab7c8bdd8b836448c1701dc827fb8e40e6f414c415ba27d4'
function RequireEvidence($W,$R,$P,$O,$N,$Pg,$Provision,$Wrapper){
 if($W.Contract-cne'FinancialRetainedOriginalLifetime.v1'-or$W.Subject.RunId-ne$run-or$W.Subject.ControlGeneration-ne1-or$W.Supervision.Identity.StartOperationId-ne'9825e07b-48ce-4a2a-a374-d4e7e66d6de9'-or$W.Supervision.Identity.SubmittedRequestSha256-cne'14459bc165fc386ad7c98ebb2de279d0245bea02fc18e746a10f53650584a72f'-or$W.Supervision.AdmissionClosed-ne$true-or-not$W.Supervision.Failure-or$W.Supervision.OwnedExpectedWaits-ne0-or$W.Supervision.UntrackedPhysicalEffects-ne$false){throw 'Original failed closed-admission lifetime required'}
 if($R.NoNewBusinessPermission-ne$true-or$P.ProcessId-ne51656-or$P.ProcessStartedUtcTicks-ne639337549661953406-or$P.ExecutableSha256-cne'45952d8e1c1b6eabdd8dc00814a3752e68363fc82f40491c46f49f689d56e5a9'-or$O.ProcessId-ne8236-or$O.ProcessStartedUtcTicks-ne639337549767710764-or$O.ExecutableSha256-cne'd92b3ca30a7804355530e0586edd106cba09a3d9ca16d4f2a0f803e12c2d699d'-or$N.ProcessId-ne16072-or$N.ProcessStartedUtcTicks-ne639337549849719150-or$N.ExecutableSha256-cne'4602fd324e4b8abbab7c8bdd8b836448c1701dc827fb8e40e6f414c415ba27d4'){throw 'Exact original submitter identities required'}
 if($W.Actual.ProcessId-ne$O.ProcessId-or$W.Actual.ProcessStartedUtcTicks-ne$O.ProcessStartedUtcTicks-or$ownership.Subject.RunId-ne$run-or($ownership.Package|ConvertTo-Json -Compress)-cne($gate.ChildPackage|ConvertTo-Json -Compress)){throw 'Exact original worker/package required'}
 if($Wrapper.StopRequested-ne$true-or$Wrapper.Root-cne$taskRoot-or$Wrapper.AdmissionSha256-cne'911c3a5ae733c78f99e414c558f09244998c7fbb60db35ee32453f4ce5590214'-or-not(Test-Path -LiteralPath (Join-Path $taskRoot 'normal-owner-stop.request'))){throw 'Existing original stop request required'}
 if($Pg.ComponentRoot-cne$taskRoot-or$Pg.ProcessId-ne48696-or$Pg.StartedUtcTicks-ne639337549637503511-or$Pg.Port-ne16432-or$Pg.PostgresSystemIdentifier-cne'7723030449246658700'-or$Provision.Claim.RunId-ne$run-or$Provision.Claim.NamespaceKey-cne$namespace-or$Provision.Claim.PostgresDatabase-cne('ifm_backtest_'+$namespace)-or$Provision.Claim.RuntimePrincipal-cne('ifm_bt_rt_'+$namespace)-or$Provision.Claim.MutableDirectory-cne$mutable-or$Provision.Claim.ControllerId-ne'7b172b20-1dad-4472-9091-f6d009d3ef8f'-or$Provision.NatsProcessIdentity.ProcessId-ne25244-or$Provision.NatsProcessIdentity.StartedUtcTicks-ne639337549714850315-or$Provision.NatsProcessIdentity.ServerId-cne'NDFWV6RTK4Y34FZLZAQ2DC3WALLWQJOT7RCALMGQ7YKJEGB6GPJRJ3VT'){throw 'Exact retained infrastructure required'}
}
function TerminalFence($Envelope,$Current){if($Envelope.Epoch-ne1-or$Envelope.ControllerId-ne'7b172b20-1dad-4472-9091-f6d009d3ef8f'-or$Current.RunId-ne$run-or$Current.Generation-ne1-or$Current.OwnerEpoch-ne1-or$Current.StartOperationId-ne'9825e07b-48ce-4a2a-a374-d4e7e66d6de9'-or$Current.Phase-cne'Terminal'-or$Current.Outcome-cne'Failed'-or$Current.Reconciliation-cne'Incomplete'-or$Current.Worker-cne'Unjoined'-or$Current.WorkerIdentity.ProcessId-ne8236){throw 'Original failed terminal controller fence required'}}
function ReadTerminal(){ $control=Join-Path $taskRoot 'financial-lifecycle-controller';$head=Read (Join-Path $control 'head.json');if($head.Sha256-cnotmatch'^[a-f0-9]{64}$'){throw 'Exact controller head required'};$path=Join-Path $control ('snapshots/'+$head.Sha256+'.json');if((Hash $path)-cne$head.Sha256){throw 'Controller envelope hash mismatch'};$envelope=Read $path;$current=($envelope.StateJson|ConvertFrom-Json -Depth 100).Current;TerminalFence $envelope $current;return [pscustomobject]@{Head=$head;Envelope=$envelope;Current=$current;SnapshotPath=$path}}
function RequireLedgerState($L){
 if($L.SubmissionOwnerEpoch-ne2-or$L.CommitRevision-ne10-or$L.AccountAlias-cne'IFM-BACKTEST-ESDAILY-QUALIFICATION'-or$L.Cash-ne99999-or@($L.Orders).Count-ne2-or@($L.Positions).Count-ne1-or@($L.Operations).Count-ne2-or$L.Quarantines){throw 'Exact retained open-position ledger required'}
 $position=$L.Positions[0];$opening=$L.Orders[0];$closing=$L.Orders[1]
 if($position.ContractId-cne'ES20261218'-or$position.SignedQuantity-ne1-or$position.AveragePrice-ne6002.25-or$opening.Request.BrokerOrderId-cne'ESD/101/701/401/1'-or$opening.Request.OperationId-ne'572bac0a-61cd-440c-a49b-985f569a4c00'-or$opening.Filled-ne$true-or$opening.Cancelled-ne$false-or$opening.FilledStrategyUnits-ne1-or$opening.Request.IsClosing-ne$false-or$opening.Request.Legs[0].SignedQuantity-ne1-or$closing.Request.BrokerOrderId-cne'ESD/101/701/1/1'-or$closing.Request.OperationId-ne'd9fce4a0-50ed-4bbb-af21-5739e77bd457'-or$closing.Filled-ne$false-or$closing.Cancelled-ne$false-or$closing.FilledStrategyUnits-ne0-or$closing.Request.IsClosing-ne$true-or$closing.Request.Legs[0].SignedQuantity-ne-1-or$closing.Limit-ne-6027.25-or$closing.Request.ComponentId-ne'11a51f16-4be6-4713-b926-41d35e9f5e9f'){throw 'Existing filled opening and pending close identities required'}
}
function Broker(){if((Hash $originalLedger)-cne$ledgerSha-or(Hash $ledgerPath)-cne$ledgerSha){throw 'Original broker bytes changed'};$l=Read $ledgerPath;RequireLedgerState $l;return FilePin $ledgerPath}
$parent=NormalizeProcess $retained.OriginalController;$child=NormalizeProcess $ownership.Actual
$priorPath=Join-Path $evidenceRoot 'prior-recovery-owner.json';$prior=Read $priorPath;$recoveryOwner=NormalizeProcess $prior.Owner
$oldProofPath='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\minimal-pending-recovery-v1\physical-exclusion-proof.json'
if((Hash $oldProofPath)-cne'a8403eb16020ad6269741a0ff291c95e98055fca5928fc02e5ec71cd3dd1dfc2'){throw 'Qualified original-three exclusion required'}
$oldProof=Read $oldProofPath
function RequireRecoveryOwner($Owner,$Failure){
 if($Owner.ProcessId-ne23212-or$Owner.ProcessStartedUtcTicks-ne639337570017644374-or$Owner.ExecutablePath-cne'C:\Program Files\dotnet\dotnet.exe'-or$Owner.ExecutableSha256-cne'918cd72751776db91ae11360944a7a559235320d243751321ed04bcaa390a962'-or$Failure.FinancialStartEntered-ne$true-or$Failure.ResourcesRetained-ne$true-or$Failure.Failure-notlike'*GrantOrRecoveryNotReady*'){throw 'Exact prior failed recovery owner required'}
 Pin $prior.Packet;Pin $prior.Failure
 if($prior.Packet.Sha256-cne'4d4a963c7fb3e6f31d50d73d7587f37c08fdfd2044a4b4613afd46ba7951e309'){throw 'Exact failed recovery packet required'}
 $packet=Read $prior.Packet.Path;foreach($pin in $packet.RuntimeFiles){Pin $pin}
 if($packet.Contract-cne'IM.IsolatedPendingCloseRecovery.v1'-or$packet.StrategyReplayAllowed-ne$false-or$packet.LiveLedger-cne$ledgerPath){throw 'Exact old closing-only packet required'}
 foreach($name in @('recovery-owner.json','genuine-quote-applied.json','existing-close-already-filled.json','matched-close-intent.json','recovery-result.json')){if(Test-Path -LiteralPath (Join-Path $packet.OutputDirectory $name)){throw 'Unexpected financial continuation evidence'}}
}
function RequireFailedRecoveryProcess(){
 RequireRecoveryOwner $recoveryOwner (Read $prior.Failure.Path)
 $p=ExactProcess $recoveryOwner;$actual=Get-CimInstance Win32_Process -Filter 'ProcessId=23212';$expected='"C:\Program Files\dotnet\dotnet.exe" D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\minimal-pending-recovery-v1\runner-build\Runner.dll D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\minimal-pending-recovery-v1\final-v1\packet.json 4d4a963c7fb3e6f31d50d73d7587f37c08fdfd2044a4b4613afd46ba7951e309 --execute'
 if($actual.CommandLine-cne$expected){$p.Dispose();throw 'Exact failed recovery command line required'};return $p
}
RequireRecoveryOwner $recoveryOwner (Read $prior.Failure.Path)

RequireEvidence $worker $retained $parent $child $native $pg $provision $wrapper
$terminal=ReadTerminal;$broker=Broker
if($SelfTest){
 $checks=[Collections.Generic.List[string]]::new()
 foreach($name in @('AdmissionClosed','NoNewBusiness','StopRequested','ParentIdentity','WorkerIdentity','NativeIdentity','PostgresIdentity','NatsIdentity','DatabaseScope','PrincipalScope')){
  $w=$worker|ConvertTo-Json -Depth 100|ConvertFrom-Json -Depth 100;$r=$retained|ConvertTo-Json -Depth 100|ConvertFrom-Json -Depth 100;$p=$parent.PSObject.Copy();$c=$child.PSObject.Copy();$n=$native.PSObject.Copy();$g=$pg.PSObject.Copy();$v=$provision|ConvertTo-Json -Depth 100|ConvertFrom-Json -Depth 100;$b=$wrapper.PSObject.Copy()
  switch($name){'AdmissionClosed'{$w.Supervision.AdmissionClosed=$false};'NoNewBusiness'{$r.NoNewBusinessPermission=$false};'StopRequested'{$b.StopRequested=$false};'ParentIdentity'{$p.ProcessStartedUtcTicks++};'WorkerIdentity'{$c.ProcessStartedUtcTicks++};'NativeIdentity'{$n.ProcessId++};'PostgresIdentity'{$g.ProcessId++};'NatsIdentity'{$v.NatsProcessIdentity.ProcessId++};'DatabaseScope'{$v.Claim.PostgresDatabase='another_database'};'PrincipalScope'{$v.Claim.RuntimePrincipal='another_principal'}}
  $rejected=$false;try{RequireEvidence $w $r $p $c $n $g $v $b}catch{$rejected=$true};if(-not$rejected){throw "Negative guard failed: $name"};$checks.Add($name)
 }
 foreach($name in @('FlatPosition','WrongCash','DuplicateClose','ChangedCloseId','ClosingAlreadyFilled')){$l=Read $originalLedger;switch($name){'FlatPosition'{$l.Positions[0].SignedQuantity=0};'WrongCash'{$l.Cash=100000};'DuplicateClose'{$l.Orders+=@($l.Orders[1])};'ChangedCloseId'{$l.Orders[1].Request.OperationId=[Guid]::NewGuid().ToString()};'ClosingAlreadyFilled'{$l.Orders[1].Filled=$true}};$rejected=$false;try{RequireLedgerState $l}catch{$rejected=$true};if(-not$rejected){throw "Negative ledger guard failed: $name"};$checks.Add($name)}
 $bad=$terminal.Current.PSObject.Copy();$bad.Outcome='Passed';$rejected=$false;try{TerminalFence $terminal.Envelope $bad}catch{$rejected=$true};if(-not$rejected){throw 'Negative terminal guard failed'};$checks.Add('TerminalPassedRefused')
 foreach($name in @('RecoveryProcessStart','RecoveryProcessImage','RecoveryFailureReason')){$owner=$recoveryOwner.PSObject.Copy();$failure=Read $prior.Failure.Path;switch($name){'RecoveryProcessStart'{$owner.ProcessStartedUtcTicks++};'RecoveryProcessImage'{$owner.ExecutableSha256='a'*64};'RecoveryFailureReason'{$failure.Failure='another failure'}};$rejected=$false;try{RequireRecoveryOwner $owner $failure}catch{$rejected=$true};if(-not$rejected){throw "Negative recovery guard failed: $name"};$checks.Add($name)}
 [ordered]@{SelfTest=$true;NegativeChecks=@($checks);Passed=$true;ProcessesStopped=0;DatabaseCommands=0;FinancialMutations=0}|ConvertTo-Json -Depth 5;return
}
function Helper([string]$Name){$pins=@($gate.Pins|Where-Object {[IO.Path]::GetFileName($_.Path)-ceq$Name});if($pins.Count-ne1){throw 'Exact pinned helper required'};Pin $pins[0];return $pins[0]}
$psql=Helper 'psql.exe';$dump=Helper 'pg_dump.exe'
function RequireInfrastructure(){foreach($id in @($pg,$provision.NatsProcessIdentity)){$p=ExactProcess $id;$p.Dispose()};if((Hash $provision.NatsProcessIdentity.ConfigPath)-cne$provision.NatsProcessIdentity.ConfigSha256){throw 'Retained NATS configuration changed'}}
function RunHelper([string]$Image,[string[]]$Arguments){$s=[Diagnostics.ProcessStartInfo]::new($Image);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($a in $Arguments){$s.ArgumentList.Add($a)};$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile);$p=[Diagnostics.Process]::Start($s);try{$out=$p.StandardOutput.ReadToEndAsync();$err=$p.StandardError.ReadToEndAsync();if(-not$p.WaitForExit(60000)){throw 'Read-only helper did not join; originals retained'};$text=$out.GetAwaiter().GetResult();$errors=$err.GetAwaiter().GetResult();if($p.ExitCode-ne0-or$text.Length+$errors.Length-gt1048576){throw 'Read-only helper failed'};return $text}finally{$s.Environment.Remove('PGPASSWORD')|Out-Null;$p.Dispose()}}
function Database(){
 $sql=@"
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$($provision.Claim.RuntimePrincipal)'),'ActiveOtherSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND (state<>'idle' OR xact_start IS NOT NULL)),'PreparedTransactions',(SELECT count(*) FROM pg_prepared_xacts WHERE database=current_database()),'FinancialSourceCounts',json_build_object('EventLog',(SELECT count(*) FROM event_log),'AcceptedOrders',(SELECT count(*) FROM portfolio.accepted_trade_order),'EmulatorOrders',(SELECT count(*) FROM portfolio_financial.emulator_order),'TradeOrders',(SELECT count(*) FROM trade.trade_order),'TradeFills',(SELECT count(*) FROM trade.trade_fill),'ExecutionFills',(SELECT count(*) FROM trade.order_execution_fill),'TradePositions',(SELECT count(*) FROM trade.trade_position),'StrategyPositions',(SELECT count(*) FROM trade.strategy_position_current),'PostingReceipts',(SELECT count(*) FROM portfolio_financial.ledger_posting_receipt),'OperationReceipts',(SELECT count(*) FROM portfolio_financial.financial_operation_receipt),'LedgerEntries',(SELECT count(*) FROM portfolio_financial.ledger_entry),'LedgerCash',(SELECT coalesce(sum(b.balance),0) FROM portfolio_financial.ledger_account_balance b JOIN portfolio_financial.ledger_account a USING(book_id,account_id) WHERE a.category='Cash'),'TrialBalanceDifference',(SELECT coalesce(sum(debit-credit),0) FROM portfolio_financial.ledger_entry),'AuditEvents',(SELECT count(*) FROM trade.es_daily_strategy_projection_event),'Decisions',(SELECT count(*) FROM trade.es_daily_strategy_operator_decision)));
COMMIT;
"@
 $v=(RunHelper $psql.Path @('-X','-q','-t','-A','-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql))|ConvertFrom-Json
 if($v.Database-cne$provision.Claim.PostgresDatabase-or$v.Principal-cne$pg.Administrator-or$v.SystemIdentifier-cne'7723030449246658700'-or$v.ActiveOtherSessions-ne0-or$v.PreparedTransactions-ne0){throw 'Exact idle original database without active/prepared transactions required'};return $v
}
function RequireOriginalChildren($Owner){foreach($c in @(Get-CimInstance Win32_Process -Filter ('ParentProcessId='+$Owner.Id))){$known=@($parent,$child,$native,(NormalizeProcess $pg),(NormalizeProcess $provision.NatsProcessIdentity))|Where-Object {$_.ProcessId-eq$c.ProcessId};if($known.Count-eq1){$p=ExactProcess $known[0];$p.Dispose();continue};if(-not([string]::Equals($c.ExecutablePath,(Join-Path $env:WINDIR 'System32/conhost.exe'),[StringComparison]::OrdinalIgnoreCase))-or[Math]::Abs(($c.CreationDate.ToUniversalTime()-$Owner.StartTime.ToUniversalTime()).TotalSeconds)-gt1-or(Get-AuthenticodeSignature -LiteralPath $c.ExecutablePath).Status-ne'Valid'){throw 'Unexpected original submitter child; nothing further may stop'}}}
RequireInfrastructure
foreach($id in @($native,$child,$parent)){RequireAbsent $id};$p=RequireFailedRecoveryProcess;RequireOriginalChildren $p;$p.Dispose()
$beforeDb=Database
if(-not$Execute){[ordered]@{Preview=$true;OriginalRunId=$run;Root=$taskRoot;OriginalLedger=$broker;OpenPositionPreserved=$true;PendingClosingOrderPreserved=$true;TerminalControllerOutcome=$terminal.Current.Outcome;SupervisorAdmissionClosed=$worker.Supervision.AdmissionClosed;NoNewBusinessPermission=$retained.NoNewBusinessPermission;StopOrder=@($recoveryOwner.ProcessId);OriginalThreeAlreadyExcluded=$true;PostgresMustRemainRunning=48696;NatsMustRemainRunning=25244;Database=$beforeDb;ProcessesStopped=0;DatabaseCommands='ReadOnlyOnly';FinancialMutations=0}|ConvertTo-Json -Depth 8;return}
# ROOT executes only after source review, negative guards and read-only preview.
$proofPath=Join-Path $evidenceRoot 'physical-exclusion-proof.json';if(Test-Path -LiteralPath $proofPath){throw 'Immutable physical exclusion proof already exists'}
$archive=Join-Path $evidenceRoot ('physical-exclusion-artifacts-'+[Guid]::NewGuid().ToString('N'));NoLinks $evidenceRoot;$null=[IO.Directory]::CreateDirectory($archive)
$acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetAccessRuleProtection($true,$false)
foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))};Set-Acl -LiteralPath $archive -AclObject $acl
function WriteNew([string]$Path,$Value){$f=[IO.File]::Open($Path,'CreateNew','Write','None');try{$f.Write([Text.UTF8Encoding]::new($false).GetBytes(($Value|ConvertTo-Json -Depth 100)));$f.Flush($true)}finally{$f.Dispose()}}
function Dump([string]$Path){$null=RunHelper $dump.Path @('-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'--format=custom','--file',$Path);$f=[IO.File]::OpenRead($Path);try{$header=[byte[]]::new(5);$f.ReadExactly($header);if([Text.Encoding]::ASCII.GetString($header)-cne'PGDMP'){throw 'Complete logical PostgreSQL dump required'}}finally{$f.Dispose()};return FilePin $Path}
try{
 $jsonPaths=@($priorPath,$prior.Packet.Path,$prior.Failure.Path,$oldProofPath,$gatePath,(Join-Path $taskRoot 'root-invocation.json'),(Join-Path $taskRoot 'financial-lifecycle-owner-execution.json'),(Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json'),(Join-Path $taskRoot 'postgres-owner.json'),(Join-Path $mutable 'financial-inputs/provisioning.json'),(Join-Path $protocol 'financial-retained-original-lifetime.json'),(Join-Path $protocol 'financial-worker-ownership.json'),(Join-Path $mutable 'aggregate-unresolved-originals.json'),$ledgerPath,$originalLedger,(Join-Path $taskRoot 'financial-lifecycle-controller/head.json'),$terminal.SnapshotPath)
 $copied=[Collections.Generic.List[object]]::new();$i=0;foreach($p in $jsonPaths){$before=FilePin $p;$dest=Join-Path $archive ('json-'+$i.ToString('D2')+'-'+[IO.Path]::GetFileName($p));[IO.File]::Copy($p,$dest,$false);$after=FilePin $dest;if($before.Bytes-ne$after.Bytes-or$before.Sha256-cne$after.Sha256){throw 'Critical JSON preservation changed'};$copied.Add([pscustomobject]@{Original=$before;Copy=$after});$i++}
 WriteNew (Join-Path $archive 'pinned-json-copies.json') @($copied)
 $beforeDump=Dump (Join-Path $archive 'before-physical-exclusion.dump')
 $null=ReadTerminal;$null=Broker;$freshDb=Database;if(($freshDb.FinancialSourceCounts|ConvertTo-Json -Compress)-cne($beforeDb.FinancialSourceCounts|ConvertTo-Json -Compress)){throw 'Financial source counts changed before exclusion'}
 RequireEvidence (Read (Join-Path $protocol 'financial-retained-original-lifetime.json')) $retained $parent $child $native $pg $provision $wrapper
 RequireInfrastructure
 foreach($id in @($native,$child,$parent)){RequireAbsent $id};$p=RequireFailedRecoveryProcess;RequireOriginalChildren $p;$p.Dispose()
 $excluded=[Collections.Generic.List[object]]::new();foreach($old in $oldProof.ExcludedOriginalSubmitters){RequireAbsent $old.Original;$excluded.Add($old)}
 foreach($id in @($recoveryOwner)){
  $null=Broker;$null=ReadTerminal;RequireInfrastructure
  $p=RequireFailedRecoveryProcess;RequireOriginalChildren $p
  try{$p.Kill();if(-not$p.WaitForExit(10000)){throw 'Exact original submitter did not become physically absent'}}finally{$p.Dispose()}
  RequireAbsent $id;$excluded.Add([pscustomobject]@{Original=$id;OriginalAbsent=$true})
 }
 foreach($id in @($native,$child,$parent,$recoveryOwner)){RequireAbsent $id};RequireInfrastructure
 $afterLedger=Broker;$afterDb=Database
 if($afterDb.RuntimeSessions-ne0-or($afterDb.FinancialSourceCounts|ConvertTo-Json -Compress)-cne($beforeDb.FinancialSourceCounts|ConvertTo-Json -Compress)){throw 'Runtime sessions remain or financial source counts changed'}
 foreach($copy in $copied){Pin $copy.Original}
 $afterDump=Dump (Join-Path $archive 'after-physical-exclusion.dump');$finalDb=Database;$finalLedger=Broker
 if($finalDb.RuntimeSessions-ne0-or($finalDb.FinancialSourceCounts|ConvertTo-Json -Compress)-cne($beforeDb.FinancialSourceCounts|ConvertTo-Json -Compress)){throw 'Final financial source counts changed'}
 RequireInfrastructure;foreach($id in @($native,$child,$parent,$recoveryOwner)){RequireAbsent $id}
 $proof=[ordered]@{Contract='IM.RetainedOriginalSubmittersExcluded.v1';OriginalRunId=$run;Root=$taskRoot;PhysicalExclusionComplete=$true;OriginalLedgerUnchanged=$true;OriginalLedgerAfter=$finalLedger;ExcludedOriginalSubmitters=@($excluded);PriorRecoveryFailure=$prior.Failure;PriorRecoveryPacket=$prior.Packet;PriorRecoveryOwner=$recoveryOwner;OriginalThreeExclusionProof=(FilePin $oldProofPath);DatabaseBefore=$beforeDb;DatabaseAfter=$finalDb;DatabaseDumpBefore=$beforeDump;DatabaseDumpAfter=$afterDump;PinnedJsonCopies=(FilePin (Join-Path $archive 'pinned-json-copies.json'));PostgresRemainsRunning=48696;NatsRemainsRunning=25244;OriginalFilesPreservedInPlace=$true;NoLiveDatabaseOrNatsLogsCopied=$true;DatabaseMutations=0;FinancialMutations=0;ManagedJoinClaimed=$false;ReconciledClaimed=$false;RetiredClaimed=$false;LifecyclePassedClaimed=$false;Script=(FilePin $PSCommandPath)}
 WriteNew $proofPath $proof
 [ordered]@{PhysicalExclusionComplete=$true;Proof=(FilePin $proofPath);PostgresRemainsRunning=48696;NatsRemainsRunning=25244;FinancialReconciledClaimed=$false}|ConvertTo-Json -Depth 5
}catch{WriteNew (Join-Path $archive 'physical-exclusion-incomplete.json') @{Contract='IM.RetainedPhysicalExclusionIncomplete.v1';OriginalRunId=$run;Failure=$_.Exception.Message;PhysicalExclusionComplete=$false;OriginalFilesPreservedInPlace=$true;FinancialMutations=0};throw}
