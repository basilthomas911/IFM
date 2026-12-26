"""Read-only actual source linkage plus W04/archive/retirement/process closure."""
import argparse,json,importlib.util,copy
from pathlib import Path
def module(path,name):
 s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
def review(component,decoded,raw,source_reviewer,mapping_codec,decoder_qualification,final_stop,output,event_decoded,event_extraction,event_qualification):
 m=module(source_reviewer,'original_source');checks=[];pins=[]
 def check(v,n):m.require(v,n);checks.append(n)
 def read(p):pins.append(m.pin(p));return m.load(p)
 def verify(p):
  f=Path(p['Path']);check(m.io_path(f).stat().st_size==p.get('Length',p.get('Bytes')) and m.sha(f)==p['Sha256'],'ExactOriginalPin:'+f.name)
 check(not output.exists(),'FreshAppendOnlyOwnedReview');inv=read(component/'root-invocation.json');check(inv['Schema']=='IFM.SP16.NativeJournalRootInvocation.v2','ExactSourceInvocationContract')
 check(inv['ControllerExitCode']==0 and inv['ControllerJoined'] is True and inv['ConsoleJoined'] is True and inv['PrimaryFailure'] is None and inv['CleanupFailures']==[] and inv['UncertainResourcesRetained'] is False,'ActualControllerExitJoinAndCleanup')
 check(not any(inv[k] for k in ['FinancialLifecycleExecuted','DevelopmentStarted','StrategyEvaluated','OriginalClusterUsed']),'ActualNonFinancialNonDevelopmentScope')
 admitted_path=Path(inv['AdmissionPath']);admitted=read(admitted_path);check(m.sha(admitted_path)==inv['AdmissionSha256'] and admitted['Admitted'] is True,'DistinctTrueActualAdmission')
 for p in admitted['Pins']:verify(p)
 for name,e in zip(['controller.stdout.bin','controller.stderr.bin'],inv['ConsoleEvidence'],strict=True):
  p=component/name;check(e['EofObserved'] is True and not e['Overflow'] and e['FailureCategory'] is None and e['TotalBytes']==e['CapturedBytes']==p.stat().st_size and e['FullStreamSha256']==m.sha(p),'ActualCompleteConsole:'+name);pins.append(m.pin(p))
 result=read(component/'native-journal-evidence.json');check(result['Schema']=='IFM.SP16.NativeJournalOwnedResult.v1' and result['Status']=='Passed' and result['ProbeJoined'] and result['SourceBusinessAdmissionObserved'] and result['SourceWholeOwnerJoined'] and result['FailureCategory'] is None and result['RetirementFailureCategory'] is None,'ActualSourceAdmissionCompletedAndWholeOwnerJoined')
 check(not any(result[k] for k in ['StrategyEvaluated','BrokerOrFinancialOwnerStarted','FinancialLifecycleExecuted','OriginalClusterStarted']),'NoFinancialOrStrategyOwnerStarted')
 check(result['PeakPrivateBytes']<=admitted['MaximumPrivateBytes'] and result['ActualElapsedMilliseconds']<=admitted['MaximumControllerMilliseconds'],'ActualDeclaredPhysicalBounds')
 retirement=result['Retirement'];check(retirement['Step']=='retired' and retirement['Outcome']=='Observed' and retirement['Facts']['databaseRemoved'] and retirement['Facts']['principalRemoved'] and retirement['Facts']['natsAccountRevoked'] and retirement['Facts']['natsDisposition']=='Revoked','AuthenticatedDatabasePrincipalNatsRetirement')
 manifest_path=next(component.rglob('preservation-manifest.json'));manifest=read(manifest_path);check(m.sha(manifest_path)==retirement['Facts']['preservationManifestSha256'],'ActualPreservationManifestBoundRetirement')
 check(manifest['RunId']==retirement['RunId'] and manifest['Generation']==retirement['Generation'] and manifest['NoBusinessAdmission'] is False and manifest['AdmissionClosed'] is True and manifest['WorkerJoined'] is True and manifest['PendingObligations']==[],'TruthfulSourceBusinessAdmissionPreserved')
 roles={'WorkerFinalization','StrategyAuditSource','StrategyReadModels','EffectAudit'}
 for p in manifest['Originals']:check(p['Role'] in roles,'OnlyAllowedOriginalMaterialRole');verify(p)
 def original(name):
  selected={str(Path(p['Path'])) for p in manifest['Originals'] if Path(p['Path']).name==name};check(len(selected)==1,'ExactPreservedOriginal:'+name);return Path(selected.pop())
 operation_path=original('actual-source-journal.json');operation=read(operation_path);command=read(decoded);check(command['InputSha256']==m.sha(operation_path),'ExactOriginalOperationBoundCommandCodec');codec=m.mapping_codec(mapping_codec)
 verify_decoder(command,decoder_qualification,read,verify,check,m)
 typed=read(event_decoded);extracted=read(event_extraction);verify_event_decoder(typed,extracted,event_decoded,event_extraction,event_qualification,operation_path,operation,component,read,verify,check,m)
 counts=m.validate_source(operation,command,m.original_frames(raw.read_bytes(),check),codec,check,typed);m.validate_bootstrap(operation['ActualSource'],codec,check)
 m.validate_observer(read(original('actual-controller-readonly-observations.json')),operation['ActualSource'],operation,check);m.validate_supervision(read(original('actual-source-supervision.json')),check)
 compare_controller_operation(result['ActualSourceOperation'],operation,check)
 readmodel=read(original('actual-source-read-models.json'));check(readmodel==operation['After'],'PreservedReadModelExactIndependentSqlObservation')
 return finalize(component,final_stop,output,result,inv,retirement,operation,counts,checks,pins,read,check,verify,m,original)
def compare_controller_operation(controller,preserved,check):
 # This one declared enum has two actual selected serializers: controller default numeric,
 # WorkerBridgeFiles.Json string enum. All other source content must remain identical.
 try:
  a=controller['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'];b=preserved['ActualSource']['MarketBootstrap']['ActualReadCut']['Values']
  check(len(a)==len(b)==1 and type(a[0]['Contract']['Lane'])is int and a[0]['Contract']['Lane']==1 and b[0]['Contract']['Lane']=='FuturesGlbx','ExactObservedMarketLaneOneFuturesGlbxSerializerPair')
 except (KeyError,TypeError,IndexError):check(False,'MissingActualNativeMarketLaneCodecPath');return
 normalized=copy.deepcopy(controller);normalized['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'][0]['Contract']['Lane']='FuturesGlbx'
 check(normalized==preserved,'ControllerAndPreservedOriginalSourceIdenticalExceptExactDeclaredLaneCodec')

def verify_event_decoder(typed,extracted,decoded_path,extraction_path,qualification,operation_path,operation,component,read,verify,check,m):
 check(m.sha(qualification)=='1238ad133fe8c97e50a59381ac63a4a735164fc4b14b77f89df8f0425938adb0','ExactQualifiedOriginalSourceEventCodecOwner')
 q=read(qualification);check(q['Schema']=='IFM.SP16.SourceOriginalEventCodecComponent.v1' and q['ComponentQualified'] is True and q['DatabaseOperations']==q['StrategyEvaluations']==q['NativeStarts']==0,'BoundedReadOnlyOriginalEventCodecScope')
 for p in q['Closure']:verify(p)
 fixture=q['ActualArchiveReadback'];check(m.pin(decoded_path)==fixture['TypedDecodedEvents'] and m.pin(extraction_path)==fixture['Extraction'],'ExactQualifiedActualEventReadbackAndExtraction')
 verify(fixture['OriginalEnvelopes']);check(typed['InputSha256']==fixture['OriginalEnvelopes']['Sha256']==extracted['Output']['Sha256'] and extracted['Output']==fixture['OriginalEnvelopes'],'EventCodecBoundExactOriginalEnvelopeBytes')
 check(extracted['Complete'] is True and extracted['OriginalOperation']==m.pin(operation_path) and extracted['Rows']==len(operation['After']['Events'])==3413 and 0<extracted['TotalEncodedPayloadBytes']<=134217728 and extracted['DatabaseOperations']==extracted['StrategyEvaluations']==extracted['NativeStarts']==0 and extracted['ChildJoined'] is True and extracted['ExitCode']==0,'ActualWholeArchivePayloadRosterExtractedWithoutDatabase')
 actual_manifest=next(component.rglob('complete-postgres-original.manifest.json'));check(extracted['OriginalArchiveManifest']==m.pin(actual_manifest),'ExactRetainedActualArchiveManifestForEventBodies');verify(extracted['OriginalArchive']);archive=read(actual_manifest);check(extracted['OriginalArchive']['Path']==archive['Path'] and extracted['OriginalArchive']['Sha256']==archive['Sha256'] and extracted['OriginalArchive']['Length']==archive['Bytes'],'ExactArchivedDatabaseForTypedSourceBodies')
 for field,name in [('DecoderAssemblySha256','SnapshotNativeJournalEventDecode.dll'),('EventCodecAssemblySha256','TomasAI.IFM.Application.EventSourcing.dll'),('ContractAssemblySha256','TomasAI.IFM.Application.Contracts.Trade.dll'),('MessagePackAssemblySha256','MessagePack.dll')]:
  owners=[p for p in q['Closure']if Path(p['Path']).name==name];check(len(owners)==1 and typed[field]==owners[0]['Sha256'],'ActualLoadedOriginalEventCodecOwner:'+name)

def verify_decoder(command,path,read,verify,check,m):
 check(m.sha(path)=='8a6b671c951504a24e64654d7e49dd89da9eb3f8ef846931b0499c659cf5467e','ExactQualifiedBoundedCommandCodecOwner')
 q=read(path)
 for p in q['Closure']:verify(p)
 for field,name in [('DecoderAssemblySha256','SnapshotNativeJournalCommandDecode.dll'),('CommandContractAssemblySha256','TomasAI.IFM.Application.Contracts.MarketData.Analytics.dll'),('MessagePackAssemblySha256','MessagePack.dll')]:
  owners=[p for p in q['Closure'] if Path(p['Path']).name==name];check(len(owners)==1 and command[field]==owners[0]['Sha256'],'ActualLoadedDecoderOwner:'+name)
def finalize(component,final_stop,output,result,inv,retirement,operation,counts,checks,pins,read,check,verify,m,original):
 effect=read(original('actual-nonfinancial-effect-proof.json'));check(effect['FinancialMutationsObserved']==effect['FinancialEffectAttempts']==0 and not effect['ExecutableFinancialCredentialsBound'] and not effect['FinancialAdapterBound'] and effect['FinancialStateBeforeSha256']==effect['FinancialStateAfterSha256']==m.EMPTY_FINANCE,'ActualSeparateIndependentFinancialAbsenceProof')
 archive=read(next(component.rglob('complete-postgres-original.manifest.json')));verify(archive);check(archive['ReadOnlySource'] and archive['WholeDatabase'] and archive['RunId']==retirement['RunId'] and archive['RequestSha256']==inv['AdmissionSha256'],'CompleteWholeSourceDatabaseOriginalArchive')
 decode=read(next(component.rglob('complete-restore-output-decoded.observed.json')));check(decode['Outcome']=='Observed' and decode['RunId']==retirement['RunId'] and decode['Generation']==retirement['Generation'] and decode['Facts']['completeDecodeAndHelperJoined'] and decode['Facts']['decodedBytes']>0,'CompleteOriginalArchiveDecodedAndHelperJoined')
 admin=read(next(component.rglob('actual-retirement-monitor.json')));check(admin['Joined'] is True and admin['Supervision']['UnjoinedEffects']==admin['Supervision']['OwnedExpectedWaits']==admin['Supervision']['CompletedFaultedEffects']==0 and not admin['Supervision']['UntrackedPhysicalEffects'] and admin['Supervision']['Failure'] is None,'AdministrativeCleanupMonitorAndOwnerJoined')
 pg=read(next(component.glob('postgres-stop-*.json')));check(pg['Stop']['ExitCode']==0 and pg['PostmasterPidAbsent'] and pg['SelectedPortAbsent'] and not pg['OriginalClusterStarted'],'OwnedPostgresStoppedAndListenerAbsent')
 final=read(final_stop);validate_stop(final,inv,operation,m,check)
 output.parent.mkdir(parents=True,exist_ok=True);report=dict(Schema='IFM.SP16.NativeJournalOwnedOriginalOfflineReview.v2',Accepted=True,ActualSourceAssociationQualified=True,ActualOwnedPreservationRetirementAndStopQualified=True,FullFeedIntegrationQualified=False,FinancialLifecycleQualified=False,Counts=counts,ChecksPassed=len(checks),Checks=checks,OriginalPins=pins,ReviewDatabaseAccessed=False,ReviewNativeStarted=False,ReviewStrategyEvaluated=False,Limits=['Source-only normal actor/journal/ACK; no full feed, indicator/history or financial authority implied.','Retained actual archive/decode/retirement/OS receipts verified; no new DB tools or OS process observation.']);output.write_text(json.dumps(report,indent=2));return m.pin(output)
def validate_stop(final,inv,operation,m,check):
 native=operation['ActualSource']['ActualNativeProcess'];check(final['Schema']=='IFM.SP16.NativeJournalIndependentStop.v1' and final['Controller']==inv['Controller'] and final['Native']==native and all(final[k] is True for k in ['ControllerAbsent','NativeAbsent','PostgresPort15432Absent','NatsPort14222Absent']) and final['OriginalClusterStarted'] is False,'IndependentExactOriginalControllerNativeAndPortsStopped')
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--component',type=Path,required=True);p.add_argument('--decoded',type=Path,required=True);p.add_argument('--original-dbn',type=Path,required=True);p.add_argument('--decoder-qualification',type=Path,required=True);p.add_argument('--final-stop',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--decoded-events',type=Path,required=True);p.add_argument('--event-extraction',type=Path,required=True);p.add_argument('--event-decoder-qualification',type=Path,required=True);a=p.parse_args();here=Path(__file__).resolve().parent;print(json.dumps(review(a.component,a.decoded,a.original_dbn,here/'Review-SP16NativeJournalOfflineV2.py',here/'Review-SP16NativeMappingOffline.py',a.decoder_qualification,a.final_stop,a.output,a.decoded_events,a.event_extraction,a.event_decoder_qualification)))
