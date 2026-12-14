function Get-BacktestingVerificationBudget {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)][double]$ElapsedSeconds,
        [ValidateRange(60,86400)][double]$TotalSeconds = 86400,
        [ValidateRange(0,86400)][double]$PreparationElapsedSeconds = 0,
        [ValidateRange(0,3600)][double]$CleanupReserveSeconds = 0
    )
    foreach ($value in @($ElapsedSeconds, $TotalSeconds, $PreparationElapsedSeconds, $CleanupReserveSeconds)) {
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw 'Verification budget inputs must be finite.' }
    }
    if ($ElapsedSeconds -lt 0 -or $CleanupReserveSeconds -ge $TotalSeconds) { throw 'Invalid verification budget.' }
    $used = $PreparationElapsedSeconds + $ElapsedSeconds
    [pscustomobject]@{
        TotalSeconds = $TotalSeconds
        PreparationElapsedSeconds = $PreparationElapsedSeconds
        VerifierElapsedSeconds = $ElapsedSeconds
        CleanupReserveSeconds = $CleanupReserveSeconds
        ElapsedSeconds = $used
        RemainingSeconds = [Math]::Max(0, $TotalSeconds - $used)
        WorkerRemainingSeconds = [Math]::Max(0, $TotalSeconds - $used - $CleanupReserveSeconds)
        StopRequired = $used -ge ($TotalSeconds - $CleanupReserveSeconds)
        Expired = $used -ge $TotalSeconds
    }
}
