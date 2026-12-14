[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ArtifactsPath,
    [Parameter(Mandatory)][string] $ResultsPath,
    [Parameter(Mandatory)][ValidateSet(10,11)][int] $RuntimeMajor,
    [string] $RecordedNoTradeDirectory = '.test-results/recorded-notrade-20261204',
    [string[]] $ProjectNames = @()
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Absolute([string] $path) { [IO.Path]::GetFullPath($path, $repository) }
$artifacts = Absolute $ArtifactsPath
$results = Absolute $ResultsPath
$recording = Absolute $RecordedNoTradeDirectory
if (!(Test-Path -LiteralPath $recording -PathType Container)) { throw 'The required recorded NoTrade input directory is missing.' }
New-Item -ItemType Directory -Path $results -Force | Out-Null
[xml] $pilot = Get-Content (Join-Path $PSScriptRoot 'Net11RuntimeRootPilot.targets') -Raw
$names = $pilot.SelectSingleNode('//_Net11PilotRoots').InnerText.Split('|', [StringSplitOptions]::RemoveEmptyEntries)
if ($ProjectNames.Count) {
    foreach ($name in $ProjectNames) {
        if ($name -notmatch '^[A-Za-z0-9._-]+$') { throw 'ProjectNames must contain project names, not paths.' }
    }
    $names = $ProjectNames
}
$oldRollForward = $env:DOTNET_ROLL_FORWARD
$oldRecording = $env:IFM_RECORDED_NOTRADE_DIRECTORY
$oldLive = $env:IFM_DATABENTO_COMPOSITION_LIVE_TESTS
$oldDotnetHost = $env:DOTNET_HOST_PATH
$rows = [Collections.Generic.List[object]]::new()
try {
    # Keep real major-version controls; no cross-major roll-forward fallback.
    $env:DOTNET_ROLL_FORWARD = 'LatestPatch'
    $env:IFM_RECORDED_NOTRADE_DIRECTORY = $recording
    $env:IFM_DATABENTO_COMPOSITION_LIVE_TESTS = 'false'
    $env:DOTNET_HOST_PATH = (Get-Command dotnet -CommandType Application).Source
    foreach ($name in $names) {
        $directory = Join-Path $artifacts "bin/$name/release"
        $assembly = Join-Path $directory "$name.dll"
        $runtime = Get-Content (Join-Path $directory "$name.runtimeconfig.json") -Raw | ConvertFrom-Json
        if ($runtime.runtimeOptions.tfm -ne "net$RuntimeMajor.0") { throw "Unexpected target for $name" }
        $trxName = "$name.trx"
        $log = Join-Path $results "$name.log"
        # A separate host per assembly prevents process-wide listeners/caches from
        # contaminating another assembly's allocation or lifecycle observations.
        & dotnet vstest $assembly "--Settings:$(Join-Path $repository 'integration.runsettings')" `
            "--Logger:trx;LogFileName=$trxName" "--ResultsDirectory:$results" *> $log
        $code = $LASTEXITCODE
        [xml] $trx = Get-Content (Join-Path $results $trxName) -Raw
        $counts = $trx.TestRun.ResultSummary.Counters
        $skipped = @($trx.TestRun.Results.UnitTestResult | Where-Object outcome -eq 'NotExecuted').Count
        $row = [pscustomobject]@{ Project=$name; Target=$runtime.runtimeOptions.tfm; ExitCode=$code;
            Total=[int]$counts.total; Passed=[int]$counts.passed; Failed=[int]$counts.failed;
            Skipped=$skipped; AssemblySha256=(Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash }
        $rows.Add($row)
        $row | ConvertTo-Json -Compress
        $rows | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $results 'cohort.json')
    }
} finally {
    $env:DOTNET_ROLL_FORWARD = $oldRollForward
    $env:IFM_RECORDED_NOTRADE_DIRECTORY = $oldRecording
    $env:IFM_DATABENTO_COMPOSITION_LIVE_TESTS = $oldLive
    $env:DOTNET_HOST_PATH = $oldDotnetHost
}
if (@($rows | Where-Object ExitCode -ne 0).Count) { exit 1 }
