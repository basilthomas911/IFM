param(
    [Parameter(Mandatory)][string]$Manifest,
    [Parameter(Mandatory)][string]$OutputRoot,
    [switch]$VerifyReproducibility
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$manifestPath = [IO.Path]::GetFullPath($Manifest)
$outputPath = [IO.Path]::GetFullPath($OutputRoot)
$researchResults = [IO.Path]::GetFullPath((Join-Path $repo '.test-results'))
if (-not $outputPath.StartsWith($researchResults + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Pilot outputs must be isolated beneath this repository .test-results directory.'
}
if (Test-Path -LiteralPath $outputPath) { throw 'Choose a new output directory; existing evidence is preserved.' }
New-Item -ItemType Directory -Path $outputPath | Out-Null
Push-Location $repo
try {
    & dotnet test research/FuturesItiHmm.Tests/FuturesItiHmm.Tests.csproj --configuration Release --logger 'trx;LogFileName=numerics.trx' --results-directory (Join-Path $outputPath 'tests') --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Numerical regression suite failed.' }
    foreach ($project in @('research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj','research/FuturesItiHmm.Replay.Runner/FuturesItiHmm.Replay.Runner.csproj')) {
        & dotnet build $project --configuration Release --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "Research runner build failed: $project" }
    }
    $locked = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $runs = if ($VerifyReproducibility) { @('first','repeat') } else { @('first') }
    foreach ($run in $runs) {
        $runRoot = Join-Path $outputPath $run
        New-Item -ItemType Directory -Path $runRoot | Out-Null
        $replay = Join-Path $runRoot 'replay'
        & dotnet run --project research/FuturesItiHmm.Replay.Runner --configuration Release --no-build -- $manifestPath $replay
        if ($LASTEXITCODE -ne 0) { throw 'Source replay blocked; inspect the explicit error. No downstream fit is attempted.' }
        $segments = [Collections.Generic.List[object]]::new()
        foreach ($session in $locked.Sessions | Where-Object Role -eq 'HmmTraining') {
            $day = Get-Content -LiteralPath (Join-Path $replay ($session.Date + '.json')) -Raw | ConvertFrom-Json
            $observations = @($day.Events | ForEach-Object {
                [ordered]@{ EventSymbol=$_.CanonicalEvent; ContextSymbol=$_.Context; Continuous=$_.Raw; Observed=$_.Mask }
            })
            $segments.Add($observations)
        }
        $trainingInput = Join-Path $runRoot 'hmm-training.json'
        [ordered]@{StateCount=3;Segments=$segments.ToArray()} | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $trainingInput -Encoding utf8
        $hmmReport = Join-Path $runRoot 'hmm-training-report.json'
        & dotnet run --project research/FuturesItiHmm.Runner --configuration Release --no-build -- --train $trainingInput | Set-Content -LiteralPath $hmmReport -Encoding utf8
        if ($LASTEXITCODE -ne 0) { throw 'HMM ModelFitFailed; original diagnostics are preserved.' }
        $fit = Join-Path $runRoot 'fit'
        & dotnet run --project research/FuturesItiHmm.Replay.Runner --configuration Release --no-build -- --fit $manifestPath $replay $hmmReport $fit
        if ($LASTEXITCODE -ne 0) { throw 'Head fitting or validation blocked.' }
        $evaluation = Join-Path $runRoot 'evaluation'
        & dotnet run --project research/FuturesItiHmm.Replay.Runner --configuration Release --no-build -- --evaluate $manifestPath $replay (Join-Path $fit 'model.json') $evaluation
        if ($LASTEXITCODE -ne 0) { throw 'Locked pilot evaluation blocked.' }
        & python research/verify_pilot.py $manifestPath $replay $fit $evaluation
        if ($LASTEXITCODE -ne 0) { throw 'Independent Python source/numerical verification failed.' }
    }
    if ($VerifyReproducibility) {
        $first = Join-Path $outputPath 'first'
        $repeat = Join-Path $outputPath 'repeat'
        $verified = [Collections.Generic.List[string]]::new()
        foreach ($area in @('replay','fit','evaluation')) {
            foreach ($file in Get-ChildItem -LiteralPath (Join-Path $first $area) -File -Filter '*.json') {
                $relative = Join-Path $area $file.Name
                $other = Join-Path $repeat $relative
                if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $other -Algorithm SHA256).Hash) {
                    throw "Reproducibility mismatch: $relative"
                }
                $verified.Add($relative)
            }
        }
        [ordered]@{Status='Passed';ManifestSha256=(Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash;ByteIdenticalFiles=$verified.ToArray()} |
            ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $outputPath 'reproducibility.json') -Encoding utf8
    }
    Write-Output "Research pilot verification passed. Evidence: $outputPath"
}
finally { Pop-Location }
