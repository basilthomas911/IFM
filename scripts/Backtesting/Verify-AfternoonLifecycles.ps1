[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ConfigurationPath,
    [Parameter(Mandatory)][string]$CasesPath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$BaselineOriginals,
    [string]$PythonExecutable='C:/Python312/python.exe',
    [switch]$Resume,
    [switch]$RequireHappyUi
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/New-QualificationAttempt.ps1"
if(Test-Path -LiteralPath $OutputDirectory){if(!$Resume){throw 'A new qualification output directory is required, or use -Resume for verified completed cases.'}}
else {if($Resume){throw 'Resume requires an existing matrix.'};New-Item -ItemType Directory -Path $OutputDirectory | Out-Null}
$cases=Get-Content -LiteralPath $CasesPath -Raw | ConvertFrom-Json
if(@($cases).Count -ne 4){throw 'All four frozen afternoon cases are required.'}
$results=@()
$shortNames=@{'AfternoonBullFadeProfit.SingleActor.v1'='BF-P';'AfternoonBullFadeLoss.SingleActor.v1'='BF-L';
    'AfternoonBearExtensionProfit.SingleActor.v1'='BE-P';'AfternoonBearExtensionLoss.SingleActor.v1'='BE-L'}
if($Resume){
    $prior=Get-Content -LiteralPath (Join-Path $OutputDirectory 'matrix-proof.json') -Raw | ConvertFrom-Json
    $results=@($prior.Cases)
    if($prior.Expected -ne 4 -or $results.Count -gt 4 -or $prior.Completed -ne $results.Count){throw 'Invalid retained matrix.'}
    for($index=0;$index -lt $results.Count;$index++){
        $saved=$results[$index];$frozen=$cases[$index]
        if($saved.Case -ne $frozen.QualificationCase){throw 'Resume requires a verified ordered prefix.'}
        $savedDirectory=Split-Path -Parent $saved.Evidence
        $savedReport=Join-Path $savedDirectory 'standard-driver-report.json'
        $actual=Get-Content -LiteralPath $savedReport -Raw | ConvertFrom-Json
        if($actual.Input.SourceManifestSha256 -ne $frozen.Source.Sha256 -or $actual.Input.StrategyPresetSha256 -ne $frozen.Preset.Sha256){throw 'Retained case differs from the frozen current inputs.'}
        & $PythonExecutable "$PSScriptRoot/Verify-AfternoonQualification.py" --report $savedReport --originals $saved.Originals --case $saved.Case --output $saved.Evidence
        if($LASTEXITCODE -ne 0){throw 'Retained original lifecycle verification failed; no reset allowed.'}
        if($RequireHappyUi){
            & $PythonExecutable "$PSScriptRoot/Verify-HappyWorkflowUi.py" --originals $saved.Originals
            if($LASTEXITCODE -ne 0){throw 'Retained happy workflow/UI verification failed; no reset allowed.'}
        }
        & $PythonExecutable "$PSScriptRoot/Verify-QualificationHistoryReuse.py" --baseline $BaselineOriginals --originals $saved.Originals --output (Join-Path $savedDirectory 'history-fresh-state-proof.json')
        if($LASTEXITCODE -ne 0){throw 'Retained history/fresh-state verification failed; no reset allowed.'}
        $BaselineOriginals=$saved.Originals
    }
}
else {
    @{Version=1;Completed=0;Expected=4;AllPassed=$false;Cases=@()} | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $OutputDirectory 'matrix-proof.json')
}
foreach($case in $cases){
    $name=$case.QualificationCase
    if($results.Case -contains $name){continue}
    if($name -notmatch '^Afternoon(BullFade|BearExtension)(Profit|Loss)\.SingleActor\.v[12]$'){throw 'Unknown afternoon qualification case.'}
    $attempt=New-QualificationAttempt -OutputDirectory $OutputDirectory -CaseDirectory ($name -replace '\.SingleActor\.v[12]$','') `
        -OriginalsName ('originals-'+$shortNames[($name -replace '\.v2$','.v1')])
    $directory=$attempt.Directory
    $reportPath=Join-Path $directory 'standard-driver-report.json'
    # Keep deeply nested owner journals below Windows MAX_PATH without changing system settings.
    $originals=$attempt.Originals
    $policy=if($name -like 'AfternoonBullFade*'){'ES.Daily.AfternoonBull.ExtensionFade.v1'}else{'ES.Daily.AfternoonBear.ExtensionShort.v1'}
    Write-Output "Starting $name with fresh state and reused history."
    & "$PSScriptRoot/Verify-IFMBacktestingRun.ps1" -ConfigurationPath $ConfigurationPath `
        -SourceManifestSha256 $case.Source.Sha256 -StrategyPresetSha256 $case.Preset.Sha256 `
        -StartDate $case.StartDate -EndDateInclusive $case.EndDateInclusive -InitialCapitalUsd 50000 `
        -RequiredClosedPolicies $policy -ReportPath $reportPath -PhysicalTimeoutMinutes 30 `
        -CleanupReserveMinutes 3 -EvidenceKind SyntheticControlled
    $report=Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if($report.Result -ne 'Passed' -or !$report.WorkerJoined){throw "Actual lifecycle failed: $name"}
    & $PythonExecutable "$PSScriptRoot/Collect-BacktestingApplicationOriginals.py" --report $reportPath `
        --expected-run $report.Accepted.RunId --output-directory $originals --include-owned-durable-journals `
        --maximum-durable-files 16384 --compression xz
    if($LASTEXITCODE -ne 0){throw "Original collection failed: $name; no following reset allowed."}
    $proofPath=Join-Path $directory 'case-proof.json'
    & $PythonExecutable "$PSScriptRoot/Verify-AfternoonQualification.py" --report $reportPath --originals $originals --case $name --output $proofPath
    if($LASTEXITCODE -ne 0){throw "Original lifecycle qualification failed: $name"}
    if($RequireHappyUi){
        & $PythonExecutable "$PSScriptRoot/Verify-HappyWorkflowUi.py" --originals $originals --output (Join-Path $directory 'happy-ui-proof.json')
        if($LASTEXITCODE -ne 0){throw "Happy workflow/UI qualification failed: $name; no following reset allowed."}
    }
    & $PythonExecutable "$PSScriptRoot/Verify-QualificationHistoryReuse.py" --baseline $BaselineOriginals --originals $originals --output (Join-Path $directory 'history-fresh-state-proof.json')
    if($LASTEXITCODE -ne 0){throw "History/fresh-state comparison failed: $name"}
    $cfg=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
    $headers=@{Authorization='Bearer '+([IO.File]::ReadAllText($cfg.ControlTokenPath)).Trim();'X-IFM-Backtesting-Run'=$report.Accepted.RunId;'X-IFM-Backtesting-Generation'='1'}
    $url='http://127.0.0.1:'+$cfg.Port+'/api/backtesting/runs/'+$report.Accepted.RunId
    Invoke-RestMethod "$url/results" -Headers $headers | ConvertTo-Json -Depth 80 | Set-Content (Join-Path $directory 'results-api.json')
    Invoke-RestMethod "$url/results/positions?period=run&state=all" -Headers $headers | ConvertTo-Json -Depth 80 | Set-Content (Join-Path $directory 'positions-api.json')
    $proof=Get-Content -LiteralPath $proofPath -Raw | ConvertFrom-Json
    $results+=@{Case=$name;RunId=$report.Accepted.RunId;Passed=$true;WorkerJoined=$report.WorkerJoined;NetPnlUsd=$proof.NetPnlUsd;
        FinalCashUsd=$proof.FinalCashUsd;Seconds=$report.TotalBudget.ElapsedSeconds;Originals=$originals;Evidence=$proofPath}
    @{Version=1;Completed=$results.Count;Expected=4;AllPassed=$results.Count -eq 4;Cases=$results} | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $OutputDirectory 'matrix-proof.json')
    Write-Output "Verified $name; original evidence preserved; net $($proof.NetPnlUsd)."
    $BaselineOriginals=$originals
}
Write-Output 'All four afternoon full lifecycles qualified with fresh state and reused history.'
