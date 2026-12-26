param([switch]$Execute,[switch]$SelfTest)
$ErrorActionPreference='Stop'
if($Execute -and $SelfTest){throw 'SelfTest cannot execute'}
$taskRoot='D:\IFM\Backtesting\B3-Control\financial-lifecycle-5820d3c245394b0ebd7fa9645ac50d8d'
$run='0df4d2aa-4a75-4e8f-b05c-afc3ef178863';$namespace='9f526c244c1de08a8d19120d9cd93c9d'
$mutable=Join-Path $taskRoot ('runtime/runs/'+$namespace)
$evidenceBase='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z'
$admissionPath=Join-Path $evidenceBase 'im04-profit-attempt-v6/root-launch.json'
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function NoLinks([string]$Path){for($part=[IO.Path]::GetFullPath($Path);$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked path refused'}}}
function Pin($p){NoLinks $p.Path;if((Get-Item -LiteralPath $p.Path).Length -ne $p.Bytes -or (Hash $p.Path) -ne $p.Sha256){throw 'Pinned file changed'}}
function ReadJson([string]$Path){NoLinks $Path;Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json -Depth 100}
function ExactProcess($identity){$ticks=if($identity.ProcessStartedUtcTicks){$identity.ProcessStartedUtcTicks}else{$identity.StartedUtcTicks};$p=Get-Process -Id ([int]$identity.ProcessId) -ErrorAction Stop;$null=$p.SafeHandle;if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or -not [IO.Path]::GetFullPath($p.Path).Equals([IO.Path]::GetFullPath($identity.ExecutablePath),[StringComparison]::OrdinalIgnoreCase) -or (Hash $p.Path) -ne $identity.ExecutableSha256){throw 'Original process identity changed'};return $p}
function ChildAbsent($identity){$p=Get-Process -Id ([int]$identity.ProcessId) -ErrorAction SilentlyContinue;if($p -and $p.StartTime.ToUniversalTime().Ticks -eq $identity.ProcessStartedUtcTicks){throw 'Original child is alive'}}
function Files([string]$Root){NoLinks $Root;$q=[Collections.Generic.Queue[string]]::new();$q.Enqueue($Root);while($q.Count){foreach($item in Get-ChildItem -LiteralPath $q.Dequeue() -Force){if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked source refused'};if($item.PSIsContainer){$q.Enqueue($item.FullName)}else{$item}}}}
if((Hash $admissionPath) -ne 'df827fc70c8b63291c7b8b98e9179ae76e92eb3356df4f994d7e5d4da2fa43be'){throw 'Reviewed admission changed'}
$admission=ReadJson $admissionPath
$ownership=ReadJson (Join-Path $mutable 'financial-lifecycle-protocol/financial-worker-ownership.json')
$lifetime=ReadJson (Join-Path $mutable 'financial-lifecycle-protocol/financial-retained-original-lifetime.json')
$retained=ReadJson (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json')
$provision=ReadJson (Join-Path $mutable 'financial-inputs/provisioning.json');$pg=ReadJson (Join-Path $taskRoot 'postgres-owner.json')
$control=ReadJson (Join-Path $mutable 'financial-inputs/pretrade-control.json');$nativeClosure=ReadJson (Join-Path $mutable 'financial-inputs/native-closure.json')
function RequireScope($life){
 if(($ownership.Actual|ConvertTo-Json -Compress) -ne ($life.Actual|ConvertTo-Json -Compress) -or $ownership.Subject.RunId -ne $run -or $ownership.Subject.ControlGeneration -ne 1 -or ($ownership.Package|ConvertTo-Json -Compress) -ne ($admission.ChildPackage|ConvertTo-Json -Compress)){throw 'Ownership/package crossmatch required'}
 if($life.Subject.RunId -ne $run -or $life.FinancialReadiness -ne $false -or -not $life.Supervision.AdmissionClosed -or $life.Supervision.Phase -ne 'Cleanup' -or $life.Actual.ProcessId -ne 30892 -or $life.Actual.ProcessStartedUtcTicks -ne 639337497790105644){throw 'Exact closed source-only child required'}
 if($retained.OriginalController.ProcessId -ne 27888 -or $retained.OriginalController.ProcessStartedUtcTicks -ne 639337497690779575 -or -not $retained.NoNewBusinessPermission -or $control.Subject.RunId -ne $run -or $control.WorkerToken -ne $ownership.WorkerToken -or $control.ControllerEpoch -ne 1){throw 'Exact retained controller required'}
 if($provision.Claim.RunId -ne $run -or $provision.Claim.NamespaceKey -ne $namespace -or $provision.Claim.MutableDirectory -ne $mutable -or $pg.ComponentRoot -ne $taskRoot -or $pg.PostgresSystemIdentifier -ne '7723008142422092064' -or $pg.ProcessId -ne 43884 -or $pg.Port -ne 16432 -or $provision.NatsProcessIdentity.ProcessId -ne 38152 -or $provision.NatsProcessIdentity.StartedUtcTicks -ne 639337497739471910 -or $provision.NatsProcessIdentity.ServerId -ne 'NCV73WSUNENEGLNQAX2A4YEHERVDC6EOS5OD2JFDWZSV55W2JRYI7SWH'){throw 'Exact private infrastructure required'}
 if(Test-Path (Join-Path $mutable 'aggregate-financial-observed.json')){throw 'Startup financial scope was reached'}
 foreach($path in @('broker/emulator-ledger.json','emulator-ledger.json','financial-owners-bound.json')){if(Test-Path (Join-Path $mutable $path)){throw 'Business ledger/owner exists'}}
}
RequireScope $lifetime
foreach($p in @($admission.OwnerExecutable,$admission.ParentPackage,$admission.ChildPackage,$admission.PostgresInitializer,$ownership.Package,$nativeClosure.Executable)){Pin $p}
foreach($package in @($admission.ParentPackage,$admission.ChildPackage)){foreach($p in (ReadJson $package.Path).Files){Pin $p}}
function HelperPin([string]$Name){$p=@($admission.Pins|Where-Object {[IO.Path]::GetFileName($_.Path) -eq $Name});if($p.Count -ne 1){throw 'Exact helper missing'};Pin $p[0];$p[0]}
$signal=HelperPin 'CaseResource.ConsoleSignal.exe';$psql=HelperPin 'psql.exe';$dump=HelperPin 'pg_dump.exe'
foreach($pin in $admission.Pins|Where-Object {[IO.Path]::GetDirectoryName($_.Path) -eq [IO.Path]::GetDirectoryName($signal.Path)}){Pin $pin}
$nativeLive=Get-Process -Id 49424 -ErrorAction Stop
$nativeIdentity=@{ProcessId=49424;ProcessStartedUtcTicks=639337497870546222;ExecutablePath=$nativeClosure.Executable.Path;ExecutableSha256=$nativeClosure.Executable.Sha256}
if((Get-CimInstance Win32_Process -Filter 'ProcessId=49424').ParentProcessId -ne 30892){throw 'Original native parent changed'}
$null=ExactProcess $nativeIdentity;$null=ExactProcess $ownership.Actual;$null=ExactProcess $retained.OriginalController;$null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg
if((Hash $provision.NatsProcessIdentity.ConfigPath) -ne $provision.NatsProcessIdentity.ConfigSha256){throw 'NATS config changed'}
function ExactConsole(){
 $p=Get-Process -Id 34448 -ErrorAction Stop;$null=$p.SafeHandle
 $expected=Join-Path $env:WINDIR 'System32/conhost.exe'
 $signature=Get-AuthenticodeSignature -LiteralPath $p.Path
 if($p.StartTime.ToUniversalTime().Ticks -ne 639337497690880088 -or $p.Path -ne $expected -or $signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Microsoft Windows,*' -or (Get-CimInstance Win32_Process -Filter 'ProcessId=34448').ParentProcessId -ne 27888){throw 'Exact original signed console required'}
 return $p
}
$null=ExactConsole
if($SelfTest){$n=0;foreach($field in @('FinancialReadiness','AdmissionClosed')){$copy=$lifetime|ConvertTo-Json -Depth 50|ConvertFrom-Json -Depth 50;if($field -eq 'FinancialReadiness'){$copy.FinancialReadiness=$true}else{$copy.Supervision.AdmissionClosed=$false};$rejected=$false;try{RequireScope $copy}catch{$rejected=$true};if(-not $rejected){throw 'Negative guard failed'};$n++};@{SelfTest=$true;NegativeChecks=$n;ProcessesStopped=0;DatabaseCommands=0}|ConvertTo-Json;return}
if(-not $Execute){@{Mode='Preview';ExactScopeValidated=$true;Root=$taskRoot;RunId=$run;Child=30892;Native=49424;Parent=27888;Nats=38152;Postgres=43884;ProcessesStopped=0;DatabaseCommands=0;OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;ControllerStateUnchanged=$true}|ConvertTo-Json;return}
$archive=Join-Path $evidenceBase ('operator-quiescence-v6-'+[Guid]::NewGuid().ToString('N'));$null=[IO.Directory]::CreateDirectory($archive)
$acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetAccessRuleProtection($true,$false)
foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))};Set-Acl -LiteralPath $archive -AclObject $acl
function WriteNew([string]$Path,$Value){$f=[IO.File]::Open($Path,'CreateNew','Write','None');try{$f.Write([Text.UTF8Encoding]::new($false).GetBytes(($Value|ConvertTo-Json -Depth 50)));$f.Flush($true)}finally{$f.Dispose()}}
function RunHelper([string]$Image,[string[]]$Arguments,[switch]$Secret){
 $s=[Diagnostics.ProcessStartInfo]::new($Image);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($argument in $Arguments){$s.ArgumentList.Add($argument)}
 if($Secret){$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile)}
 $p=[Diagnostics.Process]::new();$p.StartInfo=$s
 try{if(-not $p.Start()){throw 'Helper did not start'};$a=$p.StandardOutput.ReadToEndAsync();$b=$p.StandardError.ReadToEndAsync();if(-not $p.WaitForExit(30000)){throw 'Helper unjoined; original resources retained'};$text=$a.GetAwaiter().GetResult();$errors=$b.GetAwaiter().GetResult();if($text.Length+$errors.Length -gt 1048576 -or $p.ExitCode -ne 0){throw 'Normal helper failed'};return $text}finally{$p.Dispose();$s.Environment.Remove('PGPASSWORD')|Out-Null}
}

function ReadSourceOnlyDatabase(){
 $principal=$provision.Claim.RuntimePrincipal
 $sql=@"
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'ActiveWriters',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND state<>'idle'),'Outbox',(SELECT count(*) FROM public.event_projector_outbox),'UnexpectedEvents',(SELECT count(*) FROM public.event_log l JOIN public.event_name_id n USING(eventnameid) WHERE n.eventname NOT IN ('BrokerAccountOperationAppliedEvent','EsDailyFramesObservedEvent','EsDailySessionStateSnapshottedEvent','FuturesContractAddedEvent','InstrumentDefinitionCatalogPublishedEvent')),'SourceEvents',(SELECT count(*) FROM public.event_log l JOIN public.event_name_id n USING(eventnameid) WHERE n.eventname='EsDailyFramesObservedEvent'),'Orders',(SELECT count(*) FROM portfolio.accepted_trade_order)+(SELECT count(*) FROM portfolio_financial.emulator_order)+(SELECT count(*) FROM trade.trade_order),'Fills',(SELECT count(*) FROM trade.trade_fill)+(SELECT count(*) FROM trade.order_execution_fill),'Positions',(SELECT count(*) FROM trade.trade_position)+(SELECT count(*) FROM trade.strategy_position_current),'FinancialOperations',(SELECT count(*) FROM portfolio_financial.financial_operation_receipt)+(SELECT count(*) FROM portfolio_financial.financial_encumbrance),'StrategyDecisions',(SELECT count(*) FROM trade.es_daily_strategy_operator_decision));
COMMIT;
"@
 $text=RunHelper $psql.Path @('-X','-q','-t','-A','-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql) -Secret;$db=$text|ConvertFrom-Json
 if($db.Database -ne ('ifm_backtest_'+$namespace) -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne '7723008142422092064' -or $db.ActiveWriters -ne 0 -or $db.Outbox -ne 0 -or $db.UnexpectedEvents -ne 0 -or $db.Orders -ne 0 -or $db.Fills -ne 0 -or $db.Positions -ne 0 -or $db.FinancialOperations -ne 0 -or $db.StrategyDecisions -ne 0){throw 'Actual scope is not idle source-only zero-material state'};return $db
}
$ledgerBefore=@{};foreach($f in Files (Join-Path $taskRoot 'financial-lifecycle-controller')|Where-Object {$_.Extension -eq '.json'}){$ledgerBefore[$f.FullName]=Hash $f.FullName}
WriteNew (Join-Path $archive 'intent.json') @{Contract='IM04.SourceOnlyOperatorQuiescenceIntent.v1';Root=$taskRoot;RunId=$run;OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;NoControllerStateEdits=$true}
try{
 $db=ReadSourceOnlyDatabase;WriteNew (Join-Path $archive 'actual-source-only-database.json') $db
 $dumpPath=Join-Path $archive 'complete-private-database.dump';$null=RunHelper $dump.Path @('-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'--format=custom','--file',$dumpPath) -Secret
 $f=[IO.File]::OpenRead($dumpPath);try{$bytes=[byte[]]::new(5);$f.ReadExactly($bytes);if([Text.Encoding]::ASCII.GetString($bytes) -ne 'PGDMP'){throw 'Database archive missing'}}finally{$f.Dispose()}
 $null=ReadSourceOnlyDatabase;RequireScope (ReadJson (Join-Path $mutable 'financial-lifecycle-protocol/financial-retained-original-lifetime.json'))
 foreach($identity in @($nativeIdentity,$ownership.Actual)){$p=ExactProcess $identity;$p.Kill();if(-not $p.WaitForExit(10000)){throw 'Exact original source owner did not exit'}}
 $null=ReadSourceOnlyDatabase;$null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg
 $null=RunHelper $signal.Path @([string]$provision.NatsProcessIdentity.ProcessId,[string]$provision.NatsProcessIdentity.StartedUtcTicks,$provision.NatsProcessIdentity.ExecutablePath,$provision.NatsProcessIdentity.ExecutableSha256)
 if(Get-Process -Id 38152 -ErrorAction SilentlyContinue){throw 'Original NATS still live'}
 Pin $admission.PostgresInitializer;$null=RunHelper (Get-Command pwsh).Source @('-NoProfile','-File',$admission.PostgresInitializer.Path,'-Action','Stop','-ComponentRoot',$taskRoot,'-Port','16432')
 if((Get-Process -Id 43884 -ErrorAction SilentlyContinue) -or (Get-NetTCPConnection -State Listen -LocalPort 16432,$admission.PrivateNatsPort -ErrorAction SilentlyContinue)){throw 'Owned infrastructure still live'}
 foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Original controller changed'}}
 $parentForConsole=ExactProcess $retained.OriginalController
 foreach($console in @(Get-CimInstance Win32_Process -Filter 'ParentProcessId=27888')){if($console.ExecutablePath -ne 'C:\Windows\system32\conhost.exe' -or [Math]::Abs(($console.CreationDate.ToUniversalTime()-$parentForConsole.StartTime.ToUniversalTime()).TotalSeconds) -gt 1 -or (Get-AuthenticodeSignature -LiteralPath $console.ExecutablePath).Status -ne 'Valid'){throw 'Unexpected parent child remains'}}
 $p=ExactProcess $retained.OriginalController;$p.Kill();if(-not $p.WaitForExit(10000)){throw 'Original idle parent did not exit'}
 $copyRoot=Join-Path $archive 'retained-files';$copies=[Collections.Generic.List[object]]::new()
 foreach($source in Files $taskRoot){$relative=[IO.Path]::GetRelativePath($taskRoot,$source.FullName);if($relative.StartsWith('..') -or [IO.Path]::IsPathFullyQualified($relative)){throw 'Archive path escaped'};$destination=Join-Path $copyRoot $relative;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination));Copy-Item -LiteralPath $source.FullName -Destination $destination;$sha=Hash $source.FullName;if((Hash $destination) -ne $sha){throw 'Copy failed'};$copies.Add(@{RelativePath=$relative;Bytes=$source.Length;Sha256=$sha})}
 foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Controller state changed'}}
 WriteNew (Join-Path $archive 'retained-files-manifest.json') $copies.ToArray()
 $proof=@{Contract='IM04.SourceOnlyOperatorQuiescence.v1';Root=$taskRoot;RunId=$run;OperatorQuiesced=$true;OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;ControllerRetirementClaimed=$false;OriginalControllerLedgerUnchanged=$true;DatabasesDropped=$false;FilesDeleted=$false;OriginalFilesRetainedInPlace=$true;Dump=$dumpPath;DumpSha256=(Hash $dumpPath);FilesCopied=$copies.Count;ActualSourceOnlyDatabase=$db;ExactChildAndNativeStoppedAfterDatabaseBackup=$true;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;ExactIdleParentStoppedLast=$true;SourceSha256=(Hash $PSCommandPath)}
 WriteNew (Join-Path $archive 'operator-quiescence-proof.json') $proof
 @{OperatorQuiesced=$true;Proof=(Join-Path $archive 'operator-quiescence-proof.json');OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false}|ConvertTo-Json
}catch{WriteNew (Join-Path $archive 'operator-quiescence-incomplete.json') @{Root=$taskRoot;RunId=$run;Failure=$_.Exception.Message;OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false};throw}
