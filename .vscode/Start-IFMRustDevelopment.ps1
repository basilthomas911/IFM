[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$managerDirectory = Join-Path $repositoryRoot '.artifacts/rust-marketdata-development/Manager'
$manager = Join-Path $managerDirectory 'IFMServerManager.exe'
$rust = Join-Path $repositoryRoot '.artifacts/standalone-rust-ui/app/TomasAI.IFM.UI.Rust.eGui.exe'
if (!(Test-Path -LiteralPath $manager) -or !(Test-Path -LiteralPath $rust)) {
    throw 'Build the API + Rust UI Development task before launching.'
}
$previous = @{}
foreach ($name in @('DOTNET_ENVIRONMENT', 'IFM_REPOSITORY_ROOT', 'IFM_DEVELOPMENT_UI')) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
try {
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:IFM_REPOSITORY_ROOT = $repositoryRoot
    $env:IFM_DEVELOPMENT_UI = 'eGui'
    $process = Start-Process -FilePath $manager -WorkingDirectory $managerDirectory -WindowStyle Hidden -PassThru
    Write-Host "Started Server Manager PID $($process.Id): API + live Rust UI + Scheduler."
    Write-Host 'Stop with IFM: Stop API + UI (Development).'
}
finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
}
