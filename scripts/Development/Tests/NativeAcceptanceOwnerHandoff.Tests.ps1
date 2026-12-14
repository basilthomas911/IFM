$source=Join-Path $PSScriptRoot '../../../TomasAI.IFM.Application.MarketData.Rust/scripts/Prepare-NativeAcceptance.ps1'
Describe 'Published Development overlay owner handoff' {
    It 'preserves owners when the API environment overlay is absent or null' -TestCases @(@{ExplicitNull=$false},@{ExplicitNull=$true}) {
        param($ExplicitNull)
        $root=Join-Path $TestDrive ([Guid]::NewGuid().ToString('N'))
        $script=Join-Path $root 'TomasAI.IFM.Application.MarketData.Rust/scripts/Prepare-NativeAcceptance.ps1'
        $files=@('manager/IFMServerManager.exe','api/TomasAI.IFM.Application.Api.Server.exe',
            'native/TomasAI.IFM.Application.MarketData.Host.exe',
            '.artifacts/standalone-rust-ui/app/TomasAI.IFM.UI.Rust.eGui.exe',
            'TomasAI.IFM.UI.Net/appsettings.Development.json')
        foreach($relative in $files){$file=Join-Path $root $relative;New-Item -ItemType Directory -Force (Split-Path $file)|Out-Null;Set-Content -LiteralPath $file -Value '{}' }
        New-Item -ItemType Directory -Force (Split-Path $script),(Join-Path $root 'original-content'),(Join-Path $root 'scripts/Development')|Out-Null
        Copy-Item -LiteralPath $source -Destination $script
        @'
param($RepositoryRoot)
[pscustomobject]@{ContentRootDirectory=(Join-Path $RepositoryRoot 'original-content');OwnerPaths=@{
 'TradeBroker:Emulator:LedgerPath'=(Join-Path $RepositoryRoot 'original-ledger.json')
 'RawFuturesStorage:Directory'=(Join-Path $RepositoryRoot 'original-raw')
}}
'@ | Set-Content (Join-Path $root 'scripts/Development/Read-IFMDevelopmentStorageOwners.ps1')
        $baseApi=@{Key='api';Arguments=@('--server-manager-stdin-shutdown')}
        @{ServerManager=@{Processes=@($baseApi)}}|ConvertTo-Json -Depth 10|Set-Content (Join-Path $root 'manager/appsettings.json')
        $api=@{WorkingDirectory='old-package'}
        if($ExplicitNull){$api.Arguments=$baseApi.Arguments}
        if($ExplicitNull){$api.EnvironmentVariables=$null}
        $settings=@{ServerManager=@{Processes=@($api,@{Key='market-data';WorkingDirectory='old-native'})}}
        $original=Join-Path $root 'manager/appsettings.Development.json'
        $settings|ConvertTo-Json -Depth 10|Set-Content $original
        $hash=(Get-FileHash -LiteralPath $original).Hash
        $wrapper=Join-Path $root 'prepare.ps1'
        @'
param($Root)
function Get-Process { [CmdletBinding()]param([string]$Name) @() }
& (Join-Path $Root 'TomasAI.IFM.Application.MarketData.Rust/scripts/Prepare-NativeAcceptance.ps1') -ManagerSourceDirectory (Join-Path $Root 'manager') -ManagerDirectory (Join-Path $Root 'prepared') -ApiDirectory (Join-Path $Root 'api') -PackageDirectory (Join-Path $Root 'native')
exit $LASTEXITCODE
'@ | Set-Content $wrapper
        & powershell.exe -NoProfile -File $wrapper -Root $root | Out-Null
        $LASTEXITCODE | Should Be 0
        $actual=Get-Content (Join-Path $root 'prepared/appsettings.Development.json') -Raw|ConvertFrom-Json
        $actual.ServerManager.Processes[0].EnvironmentVariables.TradeBroker__Emulator__LedgerPath | Should Be (Join-Path $root 'original-ledger.json')
        $actual.ServerManager.Processes[0].EnvironmentVariables.RawFuturesStorage__Directory | Should Be (Join-Path $root 'original-raw')
        @($actual.ServerManager.Processes[0].Arguments | Where-Object { $_ -eq '--server-manager-stdin-shutdown' }).Count | Should Be 1
        ($actual.ServerManager.Processes[0].Arguments -contains ('--contentRoot='+(Join-Path $root 'original-content'))) | Should Be $true
        (Get-FileHash -LiteralPath $original).Hash | Should Be $hash
    }
}
