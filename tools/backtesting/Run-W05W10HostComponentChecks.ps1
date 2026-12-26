param([Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output=[IO.Path]::GetFullPath($EvidenceDirectory,$repoRoot)
$allowed=[IO.Path]::GetFullPath((Join-Path $repoRoot '.artifacts/w10a/evidence'))+[IO.Path]::DirectorySeparatorChar
if(-not $output.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $output)){throw 'A new W10a Host component evidence directory is required'}
New-Item -ItemType Directory -Path $output | Out-Null
$names=@('IFM_W10_PROCESS_SCOPE_HOST_SHA','IFM_W10_PROCESS_SCOPE_PROOF','IFM_W10_PROCESS_SCOPE_DEPENDENCY_PINS')
$prior=@{};foreach($name in $names){$prior[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $repoRoot
try {
    $project='tools/backtesting/ControlHost.Configuration.UnitTests/ControlHost.Configuration.UnitTests.csproj'
    # Restore the project graph too: old assets can otherwise reintroduce a transitive overlay.
    & dotnet build $project -v:q *> (Join-Path $output 'build.log')
    if($LASTEXITCODE -ne 0){throw 'Host component build failed; inspect build.log'}
    $runtime='tools/backtesting/ControlHost.Configuration.UnitTests/bin/Debug/net11.0'
    $sources=[ordered]@{
        'NATS.Client.Core'='.artifacts/w10a/sdk-fork/Core/net10.0/NATS.Client.Core.dll'
        'NATS.Client.JetStream'='.artifacts/w10a/sdk-fork/JetStream/net10.0/NATS.Client.JetStream.dll'
        'TomasAI.IFM.Application.Api.Server.Core'='.artifacts/w10a/overlays/CoreInfraV3/net11.0/TomasAI.IFM.Application.Api.Server.Core.dll'
        'TomasAI.IFM.Framework.Messaging.Nats'='.artifacts/w10a/overlays/MessagingInfraV3/net11.0/TomasAI.IFM.Framework.Messaging.Nats.dll'
        'TomasAI.IFM.Framework.Storage'='.artifacts/w10a/overlays/StorageInfraV2/net11.0/TomasAI.IFM.Framework.Storage.dll'
        'TomasAI.IFM.Application.Storage'='.artifacts/w10a/overlays/ApplicationStorageInfraV2/net11.0/TomasAI.IFM.Application.Storage.dll'
    }
    $pins=[ordered]@{}
    foreach($name in $sources.Keys){
        $pin=(Get-FileHash -LiteralPath $sources[$name] -Algorithm SHA256).Hash.ToLowerInvariant()
        if($pin -ne (Get-FileHash -LiteralPath (Join-Path $runtime ($name+'.dll')) -Algorithm SHA256).Hash.ToLowerInvariant()){throw ('Stale transitive Host dependency selected: '+$name)}
        $pins[$name]=$pin
    }
    $env:IFM_W10_PROCESS_SCOPE_HOST_SHA=(Get-FileHash (Join-Path $runtime 'CaseControl.Host.dll')).Hash.ToLowerInvariant()
    if($env:IFM_W10_PROCESS_SCOPE_HOST_SHA -ne (Get-FileHash 'tools/backtesting/CaseControl.Host/bin/Debug/net11.0/CaseControl.Host.dll').Hash.ToLowerInvariant()){throw 'Unexpected Host owner selected'}
    $env:IFM_W10_PROCESS_SCOPE_DEPENDENCY_PINS=Join-Path $output 'expected-dependencies.json'
    $env:IFM_W10_PROCESS_SCOPE_PROOF=Join-Path $output 'actual-owners-before-effects.json'
    $pins | ConvertTo-Json | Set-Content -LiteralPath $env:IFM_W10_PROCESS_SCOPE_DEPENDENCY_PINS -Encoding utf8
    & dotnet test $project --no-build --no-restore --logger 'trx;LogFileName=host-components.trx' --results-directory $output -v:q *> (Join-Path $output 'tests.log')
    if($LASTEXITCODE -ne 0){throw 'Host component checks failed; inspect tests.log'}
    if(-not(Test-Path -LiteralPath $env:IFM_W10_PROCESS_SCOPE_PROOF)){throw 'Missing actual loaded-owner assertions before effects'}
    [xml]$trx=Get-Content -LiteralPath (Join-Path $output 'host-components.trx') -Raw
    $counters=$trx.TestRun.ResultSummary.Counters
    if([int]$counters.total -lt 29 -or [int]$counters.failed -ne 0 -or [int]$counters.passed -ne [int]$counters.total){throw 'Incomplete Host component result set'}
    $report=[ordered]@{Status='Passed';Scope='HostComponentsOnly';Passed=[int]$counters.passed;HostSha256=$env:IFM_W10_PROCESS_SCOPE_HOST_SHA;VerifiedDependencies=$pins.Count;NormalApplicationStarted=$false;FullLifecycleExecuted=$false;BootstrapPackageReady=$false}
    $report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'receipt.json') -Encoding utf8
    $report | ConvertTo-Json -Compress
} finally {
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$prior[$name])}
    Pop-Location
}
