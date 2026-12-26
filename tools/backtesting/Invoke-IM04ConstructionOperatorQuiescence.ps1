param([switch]$Execute,[switch]$SelfTest)
$ErrorActionPreference='Stop'
if($Execute -and $SelfTest){throw 'Self-test cannot execute'}
$taskRoot='D:\IFM\Backtesting\B3-Control\financial-lifecycle-abdca710e7a84dabbb3bd88dd35f24ca'
$run='ff28d7fb-fc72-4acd-9765-a514b8e8c4bd';$namespace='3eb610e02de5473357808e4897f50f09'
$mutable=Join-Path $taskRoot ('runtime/runs/'+$namespace)
$evidenceBase='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z'
$admissionPath=Join-Path $evidenceBase 'im04-profit-attempt-v3/root-launch.json'
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function NoLinks([string]$Path){for($part=[IO.Path]::GetFullPath($Path);$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked path refused'}}}
function Pin($p){NoLinks $p.Path;if((Get-Item -LiteralPath $p.Path).Length -ne $p.Bytes -or (Hash $p.Path) -ne $p.Sha256){throw 'Pinned file changed'}}
function ReadJson([string]$Path){NoLinks $Path;Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json -Depth 100}
function ExactProcess($identity){$ticks=if($identity.ProcessStartedUtcTicks){$identity.ProcessStartedUtcTicks}else{$identity.StartedUtcTicks};$p=Get-Process -Id ([int]$identity.ProcessId) -ErrorAction Stop;if($p.StartTime.ToUniversalTime().Ticks -ne $ticks -or -not [IO.Path]::GetFullPath($p.Path).Equals([IO.Path]::GetFullPath($identity.ExecutablePath),[StringComparison]::OrdinalIgnoreCase) -or (Hash $p.Path) -ne $identity.ExecutableSha256){throw 'Original process identity changed'};return $p}
function ChildAbsent($identity){$p=Get-Process -Id ([int]$identity.ProcessId) -ErrorAction SilentlyContinue;if($p -and $p.StartTime.ToUniversalTime().Ticks -eq $identity.ProcessStartedUtcTicks){throw 'Original child is alive'}}
function Files([string]$Root){NoLinks $Root;$q=[Collections.Generic.Queue[string]]::new();$q.Enqueue($Root);while($q.Count){foreach($item in Get-ChildItem -LiteralPath $q.Dequeue() -Force){if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked source refused'};if($item.PSIsContainer){$q.Enqueue($item.FullName)}else{$item}}}}
# Fail closed until the complete exact-scope implementation below has been reviewed.

function RequireEvidence($c,$o,$r,$ret,$p,$pg,$state){
 if($c.Subject.RunId -ne $run -or $c.Subject.ControlGeneration -ne 1 -or -not $c.ConstructionOnly -or $c.NativeOrActorStartupEntered -or $c.ActualDisposalsJoined -or -not $c.OriginalResourcesRetained){throw 'Exact original unjoined construction required'}
 if($c.ActualChild.ProcessId -ne 15284 -or $c.ActualChild.ProcessStartedUtcTicks -ne 639337459763649298 -or $c.ActualChild.ExecutableSha256 -ne 'd92b3ca30a7804355530e0586edd106cba09a3d9ca16d4f2a0f803e12c2d699d' -or ($c.ActualChild|ConvertTo-Json -Compress) -ne ($o.Actual|ConvertTo-Json -Compress) -or $c.WorkerToken -ne $o.WorkerToken){throw 'Exact exited child required'}
 $physical=$r.Evidence;$s=$physical.Supervision
 if($r.Accepted -or -not $physical.PhysicalJoined -or $physical.FinancialReconciled -or $s.Identity.RunId -ne $run -or $s.UnjoinedEffects -ne 0 -or $s.OwnedExpectedWaits -ne 0 -or $s.UntrackedPhysicalEffects -or -not $s.AdmissionClosed){throw 'Final physical join and zero pending work required'}
 if($ret.OriginalController.ProcessId -ne 14720 -or $ret.OriginalController.ProcessStartedUtcTicks -ne 639337459669245984 -or $ret.OriginalController.ExecutableSha256 -ne '45952d8e1c1b6eabdd8dc00814a3752e68363fc82f40491c46f49f689d56e5a9' -or -not $ret.NoNewBusinessPermission){throw 'Exact idle original controller required'}
 $claim=$p.Claim;$n=$p.NatsProcessIdentity
 if($claim.RunId -ne $run -or $claim.Generation -ne 1 -or $claim.NamespaceKey -ne $namespace -or $claim.PostgresDatabase -ne ('ifm_backtest_'+$namespace) -or $claim.RuntimePrincipal -ne ('ifm_bt_rt_'+$namespace) -or $claim.MutableDirectory -ne $mutable -or $n.ProcessId -ne 25596 -or $n.StartedUtcTicks -ne 639337459716873028 -or $n.ServerId -ne 'NBK7OA62GR6C4F3VP6VPKW3GUC7YHLDKLQQGODNB2XAXAOVO63EEKGHL' -or $n.ConfigSha256 -ne 'cb051a4568766d83f753fe3b864dec865aabf6866202f5da53830cc3bcc10fc7'){throw 'Exact owned namespace/NATS required'}
 if($pg.ComponentRoot -ne $taskRoot -or $pg.DataDirectory -ne (Join-Path $taskRoot 'postgres/data') -or $pg.Port -ne 16432 -or $pg.ProcessId -ne 3400 -or $pg.PostgresSystemIdentifier -ne '7722991792188011796' -or $pg.Administrator -ne 'ifm_w04_admin'){throw 'Exact original PostgreSQL required'}
 $a=$state.Current
 if($a.RunId -ne $run -or $a.Generation -ne 1 -or $a.Phase -ne 'Terminal' -or $a.Outcome -ne 'Failed' -or $a.Worker -ne 'Unjoined' -or $a.Reconciliation -ne 'Incomplete' -or $state.ActiveRecovery -or $state.ActiveReset){throw 'Original failed/unjoined ledger required'}
}
if((Hash $admissionPath) -ne '7d08d7312313e8df23f912aa981007465b16f6bcb734f1f15c5651ca2677ba5b'){throw 'Reviewed admission changed'}
$admission=ReadJson $admissionPath
$cleanup=ReadJson (Join-Path $mutable 'pretrade-construction-cleanup.json');$ownership=ReadJson (Join-Path $mutable 'financial-lifecycle-protocol/financial-worker-ownership.json');$result=ReadJson (Join-Path $mutable 'financial-lifecycle-protocol/financial-worker-result.json')
$retained=ReadJson (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json');$provision=ReadJson (Join-Path $mutable 'financial-inputs/provisioning.json');$pg=ReadJson (Join-Path $taskRoot 'postgres-owner.json');$ownerEvidence=ReadJson (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json')
RequireEvidence $cleanup $ownership $result $retained $provision $pg $ownerEvidence.State
Pin $admission.OwnerExecutable;Pin $admission.ParentPackage;Pin $admission.ChildPackage;Pin $admission.PostgresInitializer
if($cleanup.AdapterPackage.Sha256 -ne $admission.ChildPackage.Sha256 -or $ownership.Package.Sha256 -ne $admission.ChildPackage.Sha256){throw 'Consumed package mismatch'}
foreach($package in @($admission.ParentPackage,$admission.ChildPackage)){foreach($file in (ReadJson $package.Path).Files){Pin $file}}
foreach($name in @('broker/emulator-ledger.json','emulator-ledger.json','aggregate-native-observed.json','financial-owners-bound.json')){if(Test-Path -LiteralPath (Join-Path $mutable $name)){throw 'Trading ledger or started financial owner exists'}}
ChildAbsent $cleanup.ActualChild;$null=ExactProcess $retained.OriginalController;$null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg
if((Hash $provision.NatsProcessIdentity.ConfigPath) -ne $provision.NatsProcessIdentity.ConfigSha256){throw 'Owned NATS config changed'}
function HelperPin([string]$Name){$pins=@($admission.Pins|Where-Object {[IO.Path]::GetFileName($_.Path) -eq $Name});if($pins.Count -ne 1){throw 'Exact helper missing'};Pin $pins[0];return $pins[0]}
$signal=HelperPin 'CaseResource.ConsoleSignal.exe';$psql=HelperPin 'psql.exe';$dump=HelperPin 'pg_dump.exe'
foreach($pin in $admission.Pins|Where-Object {[IO.Path]::GetDirectoryName($_.Path) -eq [IO.Path]::GetDirectoryName($signal.Path)}){Pin $pin}
if($SelfTest){$checks=0;foreach($name in @('NativeOrActorStartupEntered','ActualDisposalsJoined')){$copy=$cleanup|ConvertTo-Json -Depth 50|ConvertFrom-Json -Depth 50;$copy.$name=$true;$rejected=$false;try{RequireEvidence $copy $ownership $result $retained $provision $pg $ownerEvidence.State}catch{$rejected=$true};if(-not $rejected){throw 'Negative guard failed'};$checks++};@{Mode='SelfTest';NegativeChecks=$checks;ProcessesStopped=0;DatabaseCommands=0}|ConvertTo-Json;return}
if(-not $Execute){@{Mode='Preview';ExactScopeValidated=$true;Root=$taskRoot;RunId=$run;Parent=14720;Child=15284;Nats=25596;Postgres=3400;PostgresPort=16432;NatsPort=$admission.PrivateNatsPort;ProcessesStopped=0;DatabaseCommands=0;OriginalManagedDisposeJoined=$false;ControllerStateWillRemainUnchanged=$true}|ConvertTo-Json;return}
$archive=Join-Path $evidenceBase ('operator-quiescence-abdca-'+[Guid]::NewGuid().ToString('N'));$null=[IO.Directory]::CreateDirectory($archive)
$acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetAccessRuleProtection($true,$false)
foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))};Set-Acl -LiteralPath $archive -AclObject $acl
function WriteNew([string]$Path,$Value){$f=[IO.File]::Open($Path,'CreateNew','Write','None');try{$f.Write([Text.UTF8Encoding]::new($false).GetBytes(($Value|ConvertTo-Json -Depth 50)));$f.Flush($true)}finally{$f.Dispose()}}
function RunHelper([string]$Image,[string[]]$Arguments,[switch]$Secret){
 $s=[Diagnostics.ProcessStartInfo]::new($Image);$s.UseShellExecute=$false;$s.CreateNoWindow=$true;$s.RedirectStandardOutput=$true;$s.RedirectStandardError=$true;foreach($argument in $Arguments){$s.ArgumentList.Add($argument)}
 if($Secret){$s.Environment['PGPASSWORD']=[IO.File]::ReadAllText($pg.AdministratorSecretFile)}
 $p=[Diagnostics.Process]::new();$p.StartInfo=$s
 try{if(-not $p.Start()){throw 'Helper did not start'};$a=$p.StandardOutput.ReadToEndAsync();$b=$p.StandardError.ReadToEndAsync();if(-not $p.WaitForExit(30000)){throw 'Helper unjoined; original resources retained'};$text=$a.GetAwaiter().GetResult();$errors=$b.GetAwaiter().GetResult();if($text.Length+$errors.Length -gt 1048576 -or $p.ExitCode -ne 0){throw 'Normal helper failed'};return $text}finally{$p.Dispose();$s.Environment.Remove('PGPASSWORD')|Out-Null}
}
function ReadEmptyDatabase(){
 $principal=$provision.Claim.RuntimePrincipal
 $sql="BEGIN READ ONLY; SELECT json_build_object('Database',current_database(),'Principal',current_user,'SystemIdentifier',(SELECT system_identifier::text FROM pg_control_system()),'UserTables',(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%'),'RuntimeSessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='$principal')); COMMIT;"
 $text=RunHelper $psql.Path @('-X','-q','-t','-A','-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'-v','ON_ERROR_STOP=1','-c',$sql) -Secret;$db=$text|ConvertFrom-Json
 if($db.Database -ne $provision.Claim.PostgresDatabase -or $db.Principal -ne $pg.Administrator -or $db.SystemIdentifier -ne $pg.PostgresSystemIdentifier -or $db.UserTables -ne 0 -or $db.RuntimeSessions -ne 0){throw 'Actual database is not exact empty scope'};return $db
}
$ledgerBefore=@{};foreach($file in Files (Join-Path $taskRoot 'financial-lifecycle-controller')|Where-Object {$_.Extension -eq '.json'}){$ledgerBefore[$file.FullName]=Hash $file.FullName}
WriteNew (Join-Path $archive 'intent.json') @{Contract='IM04.OperatorQuiescenceIntent.v1';Root=$taskRoot;RunId=$run;OriginalManagedDisposeJoined=$false;NoControllerStateEdits=$true}
try{
 $db=ReadEmptyDatabase;WriteNew (Join-Path $archive 'actual-empty-database.json') $db
 $dumpPath=Join-Path $archive 'complete-private-database.dump';$null=RunHelper $dump.Path @('-w','-h','127.0.0.1','-p','16432','-U',$pg.Administrator,'-d',$provision.Claim.PostgresDatabase,'--format=custom','--file',$dumpPath) -Secret
 $f=[IO.File]::OpenRead($dumpPath);try{$bytes=[byte[]]::new(5);$f.ReadExactly($bytes);if([Text.Encoding]::ASCII.GetString($bytes) -ne 'PGDMP'){throw 'Database archive missing'}}finally{$f.Dispose()}
 $null=ReadEmptyDatabase;ChildAbsent $cleanup.ActualChild;$null=ExactProcess $retained.OriginalController;$null=ExactProcess $provision.NatsProcessIdentity;$null=ExactProcess $pg
 $null=RunHelper $signal.Path @([string]$provision.NatsProcessIdentity.ProcessId,[string]$provision.NatsProcessIdentity.StartedUtcTicks,$provision.NatsProcessIdentity.ExecutablePath,$provision.NatsProcessIdentity.ExecutableSha256)
 if(Get-Process -Id 25596 -ErrorAction SilentlyContinue){throw 'NATS stop not proven'}
 Pin $admission.PostgresInitializer;$null=RunHelper (Get-Command pwsh).Source @('-NoProfile','-File',$admission.PostgresInitializer.Path,'-Action','Stop','-ComponentRoot',$taskRoot,'-Port','16432')
 if((Get-Process -Id 3400 -ErrorAction SilentlyContinue) -or (Get-NetTCPConnection -State Listen -LocalPort 16432,$admission.PrivateNatsPort -ErrorAction SilentlyContinue)){throw 'Owned writers/ports still live'}
 ChildAbsent $cleanup.ActualChild;foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Controller ledger changed; parent retained'}}
 if(Get-CimInstance Win32_Process -Filter 'ParentProcessId=14720'|Where-Object {$_.ProcessId -ne $PID}){throw 'Parent has live children'}
 $parent=ExactProcess $retained.OriginalController;$boundHandle=$parent.SafeHandle;$parent.Kill();if(-not $parent.WaitForExit(10000)){throw 'Idle original parent unjoined'}
 foreach($path in $ledgerBefore.Keys){if((Hash $path) -ne $ledgerBefore[$path]){throw 'Original controller ledger changed'}}
 $copyRoot=Join-Path $archive 'retained-files';$null=[IO.Directory]::CreateDirectory($copyRoot);$copies=[Collections.Generic.List[object]]::new()
 foreach($source in Files $taskRoot){$relative=[IO.Path]::GetRelativePath($taskRoot,$source.FullName);if($relative.StartsWith('..') -or [IO.Path]::IsPathFullyQualified($relative)){throw 'Archive path escaped root'};$destination=Join-Path $copyRoot $relative;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination));Copy-Item -LiteralPath $source.FullName -Destination $destination;$sha=Hash $source.FullName;if((Hash $destination) -ne $sha){throw 'Copy verification failed'};$copies.Add(@{RelativePath=$relative;Bytes=$source.Length;Sha256=$sha})}
 WriteNew (Join-Path $archive 'retained-files-manifest.json') $copies.ToArray()
 $proof=@{Contract='IM04.ConstructionOperatorQuiescence.v1';Root=$taskRoot;RunId=$run;OperatorQuiesced=$true;OriginalManagedDisposeJoined=$false;FinalPhysicalJoined=$true;FinancialReconciledClaimed=$false;ControllerRetirementClaimed=$false;OriginalFailedUnjoinedLedgerUnchanged=$true;DatabasesDropped=$false;FilesDeleted=$false;AllRemainingFilesCopied=$true;OriginalFilesRetainedInPlace=$true;Dump=$dumpPath;DumpSha256=(Hash $dumpPath);FilesCopied=$copies.Count;ActualEmptyDatabase=$db;OriginalController=$retained.OriginalController;OriginalChild=$cleanup.ActualChild;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;ExactIdleParentStoppedAfterWriters=$true;SourceSha256=(Hash $PSCommandPath)}
 WriteNew (Join-Path $archive 'operator-quiescence-proof.json') $proof
 @{OperatorQuiesced=$true;Proof=(Join-Path $archive 'operator-quiescence-proof.json');OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false}|ConvertTo-Json
}catch{WriteNew (Join-Path $archive 'operator-quiescence-incomplete.json') @{Contract='IM04.OperatorQuiescenceIncomplete.v1';Failure=$_.Exception.Message;Root=$taskRoot;RunId=$run;OriginalManagedDisposeJoined=$false;FinancialReconciledClaimed=$false;ControllerRetirementClaimed=$false;DatabasesDropped=$false;FilesDeleted=$false};throw}
