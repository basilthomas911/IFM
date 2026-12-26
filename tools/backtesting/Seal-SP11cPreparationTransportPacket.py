from pathlib import Path
import json,hashlib,shutil,sys
R=Path(__file__).resolve().parents[2]; P=Path(sys.argv[1]).resolve(); Q=P/'qualification'; Q.mkdir()
def pin(p):
 p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def write(p,d):p.write_text(json.dumps(d,indent=2));return pin(p)
def copy(p,d):d.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,d);return pin(d)
source=[]
for name in ['SnapshotPreparationController','SnapshotPreparationInvocation','SnapshotPreparationController.GuardTests','SnapshotPreparationOwned.UnitTests','SnapshotPreparedHistoryNormalRoot','SnapshotPreparedHistoryNormalRoot.UnitTests','SnapshotPreparedHistoryOwner','SnapshotNormalEventTransport','SnapshotPreparationTypedSourceDecode']:
 for p in sorted((R/'tools/backtesting'/name).rglob('*')):
  if p.is_file() and not {'bin','obj'}.intersection(p.relative_to(R/'tools/backtesting'/name).parts) and p.suffix in ['.cs','.csproj','.md']:
   dest=P/'source'/p.relative_to(R);source.append(dict(Original=pin(p),Copy=copy(p,dest)))
for name in ['Invoke-SP11cPreparedHistoryPrivate.ps1','Test-SP11cPreparedHistoryWrapperCleanup.ps1','BoundedRootConsoleCapture.cs','Prepare-SP11cPreparationPacket.py','Seal-SP11cPreparationTransportPacket.py']:
 p=R/'tools/backtesting'/name;source.append(dict(Original=pin(p),Copy=copy(p,P/'source'/p.relative_to(R))))
sourcepin=write(Q/'source-index.json',dict(Schema='IFM.SP11c.NormalPreparationTransportSourceIndex.v1',Files=source))
for role,sourcepath in [('owned-tests','tools/backtesting/SnapshotPreparationOwned.UnitTests/bin/Debug/net11.0'),('guard-tests','tools/backtesting/SnapshotPreparationController.GuardTests/bin/Debug/net11.0')]:shutil.copytree(R/sourcepath,Q/role)
shutil.copytree(R/'.artifacts/sp11c/normal-event-transport-v1/retained-cause',Q/'retained-cause')
for p in (R/'.artifacts/sp11c/normal-event-transport-v1/test-results').glob('*.trx'):copy(p,Q/'test-results'/p.name)
for p in (R/'.artifacts/sp11c/preparation-controller-v5/test-results').glob('*.trx'):copy(p,Q/'test-results'/p.name)
copy(R/'.artifacts/sp11c/normal-event-transport-v1/wrapper-guards.txt',Q/'test-results/wrapper-guards.txt')
for name in ['original-seven-metadata-sources-v1.json','original-deployment-sources-v1.json','coordinator-state-readonly-v2.json']:
 copy(R/'.artifacts/sp11c/prep-retained-readonly-inspection-v2'/name,Q/'retained-cause'/name)
for name in ['original-seven-metadata-decode.json','original-deployment-decode.json']:
 copy(R/'.artifacts/sp11c/preparation-source-decoder-v1'/name,Q/'retained-cause'/name)
old=R/'.artifacts/sp11c/prepared-normal-owned-v1/20261220T094844772719Z';diff=[]
allowed={'SnapshotPreparationController.dll','SnapshotPreparationInvocation.dll','SnapshotPreparedHistoryNormalRoot.dll','SnapshotNormalEventTransport.dll'}
for role in ['owner','child']:
 for p in (P/role).glob('*.dll'):
  prior=old/role/p.name;current=pin(p)
  if not prior.exists() or pin(prior)['Sha256']!=current['Sha256']:
   assert p.name in allowed,p.name
   diff.append(dict(Role=role,Name=p.name,Before=pin(prior) if prior.exists() else None,After=current))
 for p in (old/role).glob('*.dll'):assert (P/role/p.name).exists()
write(Q/'dependency-delta.json',dict(Schema='IFM.SP11c.NormalPreparationTransportDelta.v1',PreviousRoot=str(old),Changes=diff,EconomicOwnersUnchanged=True,ResourceLimitsUnchanged=True,SourceInputsUnchanged=True))
write(Q/'retained-cause/causal-disposition.json',dict(Schema='IFM.SP11c.NormalPreparationRetainedCause.v1',FailedActualRoot='sp11c-preparation-abc43a3a725144668050c462f6a503e9',ActualHistoryImportsCompleted=133,ActualLastDeploymentPhase='GuardCalculated',ActualDeploymentRevision=2,CatalogProjectionStage='PublishCompletedEvent',CatalogFailure='No response received from the server',PersistedStreams=12,NormalEventFanoutPresent=False,Inference='Missing real normal Event consumer leaves genuine catalog completion publication without Event namespace; next component owns the genuine SDK consumer before metadata startup.',NoServerStartedForInspection=True,NotAnActualPreparationAcceptance=True))
(P/'README.md').write_text('Normal preparation transport correction, component only.\n\nRootAdmitted=false. Original normal limits remain total1800/phase300/io120/inFlight64/database64/memory4GiB/disk10GiB/retention5GiB.\nThe genuine SDK Event fanout consumer is a singleton, starts before metadata actors, and is stopped/joined with the original owner. No dummy Event actor or business subscriber is added.\nRetained seven original metadata payloads are admitted only through each typed owning command/catalog stream, entity, subject and body relationship; empty AggregateId is not a general exemption.\nQuiet stdout waits for actual EOF or original cancellation, with unchanged bounded byte capture; the original supervisor remains the inactivity authority.\nActual normal Assigned/export still requires Root admission and independent review. No infrastructure, evaluation or financial lifecycle was run for this component.\n')
checks=dict(OwnedRootAndTransport=45,ReadonlyIdentityAndMetadataPolicy=36,Wrapper=8)
qual=dict(Schema='IFM.SP11c.PreparedNormalOwnedComponent.v4',ComponentQualified=True,ActualNormalPreparationQualified=False,FinancialReady=False,DevelopmentStarted=False,FinancialLifecycleExecuted=False,FocusedChecks=checks,SourceIndex=sourcepin,FalseAdmission=pin(P/'preparation-owner-admission-DRAFT.json'),StaticRoleCompatibility=pin(P/'static-component-verification.json'),SelectedMetadataActors=10,VerifiedNormalRequestRoutes=20,Deltas=['GenuineNormalEventFanoutOwnerBeforeMetadataActors','BoundedFirstFaultAndCommittedDeploymentDiagnostics','OriginalSupervisionRatherThanConsoleIdleClock','ExactTypedMetadataSourceAssociations'],PreservedActualFailure='sp11c-preparation-abc43a3a725144668050c462f6a503e9',Files=[pin(p) for p in sorted(P.rglob('*')) if p.is_file()])
print(json.dumps(write(Q/'qualification.json',qual)))
