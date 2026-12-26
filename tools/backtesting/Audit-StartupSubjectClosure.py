"""Offline evidence construction for sixteen direct startup invocations. Never approves trust or changes financial state."""
import collections,decimal,hashlib,json,pathlib,re,uuid
ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.artifacts/w04/closure/startup-subjects-v1'
PRIVATE=ROOT/'.artifacts/w04/private/startup-pg18-audit-v1'
def read(path):return json.loads(pathlib.Path(path).read_text(encoding='utf-8-sig'))
def sha(path):
    h=hashlib.sha256()
    with pathlib.Path(path).open('rb') as stream:
        while block:=stream.read(1024*1024):h.update(block)
    return h.hexdigest()
def pin(path):
    path=pathlib.Path(path).resolve();return dict(Path=str(path),Bytes=path.stat().st_size,Sha256=sha(path))
def fingerprint(input):
    capital=format(decimal.Decimal(str(input['InitialCapitalUsd'])).normalize(),'f')
    return hashlib.sha256('\n'.join(['IFM.Backtesting.Input.v1','ES','Daily','Emulator','1',input['StartDate'],input['EndDateInclusive'],capital,input['SourceManifestSha256'],input['StrategyPresetSha256']]).encode()).hexdigest()
def financial_facts(original,checkpoint):
    tables={(t['schema'],t['table']):t for t in original['tables']}
    if any(t['rowCount']!=len(t['rows']) for t in tables.values()):raise ValueError('Original rows were bounded/truncated; cannot qualify closure')
    def rows(name,schema='portfolio_financial'):return tables.get((schema,name),{}).get('rows',[])
    trades={name:len(rows(name,'trade')) for name in ('trade_order','order_execution','order_execution_fill','trade_fill','established_trade','trade_position','trade_position_state','strategy_position_current','open_position_route')}
    if not original['noHeapTables'] and any(('trade',name) not in tables for name in trades):raise ValueError('Missing owning trade root coverage')
    grants=[row for row in rows('financial_encumbrance') if row['status'] not in ('Cancelled','Settled','Released','Completed')]
    held=[row for row in rows('capacity_usage') if any(decimal.Decimal(str(row[key]))!=0 for key in ('held','working','position'))]
    command_roots=rows('command_log_roots','public')
    material=[row for row in command_roots if re.search('Financial|Ledger|Capacity|StandingGrant|Order|Fill|Broker|TradePosition',row['actorname']+'.'+row['commandname'],re.I)]
    uncommitted=[row for row in material if row['committedEventCount']==0]
    outbox=rows('event_projector_outbox','public');undelivered=[row for row in outbox if row['status']!='Published']
    intents=rows('stage4_intent_outbox','market_data_service');undelivered_intents=[row for row in intents if row['delivered_at_utc'] is None]
    journals=rows('ledger_journal');entries=rows('ledger_entry');transactions=rows('ledger_transaction');balances=rows('ledger_account_balance')
    debits=sum(decimal.Decimal(str(row['debit'])) for row in entries);credits=sum(decimal.Decimal(str(row['credit'])) for row in entries)
    cash_ids={row['account_id'] for row in rows('ledger_account') if row['category']=='Cash'}
    cash=sum(decimal.Decimal(str(row['balance'])) for row in balances if row['account_id'] in cash_ids)
    recon=rows('ledger_reconciliation');matched=bool(recon) and all(row['status']=='Matched' and row['differences']==[] for row in recon)
    broker_pending=(checkpoint or {}).get('PendingReplayOperations') or []
    broker_orders=(checkpoint or {}).get('Orders') or [];broker_positions=(checkpoint or {}).get('Positions') or []
    no_exposure=not any(trades.values()) and not broker_orders and not any(row['SignedQuantity'] for row in broker_positions)
    no_pending=not(grants or held or broker_pending or uncommitted or undelivered or undelivered_intents)
    no_material=not journals and not entries and not transactions and not balances and not material and not rows('financial_authority') and no_exposure
    return dict(TradeRootCounts=trades,FinancialJournalCount=len(journals),FinancialEntryCount=len(entries),FinancialTransactionCount=len(transactions),
        TotalDebitsUsd=str(debits),TotalCreditsUsd=str(credits),LedgerCashUsd=str(cash),FundingReconciliationMatched=matched,
        FinancialRevisions=[r['financial_revision'] for r in rows('financial_authority')],
        PendingFinancialEncumbrances=grants,HeldWorkingPositionCapacityRows=held,MaterialCommandRootCount=len(material),MaterialCommandsWithoutCommittedEvents=uncommitted,
        EventRootCount=len(rows('event_log_roots','public')),CommandRootCount=len(command_roots),OutboxStatuses=dict(collections.Counter(r['status'] for r in outbox)),
        UndeliveredOutboxRows=len(undelivered),UndeliveredMarketIntentRows=len(undelivered_intents),BrokerPendingOperations=broker_pending,
        BrokerCheckpointPresent=checkpoint is not None,BrokerCashUsd=str((checkpoint or {}).get('Cash')),
        BrokerOrders=len(broker_orders),BrokerPositions=len(broker_positions),NoTradeExposureObserved=no_exposure,NoOutstandingObligationsObserved=no_pending,
        NoMaterialFinancialEffectsObserved=no_material,AllOwningRowsComplete=True,
        FinanciallyFlatAndResolved=no_exposure and no_pending and (no_material or matched and debits==credits and cash==decimal.Decimal(str((checkpoint or {}).get('Cash',-1)))))
def main():
    scope_path=ROOT/'.artifacts/w03/evidence/known-control-namespace-scope-audit-v1.json';scope=read(scope_path)
    process_path=OUT/'process-observation.json';process=read(process_path)
    exports_path=PRIVATE/'audit-export-proof-v3.json';exports=read(exports_path);export_by_run={row['runId']:row for row in exports['exports']}
    if len(scope['rows'])!=16 or len(export_by_run)!=16 or not exports.get('auditStopped'):raise ValueError('Exact stopped sixteen-subject export required')
    if exports['server']['systemId']!='7720275653785951660' or exports['server']['readOnly']!='on' or exports['server']['defaultReadOnly']!='on':raise ValueError('Isolated original-system read-only snapshot mismatch')
    cleanup_path=ROOT/'.artifacts/blocker-resolution/evidence/daily-resource-cleanup.json';cleanup=read(cleanup_path)
    cluster_path=ROOT/'.artifacts/blocker-resolution/evidence/portable-postgres-owned-cluster.json';cluster=read(cluster_path)
    index=[]
    for row in scope['rows']:
        run=row['runId'];frozen_path=pathlib.Path(row['frozenOriginal']['path']);frozen=read(frozen_path);prepared=frozen['Prepared'];input=frozen['Input'];generation=prepared['Generation'];errors=[]
        def require(ok,message):
            if not ok:errors.append(message)
        require(sha(frozen_path)==row['frozenOriginal']['sha256'],'FrozenOriginalHashMismatch')
        require(str(uuid.UUID(bytes_le=hashlib.sha256(f'StartupQualification/{uuid.UUID(run).hex}/{generation}'.encode()).digest()[:16]))==row['operationId'],'StartupDriverOperationIdentityMismatch')
        require(prepared['RunId']['Value']==run and prepared['OperationId']==row['operationId']==input['OperationId'],'FrozenIdentityMismatch')
        require(prepared['RequestSha256']==fingerprint(input),'NormalRequestFingerprintMismatch')
        resource_path=ROOT/row['resourceReceipt'];resource=read(resource_path);directory=pathlib.Path(resource['MutableDirectory']);worker=pathlib.Path('E:/IFM/Backtesting/control/workers')/uuid.UUID(run).hex
        invocation_path=worker/'invocation.json';inv=read(invocation_path);ownership_path=worker/'ready.json.ownership.json';ownership=read(ownership_path)
        require(inv['Run']['Id']['Value']==run and inv['Run']['Generation']==generation and inv['Input']==input and inv['Run']['RequestSha256']==prepared['RequestSha256'],'InvocationFrozenIdentityMismatch')
        require(ownership['InvocationSha256']==sha(invocation_path) and ownership['RunId']==run and ownership['Generation']==generation and ownership['Worker']!=ownership['Controller'],'OwnershipMismatch')
        target_path=pathlib.Path(inv['TargetManifestPath']);target=read(target_path)['Targets'];metadata_path=pathlib.Path(inv['GenerationMetadataPath']);metadata=read(metadata_path);owner=json.loads(metadata['Owner'])
        expected_owner=dict(Instance=prepared['InfrastructureInstance'],RunId=run,Generation=generation,TargetSha256=prepared['TargetRegistrySha256'])
        require(owner==expected_owner and sha(target_path)==prepared['TargetRegistrySha256']==resource['TargetSha256'],'TargetGenerationOwnerMismatch')
        require(target['Identity']==dict(RunId=run,Generation=generation) and target['PostgresDatabase']==row['database']==resource['PostgresDatabase'],'TargetNamespaceMismatch')
        for field,hash_field in [('SourceManifestPath','SourceManifestSha256'),('StrategyPresetPath','StrategyPresetSha256')]:require(sha(inv[field])==input[hash_field],field+'OriginalChanged')
        raw_ref=export_by_run[run];raw_path=pathlib.Path(raw_ref['path']);require(sha(raw_path)==raw_ref['sha256'],'RawSqlOriginalChanged');sql=read(raw_path)
        require(sql['runId']==run and sql['generation']==generation and sql['database']==row['database'],'SqlSubjectMismatch')
        require(json.loads(sql['databaseIdentity']['owner_comment'])==owner and sql['databaseIdentity']['owner']==resource['RuntimePrincipal'],'ActualSqlOwnerMismatch')
        ledger_path=directory/'emulator-ledger.json';ledger=read(ledger_path) if ledger_path.exists() else None
        if ledger:require(ledger['IsolationScope']==f'backtesting/{uuid.UUID(run).hex}/{generation}' and ledger['Generation']==generation and ledger['Cash']==input['InitialCapitalUsd'],'EmulatorIdentityOrCashMismatch')
        financial=financial_facts(sql,ledger)
        if financial['FinancialJournalCount']:
            journals=next(x['rows'] for x in sql['tables'] if x['table']=='ledger_journal' and x['schema']=='portfolio_financial')
            require(all(x['source_hash']==prepared['RequestSha256'] for x in journals),'FundingOriginalRequestHashMismatch')
        observations=[p for p in process['Processes'] if p['RunId']==run]
        retired=bool(observations) and all(p['State'] in ('Absent','OriginalAbsentPidReused') for p in observations) and not any(process[k] for k in ('AnyNativeReplayProcess','AnyNatsProcess','AnyNativePostgresProcess','AuditPort27438Listening')) and cluster['Stopped'] and cleanup['OwnedPostgresStopped'] and cleanup['OwnedNatsStopped']
        execution_path=directory/'worker-execution.json';execution=read(execution_path) if execution_path.exists() else None;shutdown=(execution or {}).get('Shutdown')
        originals=[pin(path) for path in [frozen_path,resource_path,invocation_path,ownership_path,target_path,metadata_path,pathlib.Path(inv['SourceManifestPath']),pathlib.Path(inv['StrategyPresetPath']),raw_path] if path.exists()]
        for path in [ledger_path,directory/'.ifm-backtesting-owner.json',directory/'startup-controller-qualification.json',directory/'startup-only-qualification.json',directory/'readiness-evidence.json',directory/'resolved-financial-input.json',directory/'fresh-trading-state.json',execution_path,directory/'worker-failure.json',directory/'market-data-process.json',directory/'market-data-process-xcbf.json']:
            if path.exists():originals.append(pin(path))
        eligibility=not errors and retired and financial['NoMaterialFinancialEffectsObserved'] and financial['NoOutstandingObligationsObserved']
        verdict='ReadOnlyRetiredUnfundedResolutionEligible' if eligibility else 'KnownPendingFinancialGrantRequiresAuthorizedDisposition' if financial['PendingFinancialEncumbrances'] else 'IncompleteEvidenceRequiresReview'
        subject=dict(Schema='IFM.StartupSubjectClosureEvidence.v1',RunId=run,Generation=generation,OperationId=row['operationId'],RequestSha256=prepared['RequestSha256'],TargetSha256=prepared['TargetRegistrySha256'],
            Classification='DirectStartupOnlyBootstrapInvocation_NotControllerAccepted',OriginalOutcome=(execution or {}).get('Status','Unknown_ExecutionReceiptMissing'),
            OriginalSuccessfulLifecycle=False,ExistingFailedOutcomePreserved=True,ControllerAcceptanceInvented=False,InputBindingErrors=errors,
            Originals=originals,SharedProofs=[pin(p) for p in [scope_path,process_path,exports_path,PRIVATE/'copy-proof.json',cleanup_path,cluster_path]],
            OwnedWriters=dict(PhysicallyRetiredVerified=retired,ExactProcessObservations=observations,OriginalShutdown=shutdown,OriginalGracefulQuiescence=bool(shutdown and shutdown['Complete'] and shutdown['OutstandingCausalWork']==0),
                Note='Observed process retirement is distinct from historical graceful completion; outstanding failed initialization work is not relabeled successful.'),
            Financial=financial,ReadOnlyResolutionEligible=eligibility,Verdict=verdict,TrustedDispositionApproved=False,ClosureQualified=False,
            RemainingGates=['Independent exact-original/physical-retirement review and explicit trust policy approval'] if eligibility else ['Explicit authorized standing-grant retirement or independently approved retained-namespace disposition; no release/expiry inferred'] if financial['PendingFinancialEncumbrances'] else errors+['Review missing closure role evidence'],
            FinancialWritesPerformed=False,OriginalClusterStarted=False,DevelopmentStarted=False,FullLifecycleStarted=False)
        path=OUT/(run+'.json')
        if path.exists():raise ValueError('New immutable subject output required')
        path.write_text(json.dumps(subject,indent=2));index.append(dict(RunId=run,Generation=generation,OperationId=row['operationId'],RequestSha256=prepared['RequestSha256'],Verdict=verdict,ReadOnlyResolutionEligible=eligibility,ClosureQualified=False,Evidence=pin(path)))
    summary=dict(Schema='IFM.StartupSubjectClosureIndex.v1',Subjects=16,ReadOnlyUnfundedResolutionEligible=sum(x['ReadOnlyResolutionEligible'] for x in index),KnownFinancialGrantPending=sum(x['Verdict']=='KnownPendingFinancialGrantRequiresAuthorizedDisposition' for x in index),ClosureQualified=0,TrustApproved=0,Rows=index)
    (OUT/'startup-subject-index-v1.json').write_text(json.dumps(summary,indent=2));print(json.dumps({key:value for key,value in summary.items() if key!='Rows'}))
if __name__=='__main__':main()
