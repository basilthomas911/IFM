[CmdletBinding()]
param(
 [ValidateSet('All','Options','BackendUi')][string]$Stage='All',
 [string]$SettingsFile=(Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'IFM/LiveRegressionRunner/live-settings.json')
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(-not $IsWindows){throw 'Live desktop qualification requires the dedicated Windows desktop runner'}
$settings=Get-Content -LiteralPath $SettingsFile -Raw | ConvertFrom-Json
$evidence=Join-Path (Split-Path $SettingsFile) ('results/'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$health=Invoke-RestMethod ($settings.apiUrl.TrimEnd('/')+'/health/ready') -TimeoutSec 15
$runtime=$health.entries.market_data_runtime.data
@{marketState=$runtime.marketState;status=$health.status;datasets=@($runtime.datasets | Select-Object role,dataset,running,healthy,lifecycle)} | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $evidence 'prerequisites.json')
if($Stage -ne 'BackendUi' -and ($health.status -ne 'Healthy' -or $runtime.marketState -eq 'Closed' -or @($runtime.datasets | Where-Object {-not $_.running -or -not $_.healthy -or $_.lifecycle -ne 'Healthy'}).Count)){
 throw "Live qualification prerequisites unavailable: market=$($runtime.marketState). Every dataset must be running and Healthy with active provider traffic; this is not a passing or skipped qualification. Evidence is retained privately on the runner."
}
if($health.status -ne 'Healthy'){throw 'The running backend must be Healthy before live qualification'}
if($Stage -ne 'Options'){
 $ui=@(Get-Process | Where-Object {$_.ProcessName -eq $settings.uiProcessName -and $_.MainWindowHandle -ne [IntPtr]::Zero})
 if($ui.Count -ne 1){throw 'Exactly one running Rust UI window is required for live screen qualification'}
 $env:IFM_BOUNDARY_UI_PID=[string]$ui[0].Id
}
$env:IFM_BOUNDARY_LIVE='1'
$env:IFM_BOUNDARY_ESTABLISHED_TRADE_ID=$settings.establishedTradeId
$env:IFM_BOUNDARY_UNDERLYING=$settings.underlying
$env:IFM_UI_NATS_URL=$settings.natsUrl
$env:IFM_RUST_TEST_ARTIFACTS=Join-Path $evidence 'ui-evidence'
$previous=$ErrorActionPreference
try{
 $ErrorActionPreference='Continue'
 if($Stage -ne 'BackendUi'){
  & (Join-Path $PSScriptRoot 'Test-ControlledOptionsRecovery.ps1') -LiveDevelopment -ApiUrl $settings.apiUrl -NatsUrl $settings.natsUrl -ResultsDirectory (Join-Path $evidence 'options') *> (Join-Path $evidence 'options.log')
  if(-not $?){throw 'Controlled options recovery failed; inspect runner-local private evidence'}
 }
 if($Stage -ne 'Options'){
 & dotnet test TomasAI.IFM.UI.Rust.SystemTests -m:1 -nodeReuse:false -p:UseSharedCompilation=false --filter FullyQualifiedName~LiveBackendProcessingBoundaryTests --logger 'trx;LogFileName=live-ui.trx' --results-directory $evidence *> (Join-Path $evidence 'ui.log')
 if($LASTEXITCODE -ne 0){throw 'Live backend/UI regression failed; inspect runner-local private evidence'}
 [xml]$trx=Get-Content (Join-Path $evidence 'live-ui.trx') -Raw
 $counts=$trx.TestRun.ResultSummary.Counters
 if([int]$counts.total -ne 3 -or [int]$counts.passed -ne 3){throw 'Exactly three live backend/UI cases must execute and pass; skips are failures'}
 }
 Write-Output "PASS: $Stage live regression stage; detailed evidence retained privately on the runner."
}finally{$ErrorActionPreference=$previous}
