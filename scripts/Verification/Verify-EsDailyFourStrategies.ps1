[CmdletBinding()]
param(
    [string]$ResultsDirectory = '.test-results/es-daily-four-strategy-implementation/on-demand',
    [string]$ArtifactsPath = '',
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$root = [IO.Path]::GetFullPath((Join-Path $workspace $ResultsDirectory))
$results = Join-Path $root ([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
if (-not $ArtifactsPath) { $ArtifactsPath = Join-Path $root 'isolated-build' }
$ArtifactsPath = [IO.Path]::GetFullPath($ArtifactsPath)
[IO.Directory]::CreateDirectory($results) | Out-Null
[IO.Directory]::CreateDirectory($ArtifactsPath) | Out-Null
$lease = [IO.File]::Open((Join-Path $ArtifactsPath 'four-strategy-verification.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$checks = [Collections.Generic.List[object]]::new()
function Invoke-Check([string]$Name, [string[]]$Arguments) {
    $log = Join-Path $results ($Name + '.log')
    & dotnet @Arguments *> $log
    $code = $LASTEXITCODE
    $checks.Add([pscustomobject]@{ Name=$Name; ExitCode=$code; Log=$log })
    $checks | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $results 'checks.json')
    if ($code -ne 0) { throw "$Name failed ($code). See $log" }
}
Push-Location $workspace
try {
    $projects = @(
        @{ Source='TomasAI.IFM.Domain.Trade.UnitTests'; Assembly='TomasAI.IFM.Domain.Trade.UnitTests'; Filter='FullyQualifiedName~EsDaily' },
        @{ Source='TomasAI.IFM.Domain.Reference.UnitTests'; Assembly='TomasAI.IFM.Domain.Reference.UnitTests'; Filter='FullyQualifiedName~EsDaily' },
        # The excluded tests require a separately configured running Backtesting database.
        # This qualification never starts the Backtesting controller or replay.
        @{ Source='TomasAI.IFM.Domain.Application.UnitTests'; Assembly='TomasAI.IFM.Domain.Application.Actor.UnitTests'; Filter='FullyQualifiedName~EsDaily&FullyQualifiedName!~EsDailyIndicatorProjectionPersistenceTests' },
        @{ Source='TomasAI.IFM.Domain.Trade.IntegratedTests'; Assembly='TomasAI.IFM.Domain.Trade.IntegratedTests'; Filter='Category=EsDailyAutomaticRoundTrip|Category=EsDailyAutomaticInputRecovery' }
    )
    foreach ($project in $projects) {
        if (-not $NoBuild) { Invoke-Check ($project.Assembly + '-build') @('build', $project.Source, '--artifacts-path', $ArtifactsPath, '-c', 'Release', '-m:4') }
        $dll = Join-Path $ArtifactsPath ('bin/' + $project.Assembly + '/release/' + $project.Assembly + '.dll')
        Invoke-Check $project.Assembly @('vstest', $dll, ('/TestCaseFilter:' + $project.Filter), ('/Logger:trx;LogFileName=' + $project.Assembly + '.trx'), ('/ResultsDirectory:' + $results))
    }
    [xml]$trx = Get-Content -LiteralPath (Join-Path $results 'TomasAI.IFM.Domain.Trade.IntegratedTests.trx') -Raw
    $cases = @($trx.TestRun.Results.UnitTestResult)
    if ($cases.Count -ne 41 -or @($cases | Where-Object testName -Match 'kind: MorningBear,').Count -ne 9 -or @($cases | Where-Object outcome -ne 'Passed').Count) { throw 'All 41 automatic lifecycle cases must pass.' }
    . (Join-Path $PSScriptRoot 'Get-EsDailyExecutionCaseSummary.ps1')
    $normal = @($cases | Where-Object testName -Match 'EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract')
    $summary = Get-EsDailyExecutionCaseSummary -Cases $normal -ExpectedOwnershipRecoveryCases 2
    if (@($summary.Normal).Count -ne 15) { throw 'Missing normal strategy/exit/window coverage.' }
    [pscustomobject]@{ CompletedUtc=[DateTime]::UtcNow; Checks=$checks; AutomaticCases=41;
        PaidData=$false; LiveOrders=$false; BacktestingControllerStarted=$false;
        Qualifications='Existing opt-in skips remain visible in unit TRX. Synthetic emulator lifecycle fixtures are not historical P&L or production margin qualification.' } |
        ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $results 'qualification.json')
    Write-Host "Four-strategy qualification passed. Evidence: $results"
}
finally { Pop-Location; $lease.Dispose() }
