[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ConfigurationPath,
    [Parameter(Mandatory)][string]$MorningCasesPath,
    [Parameter(Mandatory)][string]$AfternoonCasesPath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$PythonExecutable='C:/Python312/python.exe'
)
$ErrorActionPreference='Stop'
$cases=Get-Content -LiteralPath $MorningCasesPath -Raw | ConvertFrom-Json
$expected=@('MorningBullProfit.SingleActor.v1','MorningBullLoss.SingleActor.v1','MorningBearProfit.SingleActor.v1','MorningBearLoss.SingleActor.v1')
if(@($cases).Count -ne 4 -or (@($cases.QualificationCase) -join ',') -ne ($expected -join ',')){throw 'Four ordered frozen morning cases required.'}
if(Test-Path -LiteralPath $OutputDirectory){throw 'A new eight-case evidence directory is required.'}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$results=@();$baseline=$null
foreach($case in $cases){
    $name=$case.QualificationCase
    $directory=Join-Path $OutputDirectory ($name -replace '\.SingleActor\.v1$','')
    New-Item -ItemType Directory -Path $directory | Out-Null
    $reportPath=Join-Path $directory 'standard-driver-report.json'
    $originals=Join-Path $OutputDirectory ('originals-M'+($results.Count+1))
    $policy=if($name -like 'MorningBull*'){'ES.Daily.MorningBull.GuardedEntry.v1'}else{'ES.Daily.MorningBear.ATR10.Drawdown2000.v1'}
    Write-Output "Starting $name with fresh state and reused history."
    & "$PSScriptRoot/Verify-IFMBacktestingRun.ps1" -ConfigurationPath $ConfigurationPath `
        -SourceManifestSha256 $case.Source.Sha256 -StrategyPresetSha256 $case.Preset.Sha256 `
        -StartDate $case.StartDate -EndDateInclusive $case.EndDateInclusive -InitialCapitalUsd 50000 `
        -RequiredClosedPolicies $policy -ReportPath $reportPath -PhysicalTimeoutMinutes 30 -CleanupReserveMinutes 3 -EvidenceKind SyntheticControlled
    $report=Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if($report.Result -ne 'Passed' -or !$report.WorkerJoined){throw "Actual lifecycle failed: $name"}
    & $PythonExecutable "$PSScriptRoot/Collect-BacktestingApplicationOriginals.py" --report $reportPath `
        --expected-run $report.Accepted.RunId --output-directory $originals --include-owned-durable-journals --maximum-durable-files 16384 --compression xz
    if($LASTEXITCODE -ne 0){throw 'Original collection failed; no following reset allowed.'}
    $verifier=($name -replace '\.SingleActor\.v1$','')+'Qualification.py'
    $proofPath=Join-Path $directory 'case-proof.json'
    & $PythonExecutable "$PSScriptRoot/Verify-$verifier" --report $reportPath --originals $originals --output $proofPath
    if($LASTEXITCODE -ne 0){throw "Original lifecycle qualification failed: $name"}
    & $PythonExecutable "$PSScriptRoot/Verify-HappyWorkflowUi.py" --originals $originals --output (Join-Path $directory 'happy-ui-proof.json')
    if($LASTEXITCODE -ne 0){throw "Happy workflow/UI qualification failed: $name; no following reset allowed."}
    # Morning Bull retains its existing 2% recipe; Morning Bear/afternoon retain the explicitly approved 5% recipe.
    # Compare identical settings within each pair, then across the remaining five cases. Final audit compares all identities.
    if($baseline -and $name -ne 'MorningBearProfit.SingleActor.v1'){
        & $PythonExecutable "$PSScriptRoot/Verify-QualificationHistoryReuse.py" --baseline $baseline --originals $originals --output (Join-Path $directory 'history-fresh-state-proof.json')
        if($LASTEXITCODE -ne 0){throw 'Fresh trading state/history verification failed; no following reset allowed.'}
    }
    $baseline=$originals
    $proof=Get-Content -LiteralPath $proofPath -Raw | ConvertFrom-Json
    $results+=@{Case=$name;RunId=$report.Accepted.RunId;Passed=$true;Originals=$originals;Evidence=$proofPath;NetPnlUsd=$proof.NetPnlUsd;FinalCashUsd=$proof.FinalCashUsd}
    @{Version=1;Completed=$results.Count;Expected=8;AllPassed=$false;Cases=$results} | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'eight-case-proof.json')
    Write-Output "Verified $name; original evidence preserved; net $($proof.NetPnlUsd)."
}
& "$PSScriptRoot/Verify-AfternoonLifecycles.ps1" -ConfigurationPath $ConfigurationPath -CasesPath $AfternoonCasesPath `
    -OutputDirectory (Join-Path $OutputDirectory 'AF') -BaselineOriginals $baseline -PythonExecutable $PythonExecutable -RequireHappyUi
$afternoon=Get-Content -LiteralPath (Join-Path $OutputDirectory 'AF/matrix-proof.json') -Raw | ConvertFrom-Json
if(!$afternoon.AllPassed -or $afternoon.Completed -ne 4 -or @($afternoon.Cases | Where-Object {$_.Case -notlike '*.SingleActor.v2'}).Count){throw 'Four full-pressure afternoon lifecycles required.'}
$results+=@($afternoon.Cases)
@{Version=1;Completed=8;Expected=8;AllPassed=$true;Cases=$results} | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'eight-case-proof.json')
Write-Output 'All eight fresh single-actor lifecycles passed with financial durability and reused history.'
