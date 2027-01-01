[CmdletBinding()]
param(
    [ValidateSet("Debug")]
    [string] $Configuration = "Debug",
    [switch] $NoBuild,
    [switch] $PrepareOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$getProcessScript = Join-Path $PSScriptRoot "Get-IFMDevelopmentProcess.ps1"
$stopScript = Join-Path $PSScriptRoot "Stop-IFMDevelopment.ps1"

$existing = @(& $getProcessScript -RepositoryRoot $repositoryRoot)
if ($existing.Count -gt 0) {
    if ($PrepareOnly) { throw 'Stop Development before preparing packages; preparation-only mode does not stop running applications.' }
    & $stopScript -VerifyStopped
}

if (-not $NoBuild) {
    & (Join-Path $repositoryRoot 'TomasAI.IFM.Application.MarketData.Rust/scripts/Build-NativeHost.ps1') -Configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Rust Market Data Host publish failed.' }
    $projects = @(
        "TomasAI.IFM.Application.Api.Server\TomasAI.IFM.Application.Api.Server.csproj",
        "TomasAI.IFM.UI.Net\TomasAI.IFM.UI.Net.csproj",
        "TomasAI.IFM.Application.ServerManager\TomasAI.IFM.Application.ServerManager.csproj"
    )
    foreach ($project in $projects) {
        & dotnet build (Join-Path $repositoryRoot $project) --configuration $Configuration -m:1 --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed for '$project'."
        }
    }
}

if (-not $NoBuild) {
    & dotnet publish (Join-Path $repositoryRoot "TomasAI.IFM.Application.ServerManager.SchedulerHost/TomasAI.IFM.Application.ServerManager.SchedulerHost.csproj") -m:1 -c Debug --no-self-contained -o (Join-Path $repositoryRoot ".artifacts/scheduled-tasks/development/Host") --nologo
    if ($LASTEXITCODE -ne 0) { throw "Scheduler Host publish failed." }
}

$managerPath = Join-Path $repositoryRoot `
    "TomasAI.IFM.Application.ServerManager\bin\Debug\net11.0-windows7.0\IFMServerManager.exe"
if (-not (Test-Path -LiteralPath $managerPath)) {
    throw "Development Server Manager was not found at '$managerPath'. Build without -NoBuild first."
}

$rustHostDirectory = Join-Path $repositoryRoot ".artifacts/rust-marketdata-package/$Configuration"
foreach ($artifact in @('TomasAI.IFM.Application.MarketData.Host.exe', 'ifm_market_data_native.dll', 'native-package.json')) {
    if (-not (Test-Path -LiteralPath (Join-Path $rustHostDirectory $artifact) -PathType Leaf)) {
        throw "Rust Market Data Host artifact '$artifact' is missing from '$rustHostDirectory'. Build without -NoBuild first."
    }
}

# The ordinary entry point must honor the same source-selected file ownership
# even when the financial owner registry preserves an older API content root.
$rawStore=$null
foreach($name in @('appsettings.json','appsettings.Development.json')) {
    $sourceSettings=Join-Path $repositoryRoot ('TomasAI.IFM.Application.Api.Server/'+$name)
    if(Test-Path -LiteralPath $sourceSettings -PathType Leaf) {
        $source=Get-Content -LiteralPath $sourceSettings -Raw | ConvertFrom-Json
        if($source.PSObject.Properties['Storage'] -and $source.Storage.PSObject.Properties['RawStore']) {$rawStore=[string]$source.Storage.RawStore}
    }
}
if($rawStore -ceq 'FileArchive') {
    $fileManagerDirectory=Join-Path $repositoryRoot '.artifacts/rust-marketdata-development/FileArchiveManager'
    & (Join-Path $repositoryRoot 'TomasAI.IFM.Application.MarketData.Rust/scripts/Prepare-NativeAcceptance.ps1') `
        -ApiConfiguration $Configuration -PackageDirectory $rustHostDirectory -ManagerDirectory $fileManagerDirectory `
        -ApiDirectory (Join-Path $repositoryRoot ('TomasAI.IFM.Application.Api.Server/bin/'+$Configuration+'/net11.0')) `
        -ManagerSourceDirectory (Split-Path -Parent $managerPath)
    if($LASTEXITCODE -ne 0){throw 'FileArchive Development Manager preparation failed.'}
    $managerPath=Join-Path $fileManagerDirectory 'IFMServerManager.exe'
    if(!(Test-Path -LiteralPath $managerPath -PathType Leaf)){throw 'Prepared FileArchive Development Manager is absent.'}
}
if($PrepareOnly) {
    Write-Output ('Development packages prepared without starting applications. Manager: '+$managerPath)
    return
}

# Run the AWS cutover controller outside Server Manager's application job so it can
# stop/restart that job during an approved database recovery.
$cutoverScript = Join-Path $repositoryRoot "scripts/AwsBackup/Start-DevelopmentDatabaseCutoverWorker.ps1"
$cutoverBinary = Join-Path $repositoryRoot ".artifacts/database-recovery/windows-cutover-worker/TomasAI.IFM.Api.DatabaseBackup.Host.exe"
if ((Test-Path -LiteralPath $cutoverScript) -and (Test-Path -LiteralPath $cutoverBinary)) {
    try {
        $nativeBackupHost = docker inspect --format '{{.State.Running}}' ifm-database-backup-development-database-backup-host-1 2>$null
        if ($LASTEXITCODE -eq 0 -and $nativeBackupHost -eq 'true') {
            & powershell.exe -NoProfile -File $cutoverScript -NoBuild
            if ($LASTEXITCODE -ne 0) { Write-Warning 'AWS database cutover controller is unavailable; inspect its persistent logs before restoring.' }
        }
    } catch { Write-Warning 'AWS database cutover controller is unavailable; inspect its persistent logs before restoring.' }
}

$priorEnvironment = [Environment]::GetEnvironmentVariable("DOTNET_ENVIRONMENT")
$priorRepositoryRoot = [Environment]::GetEnvironmentVariable("IFM_REPOSITORY_ROOT")
try {
    [Environment]::SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development")
    [Environment]::SetEnvironmentVariable("IFM_REPOSITORY_ROOT", $repositoryRoot)
    & $managerPath
}
finally {
    [Environment]::SetEnvironmentVariable("DOTNET_ENVIRONMENT", $priorEnvironment)
    [Environment]::SetEnvironmentVariable("IFM_REPOSITORY_ROOT", $priorRepositoryRoot)
}
