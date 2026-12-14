[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RepositoryRoot,
    [string]$OwnerFile = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'TomasAI/IFM/Development/storage-owners.json')
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if (!(Test-Path -LiteralPath $OwnerFile -PathType Leaf)) { return }
$record=Get-Content -LiteralPath $OwnerFile -Raw | ConvertFrom-Json
if ($record.Version -ne 1 -or [IO.Path]::GetFullPath($record.RepositoryRoot) -ne [IO.Path]::GetFullPath($RepositoryRoot)) {
    throw 'Development storage ownership belongs to another repository or schema version.'
}
$keys=@('Actors:RealtimeMailboxes:Directory','RawFuturesStorage:Directory','TradeBroker:Emulator:LedgerPath',
    'ResidentActorPilots:FuturesItiJournalDirectory','MarketData:FuturesEodHistorySpoolPath')
$names=@('FuturesOptionRouting','FuturesRouting','DailyFuturesExit','WorkflowInitialization','WorkflowComposition',
    'WorkflowMarketCondition','WorkflowReservation','WorkflowCompositionFunction','WorkflowSelectionFunction',
    'WorkflowAssessmentFunction','WorkflowRegimeFunction','WorkflowPublication','TradeSessionBar','ItiIngress','TdiResult','IronCondorPosition')
$keys+=@($names | ForEach-Object { 'AppSettings:'+$_+'Recovery:Directory' })
$owners=@{}
foreach ($property in $record.OwnerPaths.PSObject.Properties) {
    if ($property.Name -cnotin $keys -or $property.Value -isnot [string] -or
        $property.Value -notmatch '^[A-Za-z]:[\\/]' -or $property.Value -match '[\x00-\x1f]') {
        throw 'Development storage ownership contains an unexpected key or non-absolute local path.'
    }
    $owners.Add($property.Name,[IO.Path]::GetFullPath($property.Value))
}
if ($owners.Count -ne $keys.Count) { throw 'Development storage ownership must identify every persistent owner.' }
if ($record.ContentRootDirectory -isnot [string] -or $record.ContentRootDirectory -notmatch '^[A-Za-z]:[\\/]' -or
    $record.ContentRootDirectory -match '[\x00-\x1f]') { throw 'Preserved Development content root must be an absolute local path.' }
$contentRoot=[IO.Path]::GetFullPath($record.ContentRootDirectory)
if (!(Test-Path -LiteralPath $contentRoot -PathType Container)) { throw 'Preserved Development content root is absent.' }
[pscustomobject]@{ OwnerPaths=$owners; ContentRootDirectory=$contentRoot }
