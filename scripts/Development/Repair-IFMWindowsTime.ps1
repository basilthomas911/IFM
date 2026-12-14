#requires -Version 5.1
#requires -RunAsAdministrator

<#
.SYNOPSIS
Corrects the Windows clock and enables regular NTP synchronization.
.DESCRIPTION
Run from an Administrator PowerShell on this standalone Development computer.
Sets Windows Time to Automatic, uses time.windows.com in NTP client mode, and
sets polling to 64 seconds. Temporarily permits an immediate clock correction;
the original correction threshold is restored even if synchronization fails.
Does not start or stop IFM, run backtests, download market data, or place orders.
.EXAMPLE
& 'C:\repos\IFM\scripts\Development\Repair-IFMWindowsTime.ps1'
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-TimeServiceCommand {
    param([Parameter(Mandatory = $true)][string[]] $Arguments)

    & "$env:SystemRoot\System32\w32tm.exe" @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Windows Time command failed (exit $LASTEXITCODE): w32tm $($Arguments -join ' ')"
    }
}

if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) {
    throw 'This script is for a standalone computer. A domain computer must use its administrator-managed time configuration.'
}

$configurationPath = 'HKLM:\SYSTEM\CurrentControlSet\Services\W32Time\Config'
$previousOffset = (Get-ItemProperty -LiteralPath $configurationPath -Name MaxAllowedPhaseOffset).MaxAllowedPhaseOffset

Write-Host 'Configuring Windows Time for automatic startup and 64-second NTP polling.'
Set-Service -Name W32Time -StartupType Automatic
Start-Service -Name W32Time
Invoke-TimeServiceCommand -Arguments @('/config', '/manualpeerlist:time.windows.com,0x8', '/syncfromflags:manual', '/update')
Set-ItemProperty -LiteralPath $configurationPath -Name MinPollInterval -Value 6
Set-ItemProperty -LiteralPath $configurationPath -Name MaxPollInterval -Value 6

try {
    Write-Host 'Requesting an immediate clock correction from a fresh NTP sample.'
    Set-ItemProperty -LiteralPath $configurationPath -Name MaxAllowedPhaseOffset -Value 0
    Restart-Service -Name W32Time
    Invoke-TimeServiceCommand -Arguments @('/resync', '/rediscover')
    Start-Sleep -Seconds 5
}
finally {
    Write-Host "Restoring the original clock-correction threshold ($previousOffset seconds)."
    Set-ItemProperty -LiteralPath $configurationPath -Name MaxAllowedPhaseOffset -Value $previousOffset
    Invoke-TimeServiceCommand -Arguments @('/config', '/update')
}

Write-Host ''
Write-Host 'Current synchronization status:'
Invoke-TimeServiceCommand -Arguments @('/query', '/status', '/verbose')
Write-Host ''
Write-Host 'Five independent offset measurements:'
Invoke-TimeServiceCommand -Arguments @('/stripchart', '/computer:time.windows.com', '/dataonly', '/samples:5', '/period:1')
Write-Host ''
Write-Host 'Check for Last Sync Error: 0, a recent successful sync, and offsets close to zero.'
Write-Host 'Share this output for verification; a successful command alone does not prove clock accuracy.'
