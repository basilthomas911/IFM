[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ProbeDirectory,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [Parameter(Mandatory)][string] $ExpectedOwnerPinsPath
)
$ErrorActionPreference = 'Stop'
# Preparation only: never builds, launches a process, opens a socket or edits an SDK.
$probeRoot = (Resolve-Path -LiteralPath $ProbeDirectory).Path
$expectedPath = (Resolve-Path -LiteralPath $ExpectedOwnerPinsPath).Path
$targetRoot = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $targetRoot) { throw 'SP09a fixture output must be fresh.' }
$expected = Get-Content -LiteralPath $expectedPath -Raw | ConvertFrom-Json -AsHashtable
$ownerNames = @('NATS.Client.Core','NATS.Client.JetStream','TomasAI.IFM.Framework.Messaging.Nats','TomasAI.IFM.Application.Backtesting.CaseSupervision')
if ($expected.Count -ne $ownerNames.Count) { throw 'Exactly four approved SDK/adapter/supervisor owner pins are required.' }
$owners = foreach ($name in $ownerNames) {
    $path = Join-Path $probeRoot ($name + '.dll')
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing fixture owner: $name" }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expected[$name] -cnotmatch '^[0-9a-f]{64}$' -or $expected[$name] -cne $actual) { throw "Unapproved fixture owner: $name" }
    [ordered]@{ Name=$name; Path=$path; Sha256=$actual; Bytes=(Get-Item -LiteralPath $path).Length }
}
$requiredNames = @('NatsSdkBudget.ComponentProbe.dll','NatsSdkBudget.ComponentProbe.deps.json','NatsSdkBudget.ComponentProbe.runtimeconfig.json','resources.json')
foreach ($name in $requiredNames) { if (-not (Test-Path -LiteralPath (Join-Path $probeRoot $name) -PathType Leaf)) { throw "Missing fixture input: $name" } }
$packageFiles = @(Get-ChildItem -LiteralPath $probeRoot -File -Recurse)
if ($packageFiles.Count -gt 10000) { throw 'Fixture package file inventory exceeds component bound.' }
if (@(Get-ChildItem -LiteralPath $probeRoot -Recurse | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 }).Count -gt 0) { throw 'Fixture package reparse entries are not accepted.' }
$fixtureNames = @($packageFiles | ForEach-Object { [IO.Path]::GetRelativePath($probeRoot,$_.FullName) } | Sort-Object)
$fixture = foreach ($name in $fixtureNames) {
    $path=Join-Path $probeRoot $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing fixture input: $name" }
    [ordered]@{ Name=$name; Path=$path; Sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant(); Bytes=(Get-Item -LiteralPath $path).Length }
}
# Parse enough to refuse accidentally unbounded/renamed resources before preparation.
$resource = Get-Content -LiteralPath (Join-Path $probeRoot 'resources.json') -Raw | ConvertFrom-Json
if ($resource.schemaVersion -ne 1 -or $resource.totalAttemptPhysicalSeconds -le 0 -or $resource.totalAttemptPhysicalSeconds -gt 86400 -or $resource.limits.queueBytes -le 0 -or $resource.limits.queueItems -le 0) { throw 'Invalid finite fixture resource profile.' }
$scenarios=@('default','finalizer','throughput-null','throughput-owned','deadline','custom-pool','oversize-copy','oversize-utf8','retention','core-capacity','core-drop','js-capacity','js-drop','sealed-owners')
$manifest=[ordered]@{ Schema='IFM.Backtesting.SP09aSdkFixturePreparation.v1'; Status='PreparedNotExecuted'; Scope='NoNetworkSdkConstructorAndMemoryComponentsOnly'; Owners=$owners; Fixture=$fixture; ExpectedOwnerPinsSha256=(Get-FileHash -LiteralPath $expectedPath -Algorithm SHA256).Hash.ToLowerInvariant(); Scenarios=$scenarios; ServerStarted=$false; HostStarted=$false; LifecycleExecuted=$false; SupervisionReady=$false }
[IO.Directory]::CreateDirectory($targetRoot) | Out-Null
# Exact input bytes, no regenerated approximation of caller-approved pins.
[IO.File]::WriteAllBytes((Join-Path $targetRoot 'expected-owner-pins.json'),[IO.File]::ReadAllBytes($expectedPath))
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $targetRoot 'fixture-preparation.json') -Encoding utf8
Write-Output (Join-Path $targetRoot 'fixture-preparation.json')
