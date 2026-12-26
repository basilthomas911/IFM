"""Offline immutable receipt review. Does not start a process or connect to a database."""
from pathlib import Path
import argparse, hashlib, json

def digest(path):
    with path.open('rb') as value:
        result=hashlib.sha256()
        while chunk:=value.read(1048576): result.update(chunk)
        return result.hexdigest()

def pin(path):return {'Path':str(path),'Length':path.stat().st_size,'Sha256':digest(path)}

def validate_raw_result(result,require):
    require(result['Schema']=='IFM.SP16.RawTickOwnedResult.v1','ExactActualRawTickSchema')
    value=result['Qualification'];sql=value['SqlQualification'];positive=sql['Positive'];restored=sql['Restored'];absence=value['IndependentFinancialAbsence']
    require(all(sql[k] is True for k in ['AcceptedSqlComponentOnly','DuplicateWasIdempotent','ChangedTradeColumnRejected','ConflictingOriginalEventRejected']),'ActualDuplicateTamperConflictEvidence')
    require(sql['NativeSourceProof']=='NotAssessed.NoNativeInvocation' and sql['FinancialMutationProof']=='NotAssessed.RequiresIndependentBeforeAfterFinancialObservation','SqlDoesNotInventNativeOrFinancialAuthority')
    require(positive['Schema']==restored['Schema']=='IFM.SP16.NormalizedTick.PostgresReadback.v1','ExactCommittedReadbackSchema')
    keys=['Database','Principal','RunId','Generation','Events','QuoteCells','RetainedBytes','ActualSourceStateSha256','FinancialMutationProof']
    require(all(positive[k]==restored[k] for k in keys),'CorruptionRestoresExactOriginalSourceState')
    require(positive['Events']==2 and positive['QuoteCells']==1 and 0<positive['RetainedBytes']<=4194304,'BoundedActualControlledTradeQuoteRoster')
    require(len(positive['ActualSourceStateSha256'])==64 and all(c in '0123456789abcdef' for c in positive['ActualSourceStateSha256']),'ActualSourceStateHashShape')
    require(positive['RunId']==result['Retirement']['RunId'] and positive['Generation']==result['Retirement']['Generation'],'SourceAndRetirementSameOwnedAttempt')
    require(positive['FinancialMutationProof']=='NotAssessed.BySourceWriter','SourceWriterCannotSelfCertifyFinancialAbsence')
    require(absence['Schema']=='IFM.SP16.FreshPrivateNoFinancialMutation.v1' and absence['FreshBeforeTableCount']==0 and absence['AfterOnlyDeclaredSourceTables'] is True and absence['HasFinancialTables'] is False,'IndependentFreshDatabaseFinancialAbsence')
    require(absence['ActualTables']==['public.harness_native_quote_cells','public.harness_native_tick_events'],'AllAndOnlyActualTypedSourceTables')

def validate_stop(final,invocation,require):
    require(final['Schema']=='IFM.RootStoppedObservation.v2' and final['ControllerProcessId']==invocation['Controller']['ProcessId'] and final['Controller']==invocation['Controller'] and final['ControllerAbsent'] is True and final['PostgresPortAbsent'] is True and final['PostgresPort']==15432 and final['OriginalClusterStarted'] is False,'IndependentFinalControllerIdentityAndPortAbsenceReceiptV2')

def review(component, output):
    component=component.resolve();output=output.resolve()
    if output.exists():raise ValueError('Fresh append-only review required')
    checks=[];pins=[]
    def require(condition,name):
        if not condition:raise ValueError(name)
        checks.append(name)
    def read(path):
        pins.append(pin(path));return json.loads(path.read_text(encoding='utf-8-sig'))
    def verify(value):
        path=Path(value['Path']);expected=value.get('Length',value.get('Bytes'))
        require(path.stat().st_size==expected and digest(path)==value['Sha256'],'ExactPin:'+path.name)
    invocation=read(component/'root-invocation.json');admission_path=Path(invocation['AdmissionPath']);admission=read(admission_path)
    require(digest(admission_path)==invocation['AdmissionSha256'] and admission['Admitted'] is True,'DistinctActualRootAdmission')
    for value in admission['Pins']:verify(value)
    verify(admission['SourceQualification']);verify(admission['ProbeAssembly'])
    result=read(component/'raw-tick-evidence.json');require(result['Status']=='Passed' and result['ProbeJoined'] and not result['FailureCategory'],'ActualSelectedSourceMethodCompletedAndJoined')
    require(invocation['ControllerExitCode']==0 and invocation['ControllerJoined'] and invocation['ConsoleJoined'] and invocation['PrimaryFailure'] is None and not invocation['CleanupFailures'] and not invocation['UncertainResourcesRetained'],'ActualControllerExitZeroAndCleanupComplete')
    for evidence,name in zip(invocation['ConsoleEvidence'],['controller.stdout.bin','controller.stderr.bin']):
        path=component/name;require(evidence['EofObserved'] and not evidence['Overflow'] and not evidence['FailureCategory'] and evidence['CapturedBytes']==path.stat().st_size==evidence['TotalBytes'] and digest(path)==evidence['FullStreamSha256'],'CompleteBoundedConsole:'+name);pins.append(pin(path))
    require(sum(x['CapturedBytes'] for x in invocation['ConsoleEvidence'])<=admission['MaximumConsoleBytes'],'SharedConsoleByteCap')
    require(result['PeakPrivateBytes']<=admission['MaximumPrivateBytes'] and result['ActualElapsedMilliseconds']<=admission['MaximumControllerMilliseconds'],'ObservedSourceProbeResourceBounds')
    validate_raw_result(result,require)
    retirement=result['Retirement'];require(retirement['Outcome']=='Observed' and retirement['Step']=='retired' and retirement['Facts']['databaseRemoved'] and retirement['Facts']['principalRemoved'] and retirement['Facts']['natsDisposition']=='NotSelected.Profile','ActualDatabasePrincipalRetirementReadback')
    manifest_path=next(component.rglob('preservation-manifest.json'));manifest=read(manifest_path)
    require(digest(manifest_path)==retirement['Facts']['preservationManifestSha256'] and manifest['NoBusinessAdmission'] and manifest['AdmissionClosed'] and not manifest['PendingObligations'],'PreservedPositiveNoBusinessAdmission')
    for original in manifest['Originals']:verify(original)
    control=read(Path(manifest['Originals'][0]['Path']));current=control['Current'];require(current['Worker']=='NotCreated' and current['WorkerIdentity'] is None and current['FinalCut'] is None and current['Reconciliation']=='NotRequired' and not any(e['Kind']=='Start' for e in control['Effects']),'NoStrategyOrFinancialWorkerStart')
    archive=read(next(component.rglob('complete-postgres-original.manifest.json')));verify(archive)
    require(archive['ReadOnlySource'] and archive['WholeDatabase'] and archive['RunId']==retirement['RunId'] and archive['RequestSha256']==invocation['AdmissionSha256'],'CompleteOriginalDatabaseArchiveSubject')
    decoded=read(next(component.rglob('complete-restore-output-decoded.observed.json')))
    require(decoded['Outcome']=='Observed' and decoded['RunId']==retirement['RunId'] and decoded['Facts']['completeDecodeAndHelperJoined'] and decoded['Facts']['decodedBytes']>0,'ActualCompleteDecodeAndHelperJoinReceipt')
    stop=read(next(component.glob('postgres-stop-*.json')));verify({'Path':stop['OwnerPath'],'Length':Path(stop['OwnerPath']).stat().st_size,'Sha256':stop['OwnerSha256']})
    require(stop['Stop']['ExitCode']==0 and stop['PostmasterPidAbsent'] and stop['SelectedPortAbsent'] and not stop['OriginalClusterStarted'],'ActualOwnedPostgresStopReceipt')
    final=read(component/'root-final-stop-verification-v2.json');validate_stop(final,invocation,require)
    require(not result['BusinessWorkerStarted'] and not result['StrategyEvaluated'] and not result['BrokerOrFinancialOwnerStarted'] and not result['FinancialLifecycleExecuted'] and not invocation['DevelopmentStarted'],'LimitedNonFinancialSourceComponentScope')
    output.mkdir(parents=True)
    report={'Schema':'IFM.SP16.RawTickSourceOfflineReview.v2','Accepted':True,'Scope':'ActualPrivateNormalizedTickSqlReadbackAndOwnedRetirementOnly','ChecksPassed':len(checks),'ImmutableAdmissionFilesVerified':len(admission['Pins']),'Checks':checks,'OriginalPins':pins,'Archive':pin(Path(archive['Path'])),'ActualElapsedMilliseconds':result['ActualElapsedMilliseconds'],'PeakPrivateBytes':result['PeakPrivateBytes'],'PeakProcessCount':result['PeakProcessCount'],'DecodedBytes':decoded['Facts']['decodedBytes'],'ReviewDatabaseAccessed':False,'ReviewProcessStarted':False,'NativeSourceAssociationQualified':False,'FinancialLifecycleQualified':False,'Limitations':['Complete pg_restore decoding and DB/principal removal are independently checked retained actual backend receipts; this offline review did not rerun them.','Controlled normalized source SQL proof does not qualify native Apply/ACK, source actors, strategy snapshots or financial protection.']}
    path=output/'qualification.json';path.write_text(json.dumps(report,indent=2));return pin(path)

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('component',type=Path);parser.add_argument('output',type=Path);args=parser.parse_args();print(json.dumps(review(args.component,args.output),indent=2))
