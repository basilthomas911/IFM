[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$PlanPath = 'C:\repos\IFM\.test-results\artifact-cleanup-20261212\approved-build-files.json',
    [ValidateSet('Artifacts','Benchmarks')][string]$Scope = 'Artifacts'
)
$ErrorActionPreference = 'Stop'
if ($Scope -eq 'Benchmarks' -and !$PSBoundParameters.ContainsKey('PlanPath')) {
    $PlanPath = 'C:\repos\IFM\.test-results\benchmark-cleanup-20261212\approved-build-files.json'
}
if ($PSVersionTable.PSVersion.Major -lt 7) {
    $hosts = @(
        (Join-Path $env:ProgramFiles 'PowerShell\7\pwsh.exe'),
        (Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe')
    )
    $onPath = Get-Command pwsh.exe -ErrorAction SilentlyContinue
    if ($onPath) { $hosts = @($onPath.Source) + $hosts }
    $modern = $hosts | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (!$modern) { throw 'PowerShell 7 is required for long artifact paths.' }
    $forward = @('-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath,'-PlanPath',$PlanPath,'-Scope',$Scope)
    if ($WhatIfPreference) { $forward += '-WhatIf' }
    if ($PSBoundParameters.ContainsKey('Confirm') -and $PSBoundParameters['Confirm']) { $forward += '-Confirm' }
    Write-Host 'Using PowerShell 7 for long artifact paths.'
    & $modern @forward
    exit $LASTEXITCODE
}

$root = if ($Scope -eq 'Benchmarks') { 'E:\IFM\BenchmarkArtifacts' } else { 'E:\IFM\.artifacts' }
if ((Resolve-Path -LiteralPath $root).Path -cne $root -or
    ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected artifacts root.'
}
$plan = @(Get-Content -LiteralPath $PlanPath -Raw | ConvertFrom-Json)
$cutoff = [datetime]::UtcNow.AddDays(-14)
$protectedNames = @('standalone-rust-ui','rust-ui','database-backup','app','publish','published',
    'package','packages','deployment','deployments')
$symbols = @('.pdb','.ilk','.ipdb','.iobj','.pch')
$compiled = @('.dll','.exe','.o','.obj','.rlib','.rmeta','.lib','.a','.exp','.idb','.cache') + $symbols
$buildDirectories = @('obj')
if ($Scope -eq 'Benchmarks') {
    $compiled += @('.so','.dylib')
    $buildDirectories += @('bin','generated','build')
    $protectedNames += @('results','summary','traces','symbols','data','inputs','source','src')
}
$checked = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$valid = [Collections.Generic.List[string]]::new()
$skipped = 0
[long]$plannedBytes = 0
# Validate the complete plan before the first deletion. Delete individual compiler
# files only: never recurse, remove a directory, or follow a junction/symlink.
foreach ($entry in $plan) {
    $path = [IO.Path]::GetFullPath($entry.Path)
    if (!$path.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'A planned file escaped the artifacts root.'
    }
    $parts = $path.Substring($root.Length + 1).Split('\')
    foreach ($part in $parts) {
        if ($part -in $protectedNames) { throw "Protected application directory in plan: $path" }
    }
    $ext = [IO.Path]::GetExtension($path).ToLowerInvariant()
    $insideBuild = @($parts | Where-Object { $_ -in $buildDirectories }).Count -gt 0
    if (($ext -notin $symbols -and !($ext -in $compiled -and $insideBuild)) -or
        ($ext -eq '.cache' -and 'obj' -notin $parts)) {
        throw "Not an eligible compiler file: $path"
    }
    $parent = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($path))
    while (!$parent.FullName.Equals($root, [StringComparison]::OrdinalIgnoreCase)) {
        if (!$parent.FullName.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Unexpected ancestor directory.'
        }
        if (!$checked.Add($parent.FullName)) { break }
        if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse directory: $parent" }
        $parent = $parent.Parent
    }
    if (![IO.File]::Exists($path)) { $skipped++; continue }
    $file = [IO.FileInfo]::new($path)
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse file: $path" }
    if ($file.Length -ne $entry.Bytes -or
        $file.LastWriteTimeUtc -ne ([datetime]$entry.ModifiedUtc).ToUniversalTime() -or
        $file.LastWriteTimeUtc -ge $cutoff) { $skipped++; continue }
    $valid.Add($path)
    $plannedBytes += $file.Length
}
Write-Host ("Validated {0:N0} obsolete compiler files ({1:N2} GiB); skipped {2:N0} missing/changed/recent files." -f
    $valid.Count, ($plannedBytes / 1GB), $skipped)
if (!$PSCmdlet.ShouldProcess($root, "Permanently delete only the $($valid.Count) validated obsolete compiler files")) { return }
$before = (Get-PSDrive E).Free
foreach ($path in $valid) { Remove-Item -LiteralPath $path -Force -ErrorAction Stop }
$remaining = @($valid | Where-Object { [IO.File]::Exists($_) }).Count
$after = (Get-PSDrive E).Free
$result = [pscustomobject]@{
    DeletedCompilerFiles = $valid.Count - $remaining
    RemainingPlannedFiles = $remaining
    SkippedMissingChangedOrRecent = $skipped
    LogicalGiBRemoved = [math]::Round($plannedBytes / 1GB, 2)
    ReclaimedGiB = [math]::Round(($after - $before) / 1GB, 2)
    FreeGiB = [math]::Round($after / 1GB, 2)
    Preserved = 'Research data/results, source files, application packages and all directories'
}
$result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path (Split-Path $PlanPath) 'cleanup-result.json')
$result
