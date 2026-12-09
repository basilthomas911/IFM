[CmdletBinding()]
param([string]$ConfigurationPath = $(if ($env:IFM_BACKTEST_CONFIGURATION) { $env:IFM_BACKTEST_CONFIGURATION } else { 'E:/IFM/Backtesting/launcher/host-config.json' }),[ValidateRange(5,600)][int]$TimeoutSeconds=120)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$config=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
$discoveryPath=Join-Path $config.StateRoot 'control/host.json'
if(-not(Test-Path -LiteralPath $discoveryPath)){Write-Output 'No Backtesting control host discovery exists.';return}
$discovery=Get-Content -LiteralPath $discoveryPath -Raw | ConvertFrom-Json
if($discovery.Version -ne 1 -or $discovery.Mode -ne 'Backtesting' -or $discovery.BaseUrl -ne ('http://127.0.0.1:'+$config.Port) -or $discovery.ControlTokenPath -ne $config.ControlTokenPath){throw 'Backtesting host discovery does not match its exact launch configuration.'}
$controller=Get-Process -Id $discovery.Controller.ProcessId -ErrorAction SilentlyContinue
if($null -eq $controller){Write-Output 'Backtesting controller is stopped. Retained receipts were preserved.';return}
if($controller.StartTime.ToUniversalTime().Ticks -ne $discovery.Controller.StartedUtcTicks -or $controller.Path -ne $discovery.Controller.ExecutablePath){throw 'Backtesting controller process identity changed. No process was stopped.'}
$token=([IO.File]::ReadAllText($config.ControlTokenPath)).Trim()
Invoke-RestMethod -Uri ($discovery.BaseUrl+'/api/backtesting/host/stop') -Method Post -Headers @{Authorization='Bearer '+$token} -TimeoutSec 10 | Out-Null
$deadline=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while(-not $controller.HasExited -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 200;$controller.Refresh()}
if(-not $controller.HasExited){throw 'Backtesting control host has not proved writer shutdown. Ownership was not cleared and no process was killed.'}
Write-Output 'Backtesting controller exited after coordinated writer shutdown. History and receipts were preserved.'
