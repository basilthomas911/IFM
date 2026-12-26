param([Parameter(Mandatory)][string]$OwnerExecutable,[Parameter(Mandatory)][string]$ExecutableSha256,[Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256)
$ErrorActionPreference='Stop'
function Invoke-NormalAuditCleanupEvidence([string]$PrimaryFailure,[scriptblock]$Cleanup,[scriptblock]$Record){
 $cleanupFailures=@()
 try{& $Cleanup}catch{$cleanupFailures+= $_.Exception.Message}
 finally{& $Record $PrimaryFailure $cleanupFailures}
 return [pscustomobject]@{PrimaryFailure=$PrimaryFailure;CleanupFailures=$cleanupFailures}
}
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$image=[IO.Path]::GetFullPath($OwnerExecutable,$repo);$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
function Pinned($path,$sha){if($sha-cnotmatch'^[0-9a-f]{64}$'-or(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()-cne$sha){throw 'NORMAL.WRAPPER.PIN'}}
Pinned $image $ExecutableSha256;Pinned $gatePath $AdmissionSha256
if(-not$image.StartsWith((Join-Path $repo '.artifacts/sp11b')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'NORMAL.WRAPPER.OWNED_PACKAGE_REQUIRED'}
if((Get-Item -LiteralPath $gatePath).Length-gt1048576){throw 'NORMAL.WRAPPER.ADMISSION_BOUND'};$gate=Get-Content -LiteralPath $gatePath -Raw|ConvertFrom-Json
if($gate.Version-ne1-or$gate.Contract-cne'NormalAuditOwnerAdmission.v1'-or$gate.RootAdmitted-ne$true){throw 'NORMAL.WRAPPER.TRUE_REVIEWED_ADMISSION_REQUIRED'}
$initializer=[IO.Path]::GetFullPath($gate.PostgresInitializer.Path);Pinned $initializer $gate.PostgresInitializer.Sha256
if($initializer-cne(Join-Path $repo 'tools/backtesting/Invoke-W04PrivatePostgres.ps1')){throw 'NORMAL.WRAPPER.QUALIFIED_PG_INITIALIZER_REQUIRED'}
Pinned $gate.ComponentProfile.Path $gate.ComponentProfile.Sha256;$component=Get-Content -LiteralPath $gate.ComponentProfile.Path -Raw|ConvertFrom-Json
Pinned $component.Resources.Path $component.Resources.Sha256;$resource=Get-Content -LiteralPath $component.Resources.Path -Raw|ConvertFrom-Json
$maximum=[int]$resource.totalAttemptPhysicalSeconds+[int]$resource.cleanupReservePhysicalSeconds
$root=Join-Path $repo ('.artifacts/w04/private/components/sp11b-normal-'+[Guid]::NewGuid().ToString('N'));$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'normal-owner-execution.json'
$enteredUtc=[DateTime]::UtcNow;$process=$null;$identity=$null;$exitCode=$null;$timer=[Diagnostics.Stopwatch]::StartNew();$requested=$false;$failure=$null
try{
 & $initializer -Action Start -ComponentRoot $root|Out-Null
 $process=Start-Process -FilePath $image -ArgumentList @('--run',('"'+$gatePath+'"'),$AdmissionSha256,('"'+$ownerFile+'"'),('"'+$evidence+'"')) -WorkingDirectory (Split-Path -Parent $image) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $root 'owner.stdout.log') -RedirectStandardError (Join-Path $root 'owner.stderr.log')
 $identity=[ordered]@{ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=$process.Path;ImageSha256=(Get-FileHash -LiteralPath $process.Path).Hash.ToLowerInvariant()}
 if($identity.Image-cne$image-or$identity.ImageSha256-cne$ExecutableSha256){throw 'NORMAL.WRAPPER.PROCESS_IDENTITY'}
 while(-not$process.WaitForExit(100)){
  $bytes=0L;foreach($name in @('owner.stdout.log','owner.stderr.log')){if(Test-Path -LiteralPath (Join-Path $root $name)){$bytes+=(Get-Item -LiteralPath (Join-Path $root $name)).Length}}
  if(-not$requested-and($timer.Elapsed.TotalSeconds-ge$maximum-or$bytes-gt1048576)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root physical/log bound reached');$requested=$true
  }
  if($requested-and$timer.Elapsed.TotalSeconds-ge($maximum+60)){throw 'NORMAL.WRAPPER.OWNED_OWNER_DID_NOT_JOIN'}
 }
 $exitCode=$process.ExitCode
}catch{$failure=$_.Exception.Message}
finally{
 # Never stop PG while an authenticated owner may still write. Retain uncertain resources for explicit recovery.
 $joined=$null-eq$process-or$process.HasExited
 try{
  $terminal=Invoke-NormalAuditCleanupEvidence $failure {
   if($joined-and(Test-Path -LiteralPath $ownerFile)){
    if(Get-NetTCPConnection -State Listen -LocalPort 14222 -ErrorAction SilentlyContinue){throw "NORMAL.WRAPPER.NATS_JOIN_NOT_PROVEN"}
    & $initializer -Action Stop -ComponentRoot $root|Out-Null
   }
   elseif($joined-and(Test-Path -LiteralPath (Join-Path $root "postgres/data/postmaster.pid"))){
    $serverId=[int](Get-Content -LiteralPath (Join-Path $root "postgres/data/postmaster.pid") -TotalCount 1);$server=Get-Process -Id $serverId -ErrorAction Stop
    $tools=Join-Path $repo ".artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin"
    if($server.Path-cne(Join-Path $tools "postgres.exe")-or$server.StartTime.ToUniversalTime()-lt$enteredUtc){throw "NORMAL.WRAPPER.INITIALIZATION_PROCESS_NOT_OWNED"}
    & (Join-Path $tools "pg_ctl.exe") -D (Join-Path $root "postgres/data") -m fast -w stop *> (Join-Path $root "initialization-stop.log")
    if($LASTEXITCODE-ne0){throw "NORMAL.WRAPPER.INITIALIZATION_STOP_NOT_JOINED"}
   }
  } {param($primary,$cleanupFailures)
   if(Test-Path -LiteralPath $root){$timer.Stop();[ordered]@{Schema='IFM.SP11b.NormalOwnedInvocation.v2';Root=$root;Owner=$identity;OwnerJoined=$joined;ExitCode=$exitCode;Failure=$primary;CleanupFailures=@($cleanupFailures);StopRequested=$requested;Evidence=$evidence;PhysicalTicks=$timer.ElapsedTicks;Frequency=[Diagnostics.Stopwatch]::Frequency;StrategyEvaluated=$false;FinancialLifecycleExecuted=$false;DevelopmentStarted=$false;ActualNormalAuditAcceptance=$false}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'invocation.json')}
  }
 }finally{if($null-ne$process){$process.Dispose()}}
 if($terminal.CleanupFailures.Count-gt0){if(-not$failure){$failure='NORMAL.WRAPPER.CLEANUP_FAILED'}}
}

[ordered]@{Root=$root;ExitCode=$exitCode;Failure=$failure}|ConvertTo-Json
if($failure-or$exitCode-ne0){exit 2}
