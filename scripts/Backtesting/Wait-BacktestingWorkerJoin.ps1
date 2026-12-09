function Wait-BacktestingWorkerJoin {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)][scriptblock]$ReadStatus,
        [Parameter(Mandatory=$true)]$Accepted,
        [Parameter(Mandatory=$true)][DateTime]$DeadlineUtc,
        [scriptblock]$UtcNow = { [DateTime]::UtcNow },
        [scriptblock]$Delay = { Start-Sleep -Milliseconds 100 }
    )
    while ($true) {
        $status = & $ReadStatus
        $current = $status.CurrentRun
        if ($status.Mode -ne 'Backtesting' -or $null -eq $current -or -not $current.IsTerminal -or
            $current.RunId -ne $Accepted.RunId -or
            $current.Generation -ne $Accepted.Generation -or
            $current.RequestSha256 -cne $Accepted.RequestSha256 -or
            $current.TargetRegistrySha256 -cne $Accepted.TargetRegistrySha256) {
            throw 'The accepted run changed while waiting for its worker to join.'
        }
        if ($null -eq $status.Worker -and $null -eq $status.ActiveRun) { return }
        if ((& $UtcNow) -ge $DeadlineUtc) {
            throw 'The actual worker did not join before the original qualification deadline.'
        }
        & $Delay
    }
}
