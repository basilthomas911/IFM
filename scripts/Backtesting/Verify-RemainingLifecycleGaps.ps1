[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ConfigurationPath,
    [Parameter(Mandatory)][string]$MorningBearCasePath,
    [Parameter(Mandatory)][string]$AfternoonCasesPath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$BaselineOriginals,
    [string]$PythonExecutable='C:/Python312/python.exe'
)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $OutputDirectory){throw 'A new evidence output directory is required.'}
New-Item -ItemType Directory -Path "$OutputDirectory/MB-L" | Out-Null
$case=Get-Content -LiteralPath $MorningBearCasePath -Raw | ConvertFrom-Json
if($case.QualificationCase -ne 'MorningBearLoss.SingleActor.v1'){throw 'Frozen Morning Bear loss case required.'}
$reportPath="$OutputDirectory/MB-L/standard-driver-report.json"
$originals="$OutputDirectory/originals-MBL"
& "$PSScriptRoot/Verify-IFMBacktestingRun.ps1" -ConfigurationPath $ConfigurationPath `
    -SourceManifestSha256 $case.Source.Sha256 -StrategyPresetSha256 $case.Preset.Sha256 `
    -StartDate $case.StartDate -EndDateInclusive $case.EndDateInclusive -InitialCapitalUsd 50000 `
    -RequiredClosedPolicies 'ES.Daily.MorningBear.ATR10.Drawdown2000.v1' -ReportPath $reportPath `
    -PhysicalTimeoutMinutes 30 -CleanupReserveMinutes 3 -EvidenceKind SyntheticControlled
$report=Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
if($report.Result -ne 'Passed' -or !$report.WorkerJoined){throw 'Morning Bear loss lifecycle did not pass.'}
& $PythonExecutable "$PSScriptRoot/Collect-BacktestingApplicationOriginals.py" --report $reportPath `
    --expected-run $report.Accepted.RunId --output-directory $originals --include-owned-durable-journals --maximum-durable-files 16384 --compression xz
if($LASTEXITCODE -ne 0){throw 'Original collection failed; no following reset allowed.'}
& $PythonExecutable "$PSScriptRoot/Verify-MorningBearLossQualification.py" --report $reportPath --originals $originals --output "$OutputDirectory/MB-L/case-proof.json"
if($LASTEXITCODE -ne 0){throw 'Morning Bear original cash-drawdown proof failed.'}
& $PythonExecutable "$PSScriptRoot/Verify-QualificationHistoryReuse.py" --baseline $BaselineOriginals --originals $originals --output "$OutputDirectory/MB-L/history-fresh-state-proof.json"
if($LASTEXITCODE -ne 0){throw 'Morning Bear fresh-state/history proof failed.'}
$cfg=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
$headers=@{Authorization='Bearer '+([IO.File]::ReadAllText($cfg.ControlTokenPath)).Trim();'X-IFM-Backtesting-Run'=$report.Accepted.RunId;'X-IFM-Backtesting-Generation'='1'}
$url='http://127.0.0.1:'+$cfg.Port+'/api/backtesting/runs/'+$report.Accepted.RunId
Invoke-RestMethod "$url/results" -Headers $headers | ConvertTo-Json -Depth 80 | Set-Content "$OutputDirectory/MB-L/results-api.json"
Invoke-RestMethod "$url/results/positions?period=run&state=all" -Headers $headers | ConvertTo-Json -Depth 80 | Set-Content "$OutputDirectory/MB-L/positions-api.json"
Write-Output 'Morning Bear loss original lifecycle and fresh history/state qualified.'
& "$PSScriptRoot/Verify-AfternoonLifecycles.ps1" -ConfigurationPath $ConfigurationPath -CasesPath $AfternoonCasesPath `
    -OutputDirectory "$OutputDirectory/AF" -BaselineOriginals $originals -PythonExecutable $PythonExecutable
$matrix=Get-Content "$OutputDirectory/AF/matrix-proof.json" -Raw | ConvertFrom-Json
if(!$matrix.AllPassed -or @($matrix.Cases | Where-Object {$_.Case -notlike '*.SingleActor.v2'}).Count){throw 'Four qualified-pressure afternoon runs required.'}
@{Version=1;Passed=$true;MorningBearLossRunId=$report.Accepted.RunId;AfternoonQualifiedCases=$matrix.Cases;OriginalsPreserved=$true} | ConvertTo-Json -Depth 12 | Set-Content "$OutputDirectory/gaps-closed-proof.json"
Write-Output 'Morning Bear loss and four fully pressure-qualified afternoon lifecycles passed.'
