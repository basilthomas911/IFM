$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Get-EsDailyExecutionCaseSummary.ps1')
$sourcePath = Join-Path $PSScriptRoot '../../TomasAI.IFM.Domain.Trade.IntegratedTests/Strategy/Workflow/IntrinsicTime/TradeSelectionRuntimeTests.EsDailyRoundTrip.cs'
$source = [IO.File]::ReadAllText([IO.Path]::GetFullPath($sourcePath))
$cases = @([regex]::Matches($source, '\[InlineData\(EsDailyStrategyKind\.(\w+), "([^"]+)", (true|false)\)\]') | ForEach-Object {
    [pscustomobject]@{ testName = 'kind: ' + $_.Groups[1].Value + ', exit: "' + $_.Groups[2].Value + '", late: ' + $_.Groups[3].Value; outcome = 'Passed' }
})
$summary = Get-EsDailyExecutionCaseSummary -Cases $cases -ExpectedOwnershipRecoveryCases 2
if ($cases.Count -ne 33 -or @($summary.Normal).Count -ne 15 -or @($summary.OwnershipRecoveryFaults).Count -ne 2) {
    throw 'The current source matrix must retain fifteen normal cases plus both ownership-recovery faults.'
}
function Assert-Rejected([object[]]$InputCases) {
    $rejected = $false
    try { $null = Get-EsDailyExecutionCaseSummary -Cases $InputCases -ExpectedOwnershipRecoveryCases 2 } catch { $rejected = $true }
    if (-not $rejected) { throw 'An absent, failed or duplicate ownership-recovery fault was incorrectly accepted.' }
}
Assert-Rejected @($cases | Where-Object testName -NotMatch 'LostOwnershipEnqueue')
Assert-Rejected @($cases | ForEach-Object { [pscustomobject]@{ testName = $_.testName; outcome = $(if ($_.testName -match 'LostOwnershipEnqueue') { 'Failed' } else { $_.outcome }) } })
Assert-Rejected @($cases + $summary.OwnershipRecoveryFaults)
[pscustomobject]@{ Scope = 'RunnerPartitionOnly_NoTradingExecution'; Checks = 4; NormalCases = @($summary.Normal).Count; OwnershipRecoveryFaultCases = 2; TotalSourceCases = $cases.Count } | ConvertTo-Json

$legacy = @($cases | Where-Object testName -NotMatch 'MorningBear')
$legacySummary = Get-EsDailyExecutionCaseSummary -Cases $legacy
if ($legacy.Count -ne 26 -or @($legacySummary.Normal).Count -ne 12) { throw 'Legacy three-policy qualification partition changed.' }
