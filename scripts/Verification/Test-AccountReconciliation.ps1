[CmdletBinding()]
param(
    [ValidateSet('All','Integration','Rust')][string]$Stage='All',
    [string]$EvidenceDirectory,
    [string]$ContractDirectory,
    [switch]$UpdateRustFixtures
)

Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$repository=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$evidence=if($EvidenceDirectory){[IO.Path]::GetFullPath($EvidenceDirectory)}else{Join-Path $repository '.artifacts/account-reconciliation-tests'}
$contracts=if($ContractDirectory){[IO.Path]::GetFullPath($ContractDirectory)}else{Join-Path $evidence ('contracts-'+[Guid]::NewGuid().ToString('N'))}
$rust=Join-Path $repository 'TomasAI.IFM.UI.Rust.eGui'
[IO.Directory]::CreateDirectory($evidence) | Out-Null
if($UpdateRustFixtures -and $Stage -eq 'Rust'){throw 'Baseline updates require a fresh integration run.'}
if($Stage -eq 'Rust' -and -not $ContractDirectory){throw 'The Rust CI stage requires explicit integration contracts.'}
$previousExport=$env:IFM_RECONCILIATION_EXPORT
$previousFixtures=$env:IFM_RECONCILIATION_FIXTURES
try {
    if($Stage -ne 'Rust') {
    [IO.Directory]::CreateDirectory($contracts) | Out-Null
    if(Test-Path -LiteralPath (Join-Path $contracts 'metadata.json')){throw 'Integration output must be fresh; refusing existing contract evidence.'}
    $env:IFM_RECONCILIATION_EXPORT=$contracts
    & dotnet test (Join-Path $repository 'TomasAI.IFM.Domain.Portfolio.IntegrationTests') -m:1 -nodeReuse:false -p:UseSharedCompilation=false --filter FullyQualifiedName~AccountReconciliationIntegrationTests --logger 'trx;LogFileName=reconciliation.trx' --results-directory $evidence *> (Join-Path $evidence 'integration.log')
    if($LASTEXITCODE -ne 0){Get-Content (Join-Path $evidence 'integration.log') -Tail 50;throw 'Account reconciliation integration tests failed.'}
    [xml]$results=Get-Content -LiteralPath (Join-Path $evidence 'reconciliation.trx') -Raw
    $counts=$results.TestRun.ResultSummary.Counters
    if([int]$counts.total -ne 2 -or [int]$counts.passed -ne 2){throw 'Expected exactly two passing reserve cancellation/expiry integration cases.'}
    Get-Content (Join-Path $evidence 'integration.log') | Select-String 'Passed!'
    }
    $names=@('broker.msgpack','trades.msgpack','positions.msgpack','portfolio.msgpack','expected.json','metadata.json')
    foreach($fund in 701,702,703){foreach($kind in 'balances','metrics','reservations','transactions','fund'){$names+="$kind-$fund.msgpack"}}
    foreach($name in $names){if(-not(Test-Path -LiteralPath (Join-Path $contracts $name))){throw "Missing integration contract: $name"}}
    if((Get-Content (Join-Path $contracts 'expected.json') -Raw | ConvertFrom-Json | ConvertTo-Json -Depth 100 -Compress) -cne (Get-Content (Join-Path $repository 'test-support/financial-reconciliation/scenario.json') -Raw | ConvertFrom-Json | ConvertTo-Json -Depth 100 -Compress)){throw 'Contract evidence does not match the current reconciliation scenario.'}
    if($UpdateRustFixtures) {
        $baseline=Join-Path $rust 'tests/fixtures/reconciliation'
        [IO.Directory]::CreateDirectory($baseline) | Out-Null
        foreach($name in $names){Copy-Item -LiteralPath (Join-Path $contracts $name) -Destination (Join-Path $baseline $name)}
    }
    if($Stage -ne 'Integration') {
    $env:IFM_RECONCILIATION_FIXTURES=$contracts
    Push-Location $rust
    try {
        & cargo test --locked --lib account_reconciliation *> (Join-Path $evidence 'rust-ui.log')
        if($LASTEXITCODE -ne 0){Get-Content (Join-Path $evidence 'rust-ui.log') -Tail 60;throw 'Rust reconciliation regression tests failed.'}
        if(-not(Select-String -LiteralPath (Join-Path $evidence 'rust-ui.log') -SimpleMatch 'test result: ok. 3 passed; 0 failed; 0 ignored;')){throw 'Expected exactly three passing Rust reconciliation tests.'}
    } finally {Pop-Location}
    Get-Content (Join-Path $evidence 'rust-ui.log') | Select-String 'test result:'
    }
    Write-Output "Reconciliation $Stage stage passed. Contracts: $contracts Evidence: $evidence"
} finally {
    $env:IFM_RECONCILIATION_EXPORT=$previousExport
    $env:IFM_RECONCILIATION_FIXTURES=$previousFixtures
}
