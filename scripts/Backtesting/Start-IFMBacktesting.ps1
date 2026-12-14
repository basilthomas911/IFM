[CmdletBinding()]
param([string]$ConfigurationPath = $(if ($env:IFM_BACKTEST_CONFIGURATION) { $env:IFM_BACKTEST_CONFIGURATION } else { 'E:/IFM/Backtesting/launcher/host-config.json' }),[switch]$NoBuild,[switch]$Application)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if (-not $Application) {
    & (Join-Path $PSScriptRoot 'Prepare-BacktestingShell.ps1') -ConfigurationPath $ConfigurationPath -ValidateOnly
    if (-not $NoBuild) { & (Join-Path $PSScriptRoot 'Prepare-BacktestingShell.ps1') -ConfigurationPath $ConfigurationPath }
    $shellConfig = Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
    $shell = Join-Path $shellConfig.StateRoot 'launcher/Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe'
    & $shell --shell $ConfigurationPath (Get-Command dotnet.exe -ErrorAction Stop).Source
    if ($LASTEXITCODE -ne 0) { throw 'Backtesting shell failed. Retained Application runs were not reset.' }
    return
}
& (Join-Path $PSScriptRoot 'Prepare-IFMBacktesting.ps1') -ConfigurationPath $ConfigurationPath -ValidateOnly
$config=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
$repositoryRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$package=Join-Path $config.StateRoot 'launcher'
$launcher=Join-Path $package 'Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe'
if(-not $NoBuild){
    & dotnet publish (Join-Path $repositoryRoot 'TomasAI.IFM.Application.Backtesting.Launcher/TomasAI.IFM.Application.Backtesting.Launcher.csproj') -c Debug --no-self-contained -o (Join-Path $package 'Launcher') --artifacts-path (Join-Path $config.StateRoot 'package-build') -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if($LASTEXITCODE -ne 0){throw 'Backtesting launcher build failed.'}
}
if(-not (Test-Path -LiteralPath $launcher -PathType Leaf)){throw 'Prepared Backtesting launcher is missing. Prepare qualified packages before using -NoBuild.'}
$arguments=@('--start',$ConfigurationPath,(Get-Command dotnet.exe -ErrorAction Stop).Source)
if($NoBuild){$arguments+='--no-build'}
$previousParent=$env:IFM_STACK_PREPARATION_PARENT_PID
try{
    $env:IFM_STACK_PREPARATION_PARENT_PID=[string]$PID
    & $launcher @arguments
    if($LASTEXITCODE -ne 0){throw 'Backtesting launch failed; retained diagnostics identify the failure. No Development process was stopped.'}
}finally{$env:IFM_STACK_PREPARATION_PARENT_PID=$previousParent}
