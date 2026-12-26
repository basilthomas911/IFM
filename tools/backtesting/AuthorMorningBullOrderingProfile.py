"""Author explicit W05 data from retained inputs; never rewrite a case, start IFM, or grant qualification."""
import hashlib,json,pathlib,sys
ROOT=pathlib.Path(__file__).resolve().parents[2]
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def pin(p):
 b=p.read_bytes();return dict(Path=str(p.resolve()),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def emit(p,value):
 with p.open('x',encoding='utf-8') as f:json.dump(value,f,indent=2);f.write('\n')
def identity(codec,sha):return hashlib.sha256((codec+':'+sha).encode()).hexdigest()
def author(output):
 case=ROOT/'.artifacts/w02-contracts/morning-bull-profit-v6';sources=case/'sources.json';adapter=case/'worker-adapter-payload.json';timer=ROOT/'.artifacts/w02-contracts/content/90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c'
 original={k:pin(p) for k,p in dict(Case=case/'case.json',Sources=sources,Adapter=adapter,TimerProfile=timer).items()}
 if original['Case']['Sha256']!='943a7de3bcaee98c5bedd7bac22920d6d0efa8683daa0545ed1f78a4ba51b846' or original['TimerProfile']['Sha256']!=timer.name:raise ValueError('Selected inputs changed')
 output=pathlib.Path(output).resolve()
 if not output.is_relative_to(ROOT/'.artifacts/w05') or output.exists():raise ValueError('New owned W05 output required')
 output.mkdir(parents=True);data=read(adapter)['Dataset'];archives=data['MarketArchives']+[a for c in data.get('CompanionFutures',[]) for a in c['MarketArchives']];bysha={a['Sha256']:a for a in archives}
 if len(bysha)!=len(archives):raise ValueError('Ambiguous runtime archive identity')
 records=[];mapping=[]
 phase0={'DBN.InstrumentDef.v3','Jsonl.DbnDefinitions.v1','Json.EconomicCalendar.v1','Json.TreasuryCurves.v1','MessagePack.RegimeProfiles.v1','MessagePack.AssessmentProfiles.v1','Json.CmeCalendar.v1'}
 phase1={'Json.HistoricalProviderRecords.v1','DBN.Ohlcv1m.v3','DBN.Ohlcv1s.v3','DBN.Mbp10.v3'}
 for s in read(sources)['sources']:
  codec=s['format'];a=s['artifact'];runtime=bysha.get(a['sha256']);stage='ReplayRoot' if runtime else 'Preparation'
  if codec not in phase0|phase1 or bool(runtime)!=(codec=='DBN.Mbp10.v3'):raise ValueError('Explicit source classification required: '+s['id'])
  sourceid=runtime['SourceId'] if runtime else s['id'];records.append(dict(SourceId=sourceid,Stage=stage,PhaseOrdinal=0 if codec in phase0 else 1,DeclaredSourcePriority=0,SequenceContract='RecordedSourceSequence.v1' if runtime else 'SchemaRecordOrdinalAsSequence.v1',SourceSchemaSha256=identity(codec,a['sha256'])))
  mapping.append(dict(PortableSourceId=s['id'],RuntimeSourceId=sourceid,Stage=stage,SchemaId=codec,SourceArtifactSha256=a['sha256'],SequenceField='ReplayMarketFrame.ProviderSequence' if runtime else 'Decoded immutable record/file-line ordinal; preparation only'))
 owners=next(c['LogicalTimerOwners'] for c in read(timer)['Components'] if c['Id']=='business-services');timers=[dict(Owner=o,SourceId='timer:'+o,PhaseOrdinal=3,DeclaredSourcePriority=0,SequenceContract='LogicalTimerOccurrence.v1',Financial=False) for o in owners]
 for owner,phase in [('BacktestingEmulatorClock.BrokerResponse',2),('BacktestingEmulatorClock.OrderExpiry',3)]:timers.append(dict(Owner=owner,SourceId='timer:'+owner,PhaseOrdinal=phase,DeclaredSourcePriority=0,SequenceContract='CausalRegistrationOrdinal.v1',Financial=True))
 profile=dict(Version=1,OrderingContract='ReplayOrdering.v1',SourcesSha256=original['Sources']['Sha256'],TimerProfileSha256=original['TimerProfile']['Sha256'],Sources=records,Timers=timers);emit(output/'ordering-profile.json',profile)
 for k,p in original.items():
  if pin(pathlib.Path(p['Path']))!=p:raise ValueError('Input changed during authoring: '+k)
 emit(output/'authoring-receipt.json',dict(Version=1,Scope='AuthoredDataOnly_NotQualification',PinnedInputs=original,OrderingProfile=pin(output/'ordering-profile.json'),SourceMappings=mapping,PriorityPolicy='ExplicitEqualWithinPhase.v1; every declared priority is 0; no OS arrival or GUID order',Sources=len(records),PreparationSources=sum(s['Stage']=='Preparation' for s in records),RuntimeRootSources=sum(s['Stage']=='ReplayRoot' for s in records),TimerOwners=len(timers),Limits=['Recorded provider sequence may not decrease within a source ID; reset requires a separately declared source/session identity.','Generated due times must be nondecreasing within each declared CausalRegistrationOrdinal source; contradiction fails instead of reordering.','No case or selected reference was rewritten; authored profile alone grants no runtime authority.'],ApplicationStarted=False,FullLifecycleExecuted=False,TradingAuthorized=False))
 print(json.dumps(dict(Profile=pin(output/'ordering-profile.json'),Receipt=pin(output/'authoring-receipt.json'))))
if __name__=='__main__':author(sys.argv[1])
