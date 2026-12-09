$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../Wait-BacktestingWorkerJoin.ps1')
$accepted = [pscustomobject]@{ RunId=[Guid]::NewGuid(); Generation=1; RequestSha256=('a'*64); TargetRegistrySha256=('b'*64) }
$terminal = [pscustomobject]@{ RunId=$accepted.RunId; Generation=1; RequestSha256=$accepted.RequestSha256; TargetRegistrySha256=$accepted.TargetRegistrySha256; IsTerminal=$true }
$now = [DateTime]::UtcNow
$deadline = $now.AddSeconds(1)
function Assert-Throws([scriptblock]$Action, [string]$Expected) {
    $caught = $null
    try { & $Action } catch { $caught = $_.Exception.Message }
    if (-not $caught -or -not $caught.Contains($Expected)) { throw ('Expected failure: '+$Expected+'; actual: '+$caught) }
}
$script:reads=0
$script:delays=0
Wait-BacktestingWorkerJoin -Accepted $accepted -DeadlineUtc $deadline -UtcNow { $now } -Delay { $script:delays++ } -ReadStatus {
    $script:reads++
    [pscustomobject]@{ Mode='Backtesting'; CurrentRun=$terminal; Worker=$(if($script:reads -lt 3){[pscustomobject]@{ProcessId=123}}else{$null}); ActiveRun=$null }
}
if($script:reads -ne 3 -or $script:delays -ne 2){throw 'Terminal receipt must not bypass the actual worker join.'}
$pending=[pscustomobject]@{Mode='Backtesting';CurrentRun=$terminal;Worker=$null;ActiveRun=[pscustomobject]@{RunId=$accepted.RunId}}
Assert-Throws { Wait-BacktestingWorkerJoin -Accepted $accepted -DeadlineUtc $deadline -UtcNow { $deadline } -ReadStatus { $pending } -Delay { throw 'Delay after deadline' } } 'original qualification deadline'
$foreign=$terminal.PSObject.Copy();$foreign.Generation=2
Assert-Throws { Wait-BacktestingWorkerJoin -Accepted $accepted -DeadlineUtc $deadline -ReadStatus { [pscustomobject]@{Mode='Backtesting';CurrentRun=$foreign;Worker=$null;ActiveRun=$null} } } 'accepted run changed'
Assert-Throws { Wait-BacktestingWorkerJoin -Accepted $accepted -DeadlineUtc $deadline -ReadStatus { [pscustomobject]@{Mode='Development';CurrentRun=$terminal;Worker=$null;ActiveRun=$null} } } 'accepted run changed'
$nonterminal=$terminal.PSObject.Copy();$nonterminal.IsTerminal=$false
Assert-Throws { Wait-BacktestingWorkerJoin -Accepted $accepted -DeadlineUtc $deadline -ReadStatus { [pscustomobject]@{Mode='Backtesting';CurrentRun=$nonterminal;Worker=$null;ActiveRun=$null} } } 'accepted run changed'
Write-Output 'Passed 5 worker-join regression cases; no API, database or process operations.'
