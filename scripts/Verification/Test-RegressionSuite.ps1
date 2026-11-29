[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Project,
    [string]$ResultsDirectory,
    [string]$ArtifactsDirectory
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$repository=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$manifest=Get-Content (Join-Path $repository 'test-support/regression-ci/manifest.json') -Raw | ConvertFrom-Json
$suite=@($manifest.dotnet | Where-Object project -eq $Project)
if($suite.Count -ne 1){throw "Project must identify exactly one inventoried regression suite: $Project"}
if(-not $ResultsDirectory){$ResultsDirectory=Join-Path $repository ".artifacts/regression-ci/$Project"}
$ResultsDirectory=[IO.Path]::GetFullPath($ResultsDirectory)
[IO.Directory]::CreateDirectory($ResultsDirectory) | Out-Null
$filter=($suite[0].classes | ForEach-Object {"FullyQualifiedName~$_"}) -join '|'
$projectFile=@(Get-ChildItem -LiteralPath (Join-Path $repository $Project) -Filter '*.csproj')
if($projectFile.Count -ne 1){throw "Expected one test project in $Project"}
Write-Output "Running $Project; required classes: $($suite[0].classes -join ', ')"
$buildProperties=@()
if($ArtifactsDirectory){$buildProperties=@('-p:UseArtifactsOutput=true',('-p:ArtifactsPath='+[IO.Path]::GetFullPath($ArtifactsDirectory)))}
& dotnet build $projectFile[0].FullName -m:1 -nodeReuse:false -p:UseSharedCompilation=false @buildProperties *> (Join-Path $ResultsDirectory 'build.log')
if($LASTEXITCODE -ne 0){Get-Content (Join-Path $ResultsDirectory 'build.log') -Tail 80;throw "$Project build failed"}
$targetDirectory=(& dotnet msbuild $projectFile[0].FullName -getProperty:TargetDir @buildProperties).Trim()
if($LASTEXITCODE -ne 0 -or -not(Test-Path -LiteralPath $targetDirectory)){throw 'Could not resolve the built test output directory'}
# Broker/storage tests share their disposable services. Serialize xUnit collections
# without propagating test-only MSBuild properties into production dependencies.
Copy-Item -LiteralPath (Join-Path $repository 'xunit.integration.runner.json') -Destination (Join-Path $targetDirectory 'xunit.runner.json')
& dotnet test $projectFile[0].FullName --no-build --no-restore -m:1 -nodeReuse:false @buildProperties --filter $filter --blame-hang-timeout 5m --logger 'trx;LogFileName=regressions.trx' --results-directory $ResultsDirectory *> (Join-Path $ResultsDirectory 'tests.log')
if($LASTEXITCODE -ne 0){Get-Content (Join-Path $ResultsDirectory 'tests.log') -Tail 100;throw "$Project regression tests failed"}
[xml]$trx=Get-Content (Join-Path $ResultsDirectory 'regressions.trx') -Raw
$counts=$trx.TestRun.ResultSummary.Counters
if([int]$counts.total -eq 0 -or [int]$counts.passed -ne [int]$counts.total){throw "$Project must execute and pass every selected test; skipped or missing results are failures"}
$observed=@($trx.TestRun.TestDefinitions.UnitTest | ForEach-Object {$_.TestMethod.className})
foreach($class in $suite[0].classes){if(-not @($observed | Where-Object {$_ -match "(^|\.)$([regex]::Escape($class))$"}).Count){throw "Required regression class did not execute: $class"}}
Get-Content (Join-Path $ResultsDirectory 'tests.log') | Select-String 'Passed!|Test Run Successful'
@{project=$Project;passed=[int]$counts.passed;requiredClasses=$suite[0].classes} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $ResultsDirectory 'summary.json')
