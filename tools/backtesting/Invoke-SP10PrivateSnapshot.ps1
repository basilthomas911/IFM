param(
 [Parameter(Mandatory)][string]$ControllerExecutable,
 [Parameter(Mandatory)][string]$ExecutableSha256,
 [Parameter(Mandatory)][string]$Admission,
 [Parameter(Mandatory)][string]$AdmissionSha256,
 [Parameter(Mandatory)][string]$CaseBundle
)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$artifactRoot=[IO.Path]::GetFullPath((Join-Path $repoRoot '.artifacts/sp11a'))+[IO.Path]::DirectorySeparatorChar
$controllerImage=[IO.Path]::GetFullPath($ControllerExecutable,$repoRoot)
$admissionPath=[IO.Path]::GetFullPath($Admission,$repoRoot)
$bundlePath=[IO.Path]::GetFullPath($CaseBundle,$repoRoot)
if(-not $controllerImage.StartsWith($artifactRoot,[StringComparison]::OrdinalIgnoreCase)){throw 'Versioned isolated controller required'}
foreach($pin in @(@($controllerImage,$ExecutableSha256),@($admissionPath,$AdmissionSha256))){
 if((Get-FileHash -LiteralPath $pin[0] -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pin[1]){throw 'Invocation pin mismatch'}
}
$gate=Get-Content -LiteralPath $admissionPath -Raw|ConvertFrom-Json
if($gate.Schema -notin @('IFM.SP11a.BootstrapAdmission.v1','IFM.SP11a.BootstrapAdmission.v2') -or $gate.BootstrapQualified -ne $true -or $gate.FinancialExecutionPermitted -ne $false){throw 'Reviewed nonfinancial bootstrap admission required'}
if($gate.Schema -eq 'IFM.SP11a.BootstrapAdmission.v2' -and -not $gate.ControllerEvidencePolicy){throw 'Version2 requires an explicit pinned controller evidence policy'}
if(-not(Test-Path -LiteralPath (Join-Path $bundlePath 'case.json'))){throw 'Immutable case bundle required'}
$componentRoot=Join-Path $repoRoot ('.artifacts/w04/private/components/sp10-owned-'+[Guid]::NewGuid().ToString('N'))
$ownerFile=Join-Path $componentRoot 'postgres-owner.json'
$evidenceFile=Join-Path $componentRoot 'controller-execution.json'
$startedAt=[DateTime]::UtcNow
$physicalTimer=[Diagnostics.Stopwatch]::StartNew()
$controllerPhysicalTicks=$null
$probeExit=1
try{
 & (Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1') -Action Start -ComponentRoot $componentRoot | Out-Null
 $controllerStart=[Diagnostics.Stopwatch]::GetTimestamp()
 & $controllerImage --run $admissionPath $ownerFile $bundlePath $evidenceFile *> (Join-Path $componentRoot 'controller.log')
 $probeExit=$LASTEXITCODE
 $controllerPhysicalTicks=[Diagnostics.Stopwatch]::GetTimestamp()-$controllerStart
}
finally{
 if(Test-Path -LiteralPath $ownerFile){& (Join-Path $PSScriptRoot 'Invoke-W04PrivatePostgres.ps1') -Action Stop -ComponentRoot $componentRoot | Out-Null}
 elseif(Test-Path -LiteralPath (Join-Path $componentRoot 'postgres/data/postmaster.pid')){
  $serverId=[int](Get-Content -LiteralPath (Join-Path $componentRoot 'postgres/data/postmaster.pid') -TotalCount 1)
  $server=Get-Process -Id $serverId -ErrorAction Stop
  $tools=Join-Path $repoRoot '.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin'
  if($server.Path -ne (Join-Path $tools 'postgres.exe') -or $server.StartTime.ToUniversalTime() -lt $startedAt){throw 'Initialization cleanup ownership mismatch'}
  & (Join-Path $tools 'pg_ctl.exe') -D (Join-Path $componentRoot 'postgres/data') -m fast -w stop *> (Join-Path $componentRoot 'initialization-stop.log')
  if($LASTEXITCODE -ne 0){throw 'Initialization cleanup did not join'}
 }
 if(Test-Path -LiteralPath $componentRoot){
  $physicalTimer.Stop()
  [ordered]@{Schema='IFM.SP10.PrivateControllerInvocation.v1';ControllerExecutable=$controllerImage;ControllerSha256=$ExecutableSha256;Admission=$admissionPath;AdmissionSha256=$AdmissionSha256;CaseBundle=$bundlePath;ComponentRoot=$componentRoot;ExitCode=$probeExit;ExecutionEvidence=$evidenceFile;PhysicalFrequency=[Diagnostics.Stopwatch]::Frequency;TotalPhysicalTicks=$physicalTimer.ElapsedTicks;ControllerPhysicalTicks=$controllerPhysicalTicks;DecisionAcceptanceQualified=$false;DevelopmentStarted=$false;FinancialLifecycleRun=$false;OriginalClusterUsed=$false}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $componentRoot 'invocation.json')
 }
}
[ordered]@{ExitCode=$probeExit;ComponentRoot=$componentRoot;Evidence=$evidenceFile}|ConvertTo-Json
exit $probeExit
