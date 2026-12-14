$reader=Join-Path $PSScriptRoot '../Read-IFMDevelopmentStorageOwners.ps1'
Describe 'Development storage owner handoff' {
    BeforeEach {
        $root=Join-Path $TestDrive 'workspace'
        New-Item -ItemType Directory -Path $root -Force | Out-Null
        $file=Join-Path $TestDrive 'owners.json'
        $paths=@{}
        foreach($key in @('Actors:RealtimeMailboxes:Directory','RawFuturesStorage:Directory','TradeBroker:Emulator:LedgerPath',
            'ResidentActorPilots:FuturesItiJournalDirectory','MarketData:FuturesEodHistorySpoolPath')) { $paths[$key]=Join-Path $root ('original/'+$key.Replace(':','-')) }
        foreach($name in @('FuturesOptionRouting','FuturesRouting','DailyFuturesExit','WorkflowInitialization','WorkflowComposition',
            'WorkflowMarketCondition','WorkflowReservation','WorkflowCompositionFunction','WorkflowSelectionFunction',
            'WorkflowAssessmentFunction','WorkflowRegimeFunction','WorkflowPublication','TradeSessionBar','ItiIngress','TdiResult','IronCondorPosition')) {
            $paths['AppSettings:'+ $name +'Recovery:Directory']=Join-Path $root ('original/'+$name)
        }
        $record=@{Version=1;RepositoryRoot=$root;ContentRootDirectory=$root;OwnerPaths=$paths}
    }
    It 'does not invent a registry for a fresh checkout' {
        & $reader -RepositoryRoot $root -OwnerFile (Join-Path $TestDrive 'absent.json') | Should BeNullOrEmpty
    }
    It 'preserves every original owner instead of deriving new framework-directory paths' {
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        $result=& $reader -RepositoryRoot $root -OwnerFile $file
        $result.OwnerPaths.Count | Should Be 21
        $result.OwnerPaths['TradeBroker:Emulator:LedgerPath'] | Should Be $paths['TradeBroker:Emulator:LedgerPath']
        $result.ContentRootDirectory | Should Be $root
    }
    It 'rejects foreign repository ownership' {
        $record.RepositoryRoot=Join-Path $TestDrive 'other'
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        { & $reader -RepositoryRoot $root -OwnerFile $file } | Should Throw
    }
    It 'rejects trading-policy injection' {
        $record.OwnerPaths['TradeBroker:Environment']='C:\Live'
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        { & $reader -RepositoryRoot $root -OwnerFile $file } | Should Throw
    }
    It 'rejects relative owners' {
        $record.OwnerPaths['TradeBroker:Emulator:LedgerPath']='data/ledger.json'
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        { & $reader -RepositoryRoot $root -OwnerFile $file } | Should Throw
    }
    It 'rejects incomplete ownership' {
        $record.OwnerPaths.Remove('TradeBroker:Emulator:LedgerPath')
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        { & $reader -RepositoryRoot $root -OwnerFile $file } | Should Throw
    }
    It 'rejects relative content roots' {
        $record.ContentRootDirectory='.'
        $record | ConvertTo-Json -Depth 5 | Set-Content $file
        { & $reader -RepositoryRoot $root -OwnerFile $file } | Should Throw
    }
}
