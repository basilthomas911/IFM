param(
    [string]$Manifest = 'research/pilots/dynamic-v2/experiment.json',
    [Parameter(Mandatory)][string]$OutputRoot,
    [switch]$VerifyReproducibility
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$destination = [IO.Path]::GetFullPath($OutputRoot)
$allowed = [IO.Path]::GetFullPath((Join-Path $repo '.test-results')) + [IO.Path]::DirectorySeparatorChar
if (-not $destination.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $destination)) {
    throw 'Choose a new output directory beneath this repository .test-results; existing evidence is preserved.'
}
New-Item -ItemType Directory -Path $destination | Out-Null
Push-Location $repo
try {
    & dotnet test research/FuturesItiHmm.Tests/FuturesItiHmm.Tests.csproj --configuration Release --nologo -v quiet --logger 'trx;LogFileName=research.trx' --results-directory (Join-Path $destination 'tests')
    if ($LASTEXITCODE -ne 0) { throw 'Research regression tests failed.' }
    & dotnet build research/FuturesItiHmm.Replay.Runner --configuration Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Research runner build failed.' }
    $runs = if ($VerifyReproducibility) { @('first','repeat') } else { @('first') }
    foreach ($run in $runs) {
        $runPath = Join-Path $destination $run
        & dotnet research/FuturesItiHmm.Replay.Runner/bin/Release/net10.0/FuturesItiHmm.Replay.Runner.dll --dynamic $Manifest $runPath
        $runExit = $LASTEXITCODE
        if ($runExit -notin @(0,3)) { throw "Research implementation/fit failed with exit $runExit." }
        Copy-Item -LiteralPath research/pilots/dynamic-v2/calculation-provenance.json -Destination (Join-Path $runPath 'calculation-provenance.json')
        & python research/verify_wave_research.py $Manifest $runPath
        if ($LASTEXITCODE -ne 0) { throw 'Independent research verification failed.' }
        & python research/inspect_wave_calculations.py (Join-Path $runPath 'model.json') (Join-Path $runPath 'development-full-waves.jsonl') (Join-Path $runPath 'development-calculations.jsonl')
        if ($LASTEXITCODE -ne 0) { throw 'Complete-wave calculation expansion failed.' }
    }
    if ($VerifyReproducibility) {
        $first = Join-Path $destination 'first'
        $repeat = Join-Path $destination 'repeat'
        $files = @(Get-ChildItem -LiteralPath $first -File -Recurse | Where-Object Extension -in @('.json','.jsonl'))
        $otherFiles = @(Get-ChildItem -LiteralPath $repeat -File -Recurse | Where-Object Extension -in @('.json','.jsonl'))
        if ($files.Count -ne $otherFiles.Count) { throw 'Reproducibility output file sets differ.' }
        $verified = @($files | ForEach-Object {
            $relative = [IO.Path]::GetRelativePath($first, $_.FullName)
            $other = Join-Path $repeat $relative
            if (-not (Test-Path -LiteralPath $other) -or (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath $other).Hash) {
                throw "Reproducibility mismatch: $relative"
            }
            $relative
        })
        [ordered]@{Status='Passed';ByteIdenticalFiles=$verified} | ConvertTo-Json -Depth 8 |
            Set-Content -LiteralPath (Join-Path $destination 'reproducibility.json') -Encoding utf8
    }
    $final = Get-Content -LiteralPath (Join-Path $destination 'first/verification.json') -Raw | ConvertFrom-Json
    Write-Output "Research verification finished. Status: $($final.Status). Evidence: $destination"
}
finally { Pop-Location }
