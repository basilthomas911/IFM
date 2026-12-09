[CmdletBinding()]
param([switch]$PackageOnly,[switch]$ValidateOnly)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$repositoryRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$ownership=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'TomasAI/IFM/StackOwnership'
if(-not $PackageOnly -and -not $ValidateOnly){
    $package=Join-Path $ownership 'Launcher'
    & dotnet publish (Join-Path $repositoryRoot 'TomasAI.IFM.Application.Backtesting.Launcher/TomasAI.IFM.Application.Backtesting.Launcher.csproj') -c Debug --no-self-contained -o $package --artifacts-path (Join-Path $ownership 'launcher-build') -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if($LASTEXITCODE -ne 0){throw 'Shared development preparation launcher build failed.'}
    $private=Join-Path $ownership 'development-debug-private';New-Item -ItemType Directory -Force -Path $private|Out-Null
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls $private /inheritance:r /grant:r "*$($sid):(OI)(CI)F" /grant:r '*S-1-5-18:(OI)(CI)F'|Out-Null
    if($LASTEXITCODE -ne 0){throw 'Cannot restrict the Development handoff directory.'}
    $environmentFile=Join-Path $private 'handoff.env';$debugExecutable=Join-Path $repositoryRoot '.artifacts/rust-marketdata-development/Manager/IFMServerManager.exe'
    $previousParent=$env:IFM_STACK_PREPARATION_PARENT_PID
    try{
        $env:IFM_STACK_PREPARATION_PARENT_PID=[string]$PID
        $started=[DateTime]::UtcNow
        $helper=Start-Process -FilePath (Join-Path $package 'TomasAI.IFM.Application.Backtesting.Launcher.exe') -ArgumentList @('--prepare-development',('"'+$repositoryRoot+'"'),('"'+$debugExecutable+'"'),('"'+$environmentFile+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $private 'prepare.log') -RedirectStandardError (Join-Path $private 'prepare-error.log')
    }finally{$env:IFM_STACK_PREPARATION_PARENT_PID=$previousParent}
    $ready=$environmentFile+'.ready.json'
    while(-not $helper.HasExited){
        if((Test-Path -LiteralPath $ready)-and(Get-Item -LiteralPath $ready).LastWriteTimeUtc -ge $started){
            $receipt=Get-Content -LiteralPath $ready -Raw|ConvertFrom-Json
            if($receipt.Parent.ProcessId -eq $helper.Id){Write-Output 'Development prepared with retained ownership for debugger handoff.';return}
        }
        Start-Sleep -Milliseconds 200;$helper.Refresh()
    }
    throw 'Development preparation failed; inspect its retained prepare-error.log. No Backtesting process was stopped.'
}
$tasks=(Get-Content -LiteralPath (Join-Path $repositoryRoot '.vscode/tasks.json') -Raw|ConvertFrom-Json).tasks
$labels=@('IFM: Build Rust Market Data Host (Debug)','IFM: Build API Server (Debug)','IFM Standalone Rust UI: Build','IFM: Build Server Manager (Debug)','IFM: Build Scheduler Host (Debug)','IFM: Configure Rust MarketData Development Manager')
foreach($label in $labels){
    $task=@($tasks|Where-Object label -eq $label)
    if($task.Count -ne 1 -or $task[0].type -ne 'process'){throw "Original Development build task '$label' is unavailable or ambiguous."}
    $arguments=@($task[0].args|ForEach-Object {([string]$_).Replace('${workspaceFolder}',$repositoryRoot)})
    if(@($arguments|Where-Object {$_ -match '\$\{'}).Count -gt 0){throw "Development build task '$label' has an unresolved variable."}
    if($ValidateOnly){continue}
    Push-Location $repositoryRoot
    try{& ([string]$task[0].command) @arguments;if($LASTEXITCODE -ne 0){throw "Development build task '$label' failed."}}finally{Pop-Location}
}
if($ValidateOnly){Write-Output 'Original Development build recipe validated without stopping processes or building.'}
else{Write-Output 'Original Development native/API/eGui/Manager/Scheduler build tasks completed under exclusive ownership.'}
