<#
.SYNOPSIS
Runs one controlled options recovery against the running local Development stack.
.DESCRIPTION
Requires the API, native market-data Host and NATS to be running, Development
fault verification enabled, and both futures datasets receiving provider events.
The test observes Recovering/error -> Healthy/null, checks persisted audit facts
and older history, and samples unchanged futures owners and failure counters
through recovery and for at least 30 seconds afterward. The native recovery
deadline is unchanged. JSON evidence and TRX results are retained on failure.
Without the explicit opt-in, ordinary dotnet test runs skip this live test.
.EXAMPLE
./scripts/Verification/Test-ControlledOptionsRecovery.ps1 -LiveDevelopment
.EXAMPLE
./scripts/Verification/Test-ControlledOptionsRecovery.ps1 -LiveDevelopment -NoBuild -ResultsDirectory .artifacts/options-recovery-repeat
#>
[CmdletBinding()]
param(
    [switch]$LiveDevelopment,
    [string]$ApiUrl = 'http://localhost:22543',
    [string]$NatsUrl = 'nats://127.0.0.1:4222',
    [string]$ResultsDirectory,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
if (!$LiveDevelopment) { throw 'Pass -LiveDevelopment to run one controlled options fault against the running Development stack.' }
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$ResultsDirectory) { $ResultsDirectory = Join-Path $repository ('.artifacts/options-recovery-integration/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)) }
$ResultsDirectory = [IO.Path]::GetFullPath($ResultsDirectory)
New-Item -ItemType Directory -Force -Path $ResultsDirectory | Out-Null
$settings = @{
    IFM_LIVE_OPTIONS_RECOVERY = '1'
    IFM_LIVE_OPTIONS_RECOVERY_API = $ApiUrl
    IFM_LIVE_OPTIONS_RECOVERY_NATS = $NatsUrl
    IFM_LIVE_OPTIONS_RECOVERY_RESULTS = $ResultsDirectory
}
$previous = @{}
try {
    foreach ($name in $settings.Keys) { $previous[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $settings[$name]) }
    $arguments = @('test', (Join-Path $repository 'TomasAI.IFM.LivePipeline.IntegrationTests/TomasAI.IFM.LivePipeline.IntegrationTests.csproj'),
        '--filter', 'FullyQualifiedName~NativeOptionsRecoveryLiveIntegrationTests', '--nologo', '--verbosity', 'minimal', '/maxcpucount:1',
        '--logger', 'trx;LogFileName=controlled-options-recovery.trx', '--results-directory', $ResultsDirectory)
    if ($NoBuild) { $arguments += '--no-build' }
    & (Join-Path $repository 'scripts/Build/Invoke-DotNet.ps1') @arguments *> (Join-Path $ResultsDirectory 'test.log')
    if ($LASTEXITCODE -ne 0) { throw "Controlled options recovery integration test failed. See $ResultsDirectory/test.log and per-operation evidence." }
    # A skipped test is not a successful live verification.
    [xml]$trx = Get-Content (Join-Path $ResultsDirectory 'controlled-options-recovery.trx') -Raw
    $result = @($trx.SelectNodes("//*[local-name()='UnitTestResult']"))
    if ($result.Count -ne 1 -or $result[0].outcome -ne 'Passed') { throw 'Expected exactly one passed live integration test; skip/no-match is not success.' }
    Write-Output "Controlled options recovery integration test passed. Evidence: $ResultsDirectory"
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
