# Read-only package evidence; dot-sourcing defines functions and starts nothing.
Set-StrictMode -Version Latest
function Get-BacktestingRuntimePackages($Configuration) {
    $worker = [IO.Path]::GetFullPath([string]$Configuration.WorkerExecutablePath)
    if (-not [IO.Path]::IsPathRooted([string]$Configuration.WorkerExecutablePath)) { throw 'Absolute configured worker executable is required.' }
    $assembly = $Configuration.PSObject.Properties['WorkerAssemblyPath']
    $workerRoot = [IO.Path]::GetDirectoryName($worker)
    if ($assembly -and $assembly.Value) {
        if (-not [IO.Path]::IsPathRooted([string]$assembly.Value)) { throw 'Absolute configured worker assembly is required.' }
        $workerRoot = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath([string]$assembly.Value))
    }
    $paths = [ordered]@{ 'WorkerExecutable' = $worker }
    if ($assembly -and $assembly.Value) { $paths['WorkerAssembly'] = [IO.Path]::GetFullPath([string]$assembly.Value) }
    $required = @('TomasAI.IFM.Application.Api.Server.Core.dll', 'TomasAI.IFM.Application.Storage.dll',
        'TomasAI.IFM.Domain.MarketData.Feed.dll', 'TomasAI.IFM.Application.Backtesting.dll',
        'TomasAI.IFM.Application.Backtesting.Worker.dll', 'TomasAI.IFM.Application.Backtesting.RunHost.dll',
        'TomasAI.IFM.Application.Backtesting.Control.dll')
    foreach ($name in $required) {
        if (-not [IO.File]::Exists((Join-Path $workerRoot $name))) { throw ('Required actual worker package is missing: ' + $name) }
    }
    $managed = @(Get-ChildItem -LiteralPath $workerRoot -Filter 'TomasAI.IFM.*.dll' -File | Sort-Object Name)
    if ($managed.Count -lt $required.Count -or $managed.Count -gt 256) { throw 'Worker package evidence exceeds the bounded assembly set.' }
    foreach ($file in $managed) { $paths['Worker/' + $file.Name] = $file.FullName }
    $ui = $Configuration.PSObject.Properties['UiExecutablePath']
    if ($ui -and $ui.Value) {
        if (-not [IO.Path]::IsPathRooted([string]$ui.Value)) { throw 'Absolute configured UI executable is required.' }
        $paths['UiExecutable'] = [IO.Path]::GetFullPath([string]$ui.Value)
    }
    $hostDll = Join-Path ([IO.Path]::GetDirectoryName($workerRoot)) 'Host/TomasAI.IFM.Application.Backtesting.Host.dll'
    if ([IO.File]::Exists($hostDll)) { $paths['ControlHost'] = [IO.Path]::GetFullPath($hostDll) }
    $files = @(); [long]$total = 0
    foreach ($entry in $paths.GetEnumerator()) {
        $file = Get-Item -LiteralPath $entry.Value -ErrorAction Stop
        if ($file.PSIsContainer -or $file.Length -le 0 -or $file.Length -gt 536870912) { throw 'Runtime package is missing, empty or exceeds the file bound.' }
        $total += $file.Length
        if ($total -gt 1073741824) { throw 'Runtime package evidence exceeds the aggregate byte bound.' }
        $stream = [IO.File]::OpenRead($file.FullName)
        $algorithm = [Security.Cryptography.SHA256]::Create()
        try { $digest = [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
        finally { $algorithm.Dispose(); $stream.Dispose() }
        $files += [ordered]@{ Role = $entry.Key; Path = $file.FullName; Bytes = $file.Length;
            Sha256 = $digest }
    }
    return [ordered]@{ Version = 1; Files = $files; TerminalVerified = $false }
}
function Assert-BacktestingRuntimePackagesUnchanged($Before, $Configuration) {
    $after = Get-BacktestingRuntimePackages $Configuration
    $left = @($Before.Files | ForEach-Object { $_.Role + '|' + $_.Bytes + '|' + $_.Sha256 })
    $right = @($after.Files | ForEach-Object { $_.Role + '|' + $_.Bytes + '|' + $_.Sha256 })
    if (($left -join "`n") -cne ($right -join "`n")) { throw 'Actual runtime packages changed between qualification Start and terminal evidence.' }
    $Before.TerminalVerified = $true
}
