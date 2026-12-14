function Get-EsDailyExecutionCaseSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory=$true)][object[]]$Cases, [int]$ExpectedOwnershipRecoveryCases = 1)
    # Fault recovery is an additional case, not one of the twelve normal
    # strategy/exit/window combinations. It must remain independently required.
    $faults = @($Cases | Where-Object testName -Match 'LostOwnershipEnqueue')
    if ($faults.Count -ne $ExpectedOwnershipRecoveryCases -or @($faults | Where-Object outcome -ne 'Passed').Count -ne 0) {
        throw 'Qualification requires the separate lost-ownership-enqueue/restart recovery cases to match the selected publication.'
    }
    $normal = @($Cases | Where-Object testName -NotMatch 'Pressure|ShortCutoff|SourceUnavailable|Entry15|DownsideFallback|MonthRollover|LostOwnershipEnqueue')
    [pscustomobject]@{ Normal = $normal; OwnershipRecoveryFaults = $faults }
}
