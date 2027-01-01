param([switch]$Start,[string]$PackageDirectory,[string]$NatsUrl,
    [ValidateSet('Debug','Release')][string]$ApiConfiguration='Release',
    [string]$ManagerDirectory,
    [string]$ApiDirectory,
    [string]$ApiContentRootDirectory,
    [string]$ManagerSourceDirectory,
    [ValidateSet('EsOnly.v1','DailyFutures.v1','FullTrading.v1')][string]$TradingWorkloadProfile)
$ErrorActionPreference='Stop'
$implementation=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$repository=(Resolve-Path (Join-Path $implementation '..')).Path
$managerSource=if($ManagerSourceDirectory){[IO.Path]::GetFullPath($ManagerSourceDirectory)}else{Join-Path $repository 'TomasAI.IFM.Application.ServerManager/bin/Debug/net11.0-windows7.0'}
$package=if($PackageDirectory){[IO.Path]::GetFullPath($PackageDirectory)}else{Join-Path $repository '.artifacts/rust-marketdata-package/Release'}
$api=if($ApiDirectory){[IO.Path]::GetFullPath($ApiDirectory)}else{Join-Path $repository ('TomasAI.IFM.Application.Api.Server/bin/'+$ApiConfiguration+'/net11.0')}
$destination=if($ManagerDirectory){[IO.Path]::GetFullPath($ManagerDirectory)}else{Join-Path $repository '.artifacts/rust-marketdata-acceptance/Manager'}
$nativeLibrary=Join-Path $package 'ifm_market_data_native.dll'
$profile=Join-Path $repository 'TomasAI.IFM.UI.Net/appsettings.Development.json'
# The preserved API content root can contain old settings. Derive the selected
# workload from current source, then pin it explicitly on both child processes.
# Normal source builds remain the default; this does not select a frozen package.
if (!$TradingWorkloadProfile) {
    $TradingWorkloadProfile='FullTrading.v1'
    foreach($name in @('appsettings.json','appsettings.Development.json')) {
        $sourceSettings=Join-Path $repository ('TomasAI.IFM.Application.Api.Server/'+$name)
        if(Test-Path -LiteralPath $sourceSettings -PathType Leaf) {
            $source=Get-Content -LiteralPath $sourceSettings -Raw | ConvertFrom-Json
            if($source.PSObject.Properties['TradingWorkload'] -and $source.TradingWorkload.PSObject.Properties['Profile']) {
                $TradingWorkloadProfile=[string]$source.TradingWorkload.Profile
            }
        }
    }
}
if($TradingWorkloadProfile -cnotin @('EsOnly.v1','DailyFutures.v1','FullTrading.v1')) {
    throw 'Current source selects an unsupported trading workload.'
}
$rawStore=$null;$archiveConfiguration=$null
foreach($name in @('appsettings.json','appsettings.Development.json')) {
    $sourceSettings=Join-Path $repository ('TomasAI.IFM.Application.Api.Server/'+$name)
    if(!(Test-Path -LiteralPath $sourceSettings -PathType Leaf)){continue}
    $source=Get-Content -LiteralPath $sourceSettings -Raw | ConvertFrom-Json
    if($source.PSObject.Properties['Storage']) {
        if($source.Storage.PSObject.Properties['RawStore']){$rawStore=[string]$source.Storage.RawStore}
        if($source.Storage.PSObject.Properties['FileArchive']) {
            if($source.Storage.FileArchive.PSObject.Properties['ConfigurationPath']) {
                $archiveConfiguration=[string]$source.Storage.FileArchive.ConfigurationPath
            } else {$archiveConfiguration=$sourceSettings}
        }
    }
}
if($rawStore -and $rawStore -cnotin @('FileArchive','Scylla')){throw 'Current source selects an unsupported raw store.'}
if($rawStore -ceq 'FileArchive') {
    if($TradingWorkloadProfile -cne 'EsOnly.v1' -or !$archiveConfiguration -or ![IO.Path]::IsPathRooted($archiveConfiguration) -or
        !(Test-Path -LiteralPath $archiveConfiguration -PathType Leaf)) {
        throw 'FileArchive Development requires EsOnly.v1 and its qualified absolute archive configuration document.'
    }
}
foreach($file in @((Join-Path $managerSource 'IFMServerManager.exe'),(Join-Path $package 'TomasAI.IFM.Application.MarketData.Host.exe'),$nativeLibrary,(Join-Path $api 'TomasAI.IFM.Application.Api.Server.exe'),$profile,(Join-Path $repository '.artifacts/standalone-rust-ui/app/TomasAI.IFM.UI.Rust.eGui.exe'))){if(!(Test-Path -LiteralPath $file)){throw ('Required acceptance artifact is absent: '+$file)}}
# Never replace a running Manager or overwrite the current application's package.
# This command prepares an independent Manager package/configuration only.
if(Get-Process -Name IFMServerManager -ErrorAction SilentlyContinue){throw 'Stop the existing Server Manager before preparing this separate acceptance session.'}
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Get-ChildItem -LiteralPath $managerSource | Copy-Item -Destination $destination -Recurse -Force
$configuration=Join-Path $destination 'appsettings.Development.json'
$settings=Get-Content -LiteralPath $configuration -Raw | ConvertFrom-Json
$market=@($settings.ServerManager.Processes | Where-Object { $_.PSObject.Properties['Key'] -and $_.Key -ceq 'market-data' })
if($market.Count -ne 1){throw 'Expected exactly one managed market-data process.'}
foreach($child in @($settings.ServerManager.Processes[0],$market[0])) {
    # Published Development JSON is an overlay and may omit these base fields.
    # Check the property descriptor first: strict mode rejects direct absent-property reads.
    if(!$child.PSObject.Properties['EnvironmentVariables'] -or $null -eq $child.EnvironmentVariables) {
        $child | Add-Member -NotePropertyName EnvironmentVariables -NotePropertyValue ([pscustomobject]@{}) -Force
    }
}
$owners=& (Join-Path $repository 'scripts/Development/Read-IFMDevelopmentStorageOwners.ps1') -RepositoryRoot $repository
if($owners){
    # The Development JSON is an overlay: the API environment normally comes
    # from appsettings.json and may be absent/null in this published overlay.
    foreach($owner in $owners.OwnerPaths.GetEnumerator()){
        $key=$owner.Key.Replace(':','__')
        $settings.ServerManager.Processes[0].EnvironmentVariables | Add-Member -NotePropertyName $key -NotePropertyValue $owner.Value -Force
    }
    if(!$ApiContentRootDirectory){$ApiContentRootDirectory=$owners.ContentRootDirectory}
}
$settings.ServerManager.Processes[0].WorkingDirectory=$api
if($ApiDirectory -or $ApiContentRootDirectory){
    # Binary staging must not move configuration, indicator history, or other
    # existing ContentRoot-relative owners into the immutable runtime package.
    $contentRoot=if($ApiContentRootDirectory){[IO.Path]::GetFullPath($ApiContentRootDirectory)}else{Join-Path $repository ('TomasAI.IFM.Application.Api.Server/bin/'+$ApiConfiguration+'/net11.0')}
    if(!(Test-Path -LiteralPath $contentRoot -PathType Container)){throw 'Existing API content root is absent.'}
    # .NET overlays arrays by index. Materialize inherited arguments before
    # adding contentRoot so it cannot replace the stdin shutdown switch.
    $baseSettings=Get-Content -LiteralPath (Join-Path $destination 'appsettings.json') -Raw | ConvertFrom-Json
    $baseArgs=$baseSettings.ServerManager.Processes[0].Arguments
    $overlayArgs=@()
    if($settings.ServerManager.Processes[0].PSObject.Properties['Arguments']){$overlayArgs=@($settings.ServerManager.Processes[0].Arguments)}
    $effectiveArgs=for($i=0; $i -lt [Math]::Max($baseArgs.Count,$overlayArgs.Count); $i++){
        if($i -lt $overlayArgs.Count){$overlayArgs[$i]}else{$baseArgs[$i]}
    }
    # Keep the valued option ahead of standalone switches for the CLI parser.
    $arguments=@('--contentRoot='+$contentRoot)+@($effectiveArgs | Where-Object { $_ -and $_ -notlike '--contentRoot=*' })
    $settings.ServerManager.Processes[0] | Add-Member -NotePropertyName Arguments -NotePropertyValue $arguments -Force
}
$market[0].WorkingDirectory=$package
foreach($child in @($settings.ServerManager.Processes[0],$market[0])) {
    $child.EnvironmentVariables | Add-Member -NotePropertyName 'TradingWorkload__Profile' -NotePropertyValue $TradingWorkloadProfile -Force
    # CLI takes precedence over settings in the preserved content root and any
    # inherited stale process environment. Keep every other existing argument.
    $childArguments=if($child.PSObject.Properties['Arguments']){@($child.Arguments)}else{@('--server-manager-stdin-shutdown')}
    $pinnedArguments=@('--TradingWorkload:Profile='+$TradingWorkloadProfile)+
        @($childArguments | Where-Object { $_ -notlike '--TradingWorkload:Profile=*' })
    $child | Add-Member -NotePropertyName Arguments -NotePropertyValue $pinnedArguments -Force
}
# Pin source-selected raw ownership just like the workload; preserved API roots
# retain all financial/owner files, but cannot silently restore old Scylla settings.
if($rawStore) {
    foreach($child in @($settings.ServerManager.Processes[0],$market[0])) {
        $child.EnvironmentVariables | Add-Member -NotePropertyName 'Storage__RawStore' -NotePropertyValue $rawStore -Force
        $arguments=@('--Storage:RawStore='+$rawStore)+@($child.Arguments | Where-Object {$_ -notlike '--Storage:RawStore=*' -and $_ -notlike '--Storage:FileArchive:ConfigurationPath=*' -and $_ -notlike '--Storage:FileArchive:NativeLibraryPath=*'})
        if($rawStore -ceq 'FileArchive') {
            $child.EnvironmentVariables | Add-Member -NotePropertyName 'Storage__FileArchive__ConfigurationPath' -NotePropertyValue $archiveConfiguration -Force
            $child.EnvironmentVariables | Add-Member -NotePropertyName 'Storage__FileArchive__NativeLibraryPath' -NotePropertyValue $nativeLibrary -Force
            $arguments=@(('--Storage:FileArchive:ConfigurationPath='+$archiveConfiguration),('--Storage:FileArchive:NativeLibraryPath='+$nativeLibrary))+$arguments
        }
        $child | Add-Member -NotePropertyName Arguments -NotePropertyValue $arguments -Force
    }
}
# Use this package's qualified FFI library even when an old process/user
# environment still points at another native binary.
$market[0].EnvironmentVariables | Add-Member -NotePropertyName 'MarketDataHost__Rust__LibraryPath' -NotePropertyValue $nativeLibrary -Force
$libraryArguments=@('--MarketDataHost:Rust:LibraryPath='+$nativeLibrary)+
    @($market[0].Arguments | Where-Object { $_ -notlike '--MarketDataHost:Rust:LibraryPath=*' })
$market[0] | Add-Member -NotePropertyName Arguments -NotePropertyValue $libraryArguments -Force
if($owners) {
    $rawDirectory=[string]$owners.OwnerPaths['RawFuturesStorage:Directory']
    if([string]::IsNullOrWhiteSpace($rawDirectory)) { throw 'Preserved raw-futures storage owner is missing.' }
    $market[0].EnvironmentVariables | Add-Member -NotePropertyName 'RawFuturesStorage__Directory' -NotePropertyValue $rawDirectory -Force
}
# An explicit test endpoint applies to native publication and passive fact ports
# together. Do not edit the normal launch configuration or Windows networking.
if($NatsUrl){
    if($NatsUrl -notmatch '^nats://[^\s]+$'){throw 'Expected an explicit nats:// acceptance endpoint.'}
    $market[0].Arguments=@($market[0].Arguments | Where-Object {$_ -notlike '--MarketDataHost:NatsUrl=*'})+@('--MarketDataHost:NatsUrl='+$NatsUrl)
}
$settings | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $configuration -Encoding UTF8
Write-Host ('Prepared native Manager: '+$destination)
Write-Host ('Selected trading workload: '+$TradingWorkloadProfile+' (API and native Host explicitly pinned).')
if($rawStore){Write-Host ('Selected raw store: '+$rawStore+' (API and native Host explicitly pinned).')}
Write-Host 'Prepared Manager retains the existing financial and storage owner paths.'
if(!$Start){Write-Host 'Run this script with -Start to launch the prepared API/native Host/eGui session.';exit 0}
$active=Get-Process -ErrorAction SilentlyContinue | Where-Object ProcessName -in @('TomasAI.IFM.Application.Api.Server','TomasAI.IFM.Application.MarketData.Host','TomasAI.IFM.UI.Rust.eGui','ifm-ui-rust')
if($active){throw 'An IFM API/Host/UI is already running; this acceptance launcher does not stop or take over existing processes.'}
$saved=@{}
try{
    foreach($entry in @{DOTNET_ENVIRONMENT='Development';IFM_REPOSITORY_ROOT=$repository;IFM_DEVELOPMENT_UI='eGui';IFM_UI_CONFIG_PATH=$profile}.GetEnumerator()){
        $saved[$entry.Key]=[Environment]::GetEnvironmentVariable($entry.Key)
        [Environment]::SetEnvironmentVariable($entry.Key,$entry.Value)
    }
    $process=Start-Process -FilePath (Join-Path $destination 'IFMServerManager.exe') -WorkingDirectory $destination -WindowStyle Hidden -PassThru
    Write-Host ('Opt-in acceptance Manager started; PID '+$process.Id)
}finally{foreach($entry in $saved.GetEnumerator()){[Environment]::SetEnvironmentVariable($entry.Key,$entry.Value)}}
