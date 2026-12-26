param([Parameter(Mandatory)][string]$NewBuildRoot,
      [Parameter(Mandatory)][string]$FinancialPackageRoot,
      [Parameter(Mandatory)][string]$WorkflowPackageRoot,
      [Parameter(Mandatory)][string]$WaveRunnerDirectory,
      [string]$V33References='D:\IFM\Backtesting\B3-Candidate-Packages\b5-morning-bear-loss-v33\parent')
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$destination=[IO.Path]::GetFullPath($NewBuildRoot)
if(Test-Path -LiteralPath $destination){throw 'A new build directory is required'}
$null=New-Item -ItemType Directory -Path $destination
function Xml([string]$value){[Security.SecurityElement]::Escape($value)}
$overlays=@(
 (Join-Path $FinancialPackageRoot 'storage/out/TomasAI.IFM.Application.Storage.dll'),
 (Join-Path $FinancialPackageRoot 'core/out/TomasAI.IFM.Application.Api.Server.Core.dll'),
 (Join-Path $FinancialPackageRoot 'root/out/SnapshotFinancialNormalRoot.dll'),
 (Join-Path $FinancialPackageRoot 'publication/out/SnapshotFinancialNativePublication.dll'),
 (Join-Path $FinancialPackageRoot 'aggregate/out/SnapshotFinancialAggregateAdapter.dll'),
 (Join-Path $FinancialPackageRoot 'cache/out/Ifm.InMemoryCSharp.FinancialPreparedJournal.dll'),
 (Join-Path $WorkflowPackageRoot 'out/TomasAI.IFM.Domain.Trade.dll'),
 (Join-Path $WaveRunnerDirectory 'IMWaveRunner.dll'),
 (Join-Path $WaveRunnerDirectory 'IMPreparedContext.dll'))
foreach($path in $overlays){if(-not(Test-Path -LiteralPath $path -PathType Leaf)){throw ('Missing explicit candidate dependency: '+$path)}}
$excludeNames=@($overlays|ForEach-Object {[IO.Path]::GetFileName($_)})+@('SnapshotFinancialLifecycleLaunch.dll','SnapshotFinancialPretradeChild.dll')
$exclude=($excludeNames|ForEach-Object {Xml (Join-Path $V33References $_)}) -join ';'
$references='<Reference Include="'+(Xml (Join-Path $V33References '*.dll'))+'" Exclude="'+$exclude+'"/>'
foreach($path in $overlays){$references+='<Reference Include="'+(Xml $path)+'"/>'}
$common='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemDefinitionGroup><Reference><Private>false</Private></Reference></ItemDefinitionGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/>'+$references
$launchRoot=Join-Path $destination 'launch'
$null=New-Item -ItemType Directory -Path $launchRoot
$launch=$common+'<Compile Include="'+(Xml (Join-Path $repo 'tools/backtesting/SnapshotFinancialLifecycleLaunch/*.cs'))+'"/></ItemGroup><PropertyGroup><AssemblyName>SnapshotFinancialLifecycleLaunch</AssemblyName></PropertyGroup></Project>'
[IO.File]::WriteAllText((Join-Path $launchRoot 'launch.csproj'),$launch)
& dotnet build (Join-Path $launchRoot 'launch.csproj') -o (Join-Path $launchRoot 'out') --nologo -v minimal
if($LASTEXITCODE -ne 0){throw 'Candidate lifecycle launch build failed'}
$workerRoot=Join-Path $destination 'worker'
$null=New-Item -ItemType Directory -Path $workerRoot
$worker=$common+'<Reference Include="'+(Xml (Join-Path $launchRoot 'out/SnapshotFinancialLifecycleLaunch.dll'))+'"/><Compile Include="'+(Xml (Join-Path $PSScriptRoot 'IMFinancialWorker/*.cs'))+'"/><Compile Include="'+(Xml (Join-Path $repo 'tools/backtesting/SnapshotFinancialPretradeChild/FinancialPretradePackageSealer.cs'))+'"/></ItemGroup><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>SnapshotFinancialPretradeChild</AssemblyName></PropertyGroup></Project>'
[IO.File]::WriteAllText((Join-Path $workerRoot 'worker.csproj'),$worker)
& dotnet build (Join-Path $workerRoot 'worker.csproj') -o (Join-Path $workerRoot 'out') --nologo -v minimal
if($LASTEXITCODE -ne 0){throw 'Candidate in-memory financial worker build failed'}
$sourcePaths=@((Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'IMFinancialWorker') -Filter '*.cs' -File | ForEach-Object FullName)) + @((Join-Path $repo 'tools/backtesting/SnapshotFinancialLifecycleLaunch/FinancialLifecycleLaunch.cs'),$PSCommandPath)
$receipt=[ordered]@{Schema='IFM.InMemoryCSharp.FinancialWorkerBuild.v1';DevelopmentStarted=$false;FinancialExecutionStarted=$false;Sources=@($sourcePaths|ForEach-Object {Get-FileHash -LiteralPath $_ -Algorithm SHA256|Select-Object Path,Hash});Dependencies=@($overlays|ForEach-Object {Get-FileHash -LiteralPath $_ -Algorithm SHA256|Select-Object Path,Hash});LaunchAssembly=(Join-Path $launchRoot 'out/SnapshotFinancialLifecycleLaunch.dll');WorkerAssembly=(Join-Path $workerRoot 'out/SnapshotFinancialPretradeChild.dll')}
$receipt|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $destination 'build-receipt.json') -Encoding utf8
