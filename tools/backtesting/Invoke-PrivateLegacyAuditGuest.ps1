param(
 [Parameter(Mandatory)][ValidatePattern('^IFM-Legacy-PG17-Audit-[A-Za-z0-9-]+$')][string]$Distribution,
 [Parameter(Mandatory)][ValidateSet('Prepare','Start','Inspect','Stop')][string]$Action,
 [Parameter(Mandatory)][string]$SnapshotPath,
 [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$SnapshotManifestSha256,
 [Parameter(Mandatory)][string]$ReportPath
)
$ErrorActionPreference='Stop'
$snapshotRoot=[IO.Path]::GetFullPath($SnapshotPath)
if(-not $snapshotRoot.StartsWith('D:\IFM\Backtesting\w13-legacy-snapshot\',[StringComparison]::OrdinalIgnoreCase) -or $snapshotRoot.Contains("'") -or $snapshotRoot.Contains([char]10)){throw 'Exact owned snapshot path required.'}
if(Test-Path -LiteralPath $ReportPath){throw 'New immutable report path required.'}
$prepare=@'
set -eu
[ ! -e /audit-config/prepared.identity ]
/usr/lib/postgresql/17/bin/postgres --version
[ "$(id -u postgres):$(id -g postgres)" = '999:999' ]
mkdir -p /pg-audit /audit-runtime /audit-config
mount -t drvfs '__SNAPSHOT__' /pg-audit -o metadata,uid=999,gid=999,umask=0077
[ "$(stat -c '%u:%g:%a' /pg-audit)" = '999:999:700' ]
[ "$(cat /pg-audit/PG_VERSION)" = '17' ]
[ ! -e /pg-audit/standby.signal ]
[ ! -e /pg-audit/recovery.signal ]
chown postgres:postgres /audit-runtime
chmod 700 /audit-runtime
printf 'local ifm_backtest_control ifm_backtest_admin trust\nhost ifm_backtest_control ifm_backtest_admin 127.0.0.1/32 trust\n' > /audit-config/pg_hba.conf
printf '' > /audit-config/pg_ident.conf
chmod 644 /audit-config/pg_hba.conf /audit-config/pg_ident.conf
[ ! -e /pg-audit/.w13-fsync-probe ]
su -s /bin/sh postgres -c '/usr/lib/postgresql/17/bin/pg_test_fsync -f /pg-audit/.w13-fsync-probe -s 1' > /audit-runtime/fsync-proof.log 2>&1
cat /audit-runtime/fsync-proof.log
[ ! -e /pg-audit/.w13-fsync-probe ] || rm -- /pg-audit/.w13-fsync-probe
printf '__MANIFEST__' > /audit-config/prepared.identity
stat -c '%u:%g:%a' /pg-audit
mount | grep ' on /pg-audit '
printf 'PREPARED_ONLY_NO_POSTGRES_START\n'
'@
# One-time copied-cluster crash recovery may fsync 88k files; this physical audit budget grants no application/trading permission.
$start=@'
set -eu
[ "$(cat /audit-config/prepared.identity)" = '__MANIFEST__' ]
if ! grep -qs ' /pg-audit ' /proc/mounts; then mount -t drvfs '__SNAPSHOT__' /pg-audit -o metadata,uid=999,gid=999,umask=0077; fi
[ "$(stat -c '%u:%g:%a' /pg-audit)" = '999:999:700' ]
[ "$(cat /pg-audit/PG_VERSION)" = '17' ]
[ ! -e /pg-audit/postmaster.pid ]
su -s /bin/sh postgres -c "/usr/lib/postgresql/17/bin/pg_ctl -D /pg-audit -l /audit-runtime/postgres17-audit.log -o '-p 17437 -c listen_addresses=127.0.0.1 -c hba_file=/audit-config/pg_hba.conf -c ident_file=/audit-config/pg_ident.conf -c unix_socket_directories=/audit-runtime -c default_transaction_read_only=on -c autovacuum=off -c fsync=on -c wal_sync_method=fsync -c logging_collector=off' -t 1800 -w start"
su -s /bin/sh postgres -c '/usr/lib/postgresql/17/bin/pg_ctl -D /pg-audit status'
for process in /proc/[0-9]*/cmdline; do printf '%s ' "$process"; tr '\000' ' ' < "$process" 2>/dev/null || true; printf '\n'; done
'@
$inspect=@'
set -eu
/usr/lib/postgresql/17/bin/postgres --version
mount | grep ' on /pg-audit ' || true
for process in /proc/[0-9]*/cmdline; do printf '%s ' "$process"; tr '\000' ' ' < "$process" 2>/dev/null || true; printf '\n'; done
[ ! -f /audit-runtime/postgres17-audit.log ] || tail -n 200 /audit-runtime/postgres17-audit.log
'@
$stop=@'
set -eu
if [ -f /pg-audit/postmaster.pid ]; then
 su -s /bin/sh postgres -c '/usr/lib/postgresql/17/bin/pg_ctl -D /pg-audit -m fast -t 45 -w stop'
fi
[ ! -e /pg-audit/postmaster.pid ]
[ ! -f /audit-runtime/postgres17-audit.log ] || tail -n 200 /audit-runtime/postgres17-audit.log
for process in /proc/[0-9]*/cmdline; do printf '%s ' "$process"; tr '\000' ' ' < "$process" 2>/dev/null || true; printf '\n'; done
printf 'PRIVATE_POSTGRES_STOPPED\n'
'@
$script = switch($Action){Prepare{$prepare} Start{$start} Inspect{$inspect} Stop{$stop}}
$script=$script.Replace('__SNAPSHOT__',$snapshotRoot).Replace('__MANIFEST__',$SnapshotManifestSha256).Replace(([string][char]13+[char]10),[string][char]10)+[char]10
$launch=[Diagnostics.ProcessStartInfo]::new('wsl.exe');$launch.UseShellExecute=$false;$launch.CreateNoWindow=$true;$launch.RedirectStandardInput=$true;$launch.RedirectStandardOutput=$true;$launch.RedirectStandardError=$true
foreach($argument in @('--distribution',$Distribution,'--user','root','--exec','/bin/sh','-s')){$launch.ArgumentList.Add($argument)}
$process=[Diagnostics.Process]::Start($launch);$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$process.StandardInput.Write($script);$process.StandardInput.Close()
if(-not $process.WaitForExit(1860000)){$process.Kill();throw 'Private audit guest action timed out; preserve new distro for exact scoped cleanup.'}
$record=[ordered]@{Schema='IFM.Backtesting.PrivateLegacyAuditGuestAction.v1';Distribution=$Distribution;Action=$Action;SnapshotPath=$snapshotRoot;SnapshotManifestSha256=$SnapshotManifestSha256;ExitCode=$process.ExitCode;Stdout=$stdout.GetAwaiter().GetResult();Stderr=$stderr.GetAwaiter().GetResult();ScriptSha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($script)));ApplicationStarted=$false;DevelopmentStarted=$false;FullLifecycleExecuted=$false}
$absoluteReport=[IO.Path]::GetFullPath($ReportPath);[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($absoluteReport))|Out-Null;[IO.File]::WriteAllText($absoluteReport,($record|ConvertTo-Json -Depth 12))
$record|ConvertTo-Json -Depth 12
if($process.ExitCode -ne 0){throw "Private audit guest $Action failed with exit $($process.ExitCode)."}
