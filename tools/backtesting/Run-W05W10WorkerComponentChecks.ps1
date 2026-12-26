param([Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output=[IO.Path]::GetFullPath($EvidenceDirectory,$repoRoot)
$allowed=[IO.Path]::GetFullPath((Join-Path $repoRoot '.artifacts/w10a/evidence'))+[IO.Path]::DirectorySeparatorChar
if(-not $output.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $output)){throw 'A new W10a component evidence directory is required'}
New-Item -ItemType Directory -Path $output | Out-Null
$project=Join-Path $repoRoot 'TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests/TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests.csproj'
$priorPins=$env:IFM_W10_TEST_OWNER_PINS
$priorProof=$env:IFM_W10_TEST_OWNER_PROOF
Push-Location $repoRoot
try {
    # Compilation and in-process fixtures only. This does not invoke an IFM application or a trading replay.
    & dotnet build $project --no-restore -p:UseSupervisedCandidate=true -v:q *> (Join-Path $output 'build.log')
    if($LASTEXITCODE -ne 0){throw 'Candidate component build failed; inspect build.log'}
    $runtime=Join-Path $repoRoot '.artifacts/w10a/private/worker-candidate-tests/net11.0'
    $names=@('NATS.Client.Core','NATS.Client.JetStream','TomasAI.IFM.Application.Api.Server.Core','TomasAI.IFM.Framework.Storage','TomasAI.IFM.Framework.Messaging.Nats','TomasAI.IFM.Application.Storage','TomasAI.IFM.Application.Backtesting.CaseSupervision','TomasAI.IFM.Application.Backtesting.CaseAccess','TomasAI.IFM.Application.Backtesting.RunHostV2','TomasAI.IFM.Application.Backtesting','TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2','TomasAI.IFM.Application.Backtesting.CaseScheduling','TomasAI.IFM.Application.Backtesting.CaseControl')
    $pins=[ordered]@{}
    foreach($name in $names){$pins[$name]=(Get-FileHash -LiteralPath (Join-Path $runtime ($name+'.dll')) -Algorithm SHA256).Hash.ToLowerInvariant()}
    $candidateCore=Join-Path $repoRoot '.artifacts/w10a/overlays/CoreInfraV3/net11.0/TomasAI.IFM.Application.Api.Server.Core.dll'
    if($pins['TomasAI.IFM.Application.Api.Server.Core'] -ne (Get-FileHash -LiteralPath $candidateCore -Algorithm SHA256).Hash.ToLowerInvariant()){throw 'Frozen or ambient Core selected instead of the supervised candidate'}
    $overlays=@{'TomasAI.IFM.Framework.Storage'='StorageInfraV2';'TomasAI.IFM.Framework.Messaging.Nats'='MessagingInfraV3';'TomasAI.IFM.Application.Storage'='ApplicationStorageInfraV2'}
    foreach($name in $overlays.Keys){$source=Join-Path $repoRoot ('.artifacts/w10a/overlays/'+$overlays[$name]+'/net11.0/'+$name+'.dll');if($pins[$name] -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()){throw ('Stale transitive overlay selected: '+$name)}}
    $sdkOwners=@{'NATS.Client.Core'='Core';'NATS.Client.JetStream'='JetStream'}
    foreach($name in $sdkOwners.Keys){$source=Join-Path $repoRoot ('.artifacts/w10a/sdk-fork/'+$sdkOwners[$name]+'/net10.0/'+$name+'.dll');if($pins[$name] -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()){throw ('Original SDK selected instead of isolated fork: '+$name)}}
    $env:IFM_W10_TEST_OWNER_PINS=Join-Path $output 'expected-owners.json'
    $env:IFM_W10_TEST_OWNER_PROOF=Join-Path $output 'actual-owners-before-effects.json'
    $pins | ConvertTo-Json | Set-Content -LiteralPath $env:IFM_W10_TEST_OWNER_PINS -Encoding utf8
    $filter='FullyQualifiedName~WorkerKernelTests|FullyQualifiedName~WorkerSupervisionTests|FullyQualifiedName~NormalConfigurationTests|FullyQualifiedName~CaseAccessCompositionTests|FullyQualifiedName~WorkerOwnedCleanupTests'
    & dotnet test $project --no-build --no-restore -p:UseSupervisedCandidate=true --filter $filter --logger 'trx;LogFileName=worker-components.trx' --results-directory $output -v:q *> (Join-Path $output 'tests.log')
    if($LASTEXITCODE -ne 0){throw 'Candidate component checks failed; inspect tests.log'}
    if(-not(Test-Path -LiteralPath $env:IFM_W10_TEST_OWNER_PROOF)){throw 'Missing actual loaded-owner assertions before fixture effects'}
    [xml]$trx=Get-Content -LiteralPath (Join-Path $output 'worker-components.trx') -Raw
    $counters=$trx.TestRun.ResultSummary.Counters
    if([int]$counters.total -lt 24 -or [int]$counters.failed -ne 0 -or [int]$counters.passed -ne [int]$counters.total){throw 'Incomplete component result set'}
    $report=[ordered]@{Status='Passed';Scope='WorkerComponentsOnly';Passed=[int]$counters.passed;SelectedOwners=$names.Count;NormalApplicationStarted=$false;FullLifecycleExecuted=$false;HistoryRequalified=$false;BootstrapPackageReady=$false}
    $report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'receipt.json') -Encoding utf8
    $report | ConvertTo-Json -Compress
} finally {
    $env:IFM_W10_TEST_OWNER_PINS=$priorPins
    $env:IFM_W10_TEST_OWNER_PROOF=$priorProof
    Pop-Location
}
