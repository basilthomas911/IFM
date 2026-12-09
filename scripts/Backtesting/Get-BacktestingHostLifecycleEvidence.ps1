# Reads only the exact controller identity captured before Start. Starts nothing.
function Get-BacktestingHostLifecycleEvidence([string]$StateRoot, $Controller) {
    if ($null -eq $Controller) { return @{ Status='ControllerIdentityUnavailable' } }
    if (-not [IO.Path]::IsPathRooted($StateRoot) -or [long]$Controller.ProcessId -le 0 -or [long]$Controller.StartedUtcTicks -le 0) { throw 'Invalid lifecycle evidence identity.' }
    $name=([long]$Controller.ProcessId).ToString([Globalization.CultureInfo]::InvariantCulture)+'-'+([long]$Controller.StartedUtcTicks).ToString([Globalization.CultureInfo]::InvariantCulture)+'.jsonl'
    $path=Join-Path (Join-Path $StateRoot 'control/host-lifecycle') $name
    if (-not [IO.File]::Exists($path)) { return @{Status='NotPublished';ControllerProcessId=$Controller.ProcessId;ControllerStartedUtcTicks=$Controller.StartedUtcTicks} }
    $file=Get-Item -LiteralPath $path
    if ($file.Length -gt 1048576) { throw 'Lifecycle diagnostic file exceeds its byte bound.' }
    $lines=@([IO.File]::ReadAllLines($path))
    if ($lines.Count -gt 128) { $lines=@($lines | Select-Object -Last 128) }
    $rows=@()
    foreach($line in $lines) {
        $row=$line | ConvertFrom-Json
        if ($row.ProcessId -ne $Controller.ProcessId -or $row.StartedUtcTicks -ne $Controller.StartedUtcTicks) { throw 'Lifecycle diagnostic belongs to another controller.' }
        $errors=@($row.Errors | Select-Object -First 4 | Select-Object Type,HResult,SqlState,NativeErrorCode,Stack)
        $rows+=@{PhysicalUtc=$row.PhysicalUtc;Stage=$row.Stage;Trigger=$row.Trigger;ControllerStatus=$row.ControllerStatus;UiProcessId=$row.UiProcessId;UiExitCode=$row.UiExitCode;Errors=$errors}
    }
    return @{Status='Captured';ControllerProcessId=$Controller.ProcessId;ControllerStartedUtcTicks=$Controller.StartedUtcTicks;Rows=$rows}
}
