[CmdletBinding()]
param([string]$ConfigurationPath = $(if ($env:IFM_BACKTEST_CONFIGURATION) { $env:IFM_BACKTEST_CONFIGURATION } else { 'E:/IFM/Backtesting/launcher/host-config.json' }), [switch]$ValidateOnly, [switch]$RefreshResearch)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (-not [IO.Path]::IsPathRooted($ConfigurationPath)) { throw 'An absolute shell configuration is required.' }
$config = Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
if ($config.Version -ne 1 -or [IO.Path]::GetFullPath($config.Workspace).TrimEnd('\','/') -ne $repositoryRoot.TrimEnd('\','/')) { throw 'Shell configuration belongs to another workspace or version.' }
foreach ($field in @('StateRoot','UiExecutablePath')) { if (-not [IO.Path]::IsPathRooted([string]$config.$field)) { throw "Shell $field must be absolute." } }
$state = [IO.Path]::GetFullPath($config.StateRoot)
if ($state.TrimEnd('\','/') -eq $repositoryRoot.TrimEnd('\','/') -or $state.StartsWith($repositoryRoot.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Shell state must remain outside the repository.' }
foreach ($field in @('ResearchRunnerExecutablePath','ResearchConfigurationPath')) {
    if ($config.PSObject.Properties[$field] -and -not [IO.Path]::IsPathRooted([string]$config.$field)) { throw "Shell $field must be absolute." }
}
if ($ValidateOnly) { Write-Output 'Lightweight shell validated; Application credentials and infrastructure were not read.'; return }
$package = Join-Path $state 'launcher'
$launcherProject = Join-Path $repositoryRoot 'TomasAI.IFM.Application.Backtesting.Launcher/TomasAI.IFM.Application.Backtesting.Launcher.csproj'
& dotnet publish $launcherProject -c Debug --no-self-contained -o (Join-Path $package 'Launcher') --artifacts-path (Join-Path $state 'shell-build') -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
if ($LASTEXITCODE -ne 0) { throw 'Lightweight shell launcher build failed.' }
$researchExecutable = Join-Path $package 'Research/release/TomasAI.IFM.Application.Backtesting.Research.Runner.exe'
if ($config.PSObject.Properties['ResearchRunnerExecutablePath']) { $researchExecutable = [string]$config.ResearchRunnerExecutablePath }
if (-not [IO.Path]::IsPathRooted($researchExecutable)) { throw 'Research runner executable must be absolute.' }
# Reuse an explicitly prepared runner. Refresh is an explicit package operation, never per-run work.
if ($RefreshResearch -or -not (Test-Path -LiteralPath $researchExecutable -PathType Leaf)) {
    $researchProject = Join-Path $repositoryRoot 'TomasAI.IFM.Application.Backtesting.Research.Runner/TomasAI.IFM.Application.Backtesting.Research.Runner.csproj'
    & dotnet publish $researchProject -c Release --no-self-contained -o (Split-Path -Parent $researchExecutable) --artifacts-path (Join-Path $state 'shell-build') -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Release Research runner build failed.' }
}
$previousTarget = $env:CARGO_TARGET_DIR
try {
    $env:CARGO_TARGET_DIR = Join-Path $state 'ui-build'
    & cargo build --manifest-path (Join-Path $repositoryRoot 'TomasAI.IFM.UI.Rust.eGui/Cargo.toml') --locked --offline -j 1
    if ($LASTEXITCODE -ne 0) { throw 'Backtesting shell UI build failed.' }
    $destination = Split-Path -Parent $config.UiExecutablePath
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'debug/ifm-ui-egui.exe') -Destination $config.UiExecutablePath
    Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'debug/ifm_ui_egui.pdb') -Destination (Join-Path $destination 'ifm_ui_egui.pdb')
} finally { $env:CARGO_TARGET_DIR = $previousTarget }
