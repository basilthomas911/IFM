param(
    [string] $ResultsDirectory = '.test-results/es-daily-three-strategy-implementation/on-demand'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Get-EsDailyExecutionCaseSummary.ps1')
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$resultRoot = [IO.Path]::GetFullPath((Join-Path $workspace $ResultsDirectory))
$results = Join-Path $resultRoot ([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$build = Join-Path $workspace '.test-results/es-daily-three-strategy-implementation/isolated-build'
$unitBuild = Join-Path $workspace '.test-results/es-daily-three-strategy-implementation/isolated-unit-build'
[IO.Directory]::CreateDirectory($results) | Out-Null
[IO.Directory]::CreateDirectory($build) | Out-Null
$lease = [IO.File]::Open((Join-Path $build 'qualification.owner.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
$checks = [Collections.Generic.List[object]]::new()
function Invoke-Check([string] $Name, [string] $Executable, [string[]] $Arguments) {
    Write-Host "Running $Name"
    $log = Join-Path $results ($Name + '.log')
    & $Executable @Arguments *> $log
    $code = $LASTEXITCODE
    $checks.Add([pscustomobject]@{ Name = $Name; ExitCode = $code; Log = $log })
    $checks | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $results 'checks.json')
    if ($code -ne 0) { throw "$Name failed (exit $code). See $log" }
}
Push-Location $workspace
try {
    # Dependency restore uses normal package feeds; no market-data request or development start script is invoked.
    Invoke-Check 'restore-isolated-tests' 'dotnet' @('restore', 'TomasAI.IFM.Domain.Trade.IntegratedTests', '--artifacts-path', $build, '--ignore-failed-sources', '-m:4')
    foreach ($project in @(
        'TomasAI.IFM.Shared.UnitTests', 'TomasAI.IFM.Domain.Reference.UnitTests',
        'TomasAI.IFM.Domain.MarketData.Analytics.UnitTests', 'TomasAI.IFM.Domain.Trade.UnitTests',
        'TomasAI.IFM.Domain.Portfolio.UnitTests', 'TomasAI.IFM.Domain.BrokerAccount.UnitTests',
        'TomasAI.IFM.Domain.Supervisor.UnitTests', 'TomasAI.IFM.Application.TradeBroker.UnitTests',
        'TomasAI.IFM.Domain.Application.UnitTests', 'TomasAI.IFM.Framework.Messaging.Nats.UnitTests'
    )) {
        Invoke-Check ("restore-" + $project) 'dotnet' @('restore', $project, '--artifacts-path', $unitBuild, '--ignore-failed-sources', '-m:4')
        Invoke-Check $project 'dotnet' @('test', $project, '--artifacts-path', $unitBuild, '--no-restore', '-m:4', '--logger', "trx;LogFileName=$project.trx", '--results-directory', $results)
    }
    Invoke-Check 'restore-typed-parameter-storage' 'dotnet' @('restore', 'TomasAI.IFM.Application.Storage.IntegrationTests', '--artifacts-path', $unitBuild, '--ignore-failed-sources', '-m:4')
    Invoke-Check 'typed-parameter-storage' 'dotnet' @('test', 'TomasAI.IFM.Application.Storage.IntegrationTests', '--artifacts-path', $unitBuild, '--no-restore', '-m:4',
        '--filter', 'FullyQualifiedName~TypedParameter', '--logger', 'trx;LogFileName=typed-parameter-storage.trx', '--results-directory', $results)
    Invoke-Check 'historical-csharp-parity' 'python' @('scripts/Research/Verify-EsDailyCSharpParity.py')
    Invoke-Check 'es-daily-full-host' 'dotnet' @('test', 'TomasAI.IFM.Domain.Trade.IntegratedTests', '--artifacts-path', $build, '--no-restore', '-m:4',
        '--filter', 'FullyQualifiedName~EsDaily_|FullyQualifiedName~Production_Function_over_NATS_projects_and_appends_Postgres_with_idempotent_replay', '--logger', 'trx;LogFileName=es-daily-full-host.trx', '--results-directory', $results)
    [xml] $roundTrips = Get-Content -LiteralPath (Join-Path $results 'es-daily-full-host.trx') -Raw
    $cases = @($roundTrips.TestRun.Results.UnitTestResult | Where-Object { $_.testName -like '*EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract*' })
    $coverage = Get-EsDailyExecutionCaseSummary -Cases $cases -ExpectedOwnershipRecoveryCases 2
    $normal = @($coverage.Normal)
    $ownershipFaults = @($coverage.OwnershipRecoveryFaults)
    if ($normal.Count -ne 15 -or @($cases | Where-Object outcome -ne 'Passed').Count -ne 0) {
        throw 'Automatic opening/closing qualification requires all fifteen normal strategy/exit/window cases to pass.'
    }
    if (@($cases | Where-Object testName -Match 'Pressure').Count -ne 6 -or @($cases | Where-Object testName -Match 'ShortCutoff').Count -ne 2) {
        throw 'Qualification also requires all six active H2 acceptance/rejection cases and the shortened-session cutoff.'
    }
    if (@($cases | Where-Object testName -Match 'SourceUnavailable').Count -ne 4 -or @($cases | Where-Object testName -Match 'Entry15|DownsideFallback').Count -ne 2) {
        throw 'Qualification requires four source-loss protective closures and both morning entry-choice variations.'
    }
    if (@($cases | Where-Object testName -Match 'MonthRollover').Count -ne 2) {
        throw 'Qualification requires automatic daily activation and month publication after history/session actor restart.'
    }
    Invoke-Check 'rust-ui' 'cargo' @('test', '--manifest-path', 'TomasAI.IFM.UI.Rust.eGui/Cargo.toml', '--locked', '--offline', '--jobs', '4', '--lib', '--tests', '--', '--test-threads=1')
    $counts = Get-ChildItem -LiteralPath $results -Filter '*.trx' | ForEach-Object {
        [xml] $trx = Get-Content -LiteralPath $_.FullName -Raw
        [pscustomobject]@{ File = $_.Name; Passed = $trx.TestRun.ResultSummary.Counters.passed;
            Failed = $trx.TestRun.ResultSummary.Counters.failed; NotExecuted = $trx.TestRun.ResultSummary.Counters.notExecuted }
    }
    [pscustomobject]@{ CompletedUtc = [DateTime]::UtcNow; Checks = $checks; TestCounts = @($counts);
        AutomaticRoundTrips = $normal.Count; OwnershipRecoveryFaultCases = $ownershipFaults.Count; AdditionalLifecycleAndRejectionCases = $cases.Count - $normal.Count; LiveOrders = $false; PaidMarketData = $false;
        Qualifications = 'Existing ignored/fixture-dependent checks remain visible in TRX and Rust logs; they are not passing tests.' } |
        ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $results 'qualification.json')
    Write-Host "Qualification completed. Exact counts and qualifications: $results"
}
finally { Pop-Location; $lease.Dispose() }
