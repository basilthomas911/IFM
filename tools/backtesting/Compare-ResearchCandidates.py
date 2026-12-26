"""Compare saved candidate fields to actual stored evidence; never recompute strategy decisions."""
import importlib.util,json,struct,sys
from pathlib import Path
spec=importlib.util.spec_from_file_location('trade_projection',Path(__file__).with_name('Prepare-ResearchTradeComparison.py'));p=importlib.util.module_from_spec(spec);spec.loader.exec_module(p)
POLICY={'ES.Daily.MorningBull.GuardedEntry.v1':'MorningBull','ES.Daily.AfternoonBull.ExtensionFade.v1':'AfternoonBullFade','ES.Daily.AfternoonBear.ExtensionShort.v1':'AfternoonBearExtension'}
def optional(d,k):
 if not isinstance(d,dict):return None
 try:return p.get(d,k)
 except ValueError:return None
def value(f):return optional(f,'Value') if f is not None and optional(f,'Status')=='Present' else None
def number(f):
 n=value(f)
 if n is None:return None
 kind=p.get(n,'NumericType')
 if kind=='Float64':return p.Decimal(str(struct.unpack('<d',bytes.fromhex(p.get(n,'BitsHex'))[::-1])[0]))
 if kind=='Float32':return p.Decimal(str(struct.unpack('<f',bytes.fromhex(p.get(n,'BitsHex'))[::-1])[0]))
 return p.Decimal(p.get(n,'ExactText'))
def compare(manifest,new_report):
 m=p.load(manifest)
 if p.get(m,'Contract')!='ResearchCandidateComparisonInput.v1':raise ValueError('candidate comparison contract')
 archivepath=p.readpin(p.get(m,'ArchiveManifest'));partpath=p.readpin(p.get(m,'LegacyCandidatePartition'));workflowpath=p.readpin(p.get(m,'ActualWorkflow'));statepath=p.readpin(p.get(m,'ActualSourceState'));rawpath=p.readpin(p.get(m,'RawSource'))
 archive=p.load(archivepath);members=p.get(archive,'ArchiveFiles')
 for path in [partpath,rawpath]:
  pin=p.pin(path)
  if not any(p.get(x,'Sha256')==pin['sha256'] and p.get(x,'Bytes')==pin['bytes'] for x in members):raise ValueError('candidate/raw source outside frozen archive')
 partition=p.load(partpath)
 if p.get(partition,'Mode')!='Ticks' or p.get(partition,'Plan')!=p.get(m,'PlanKey') or p.get(partition,'Status')!='Passed':raise ValueError('exact frozen candidate partition required')
 state=p.load(statepath);epoch=p.get(state,'SourceEpoch');scope=p.get(state,'EvaluationScope');snapshot_namespace=p.get(state,'SnapshotNamespace');date=p.get(m,'SessionDate');contract=p.get(m,'FuturesContract');observed={};by_signal={};issues=[];actual_context={}
 # Retain only independently archived candidate source rows. Full workflow health
 # is reviewed separately; storing every entire snapshot makes corpus audit unbounded.
 wanted_signals={(POLICY[p.get(x,'Policy')],p.get(x,'SignalRow')) for x in p.get(partition,'Candidates') if p.get(x,'Policy') in POLICY}
 with p.open_workflow(workflowpath) as f:
  for line in f:
   if len(line)>16*1024*1024:raise ValueError('workflow group exceeds read bound')
   group=json.loads(line);actual=p.get(group,'Actual');snapshots=p.get(actual,'Snapshots');decisions=p.get(actual,'Decisions')
   for snap in snapshots:
    identity=p.get(snap,'Identity');target=p.get(identity,'StrategyCode')
    if target not in POLICY.values():continue
    cut=value(p.get(snap,'ObservationCut'));instrument=value(p.get(snap,'InstrumentSession'))
    if p.get(identity,'Namespace')!=snapshot_namespace or value(p.get(cut,'SourceEpoch'))!=epoch or p.get(identity,'EvaluationScopeId')!=scope or value(p.get(instrument,'Contract'))!=contract or value(p.get(instrument,'ValueDate'))!=date:raise ValueError('actual candidate source/scope mismatch')
    if (target,int(number(p.get(cut,'SourceOrdinal')))) not in wanted_signals:continue
    payload=value(p.get(snap,target));wave=value(p.get(payload,'Wave')) if payload else None;dc=value(p.get(wave,'Dc')) if wave else None
    signal_key=(target,int(number(p.get(cut,'SourceOrdinal'))));by_signal.setdefault(signal_key,[]).append(dict(SnapshotHash=p.get(snap,'SnapshotHash'),NativeDcOrdinal=None if dc is None else int(number(p.get(dc,'SourceOrdinal')))))
    if dc is None:continue
    key=(target,int(number(p.get(dc,'SourceOrdinal'))),int(number(p.get(cut,'SourceOrdinal'))))
    selection=[d for d in decisions if p.get(d,'SnapshotHash')==p.get(snap,'SnapshotHash') and p.get(d,'Operator')=='TradeSelection']
    actual_context[p.get(snap,'SnapshotHash')]=dict(decisions=[d for d in decisions if p.get(d,'SnapshotHash')==p.get(snap,'SnapshotHash')],prepared=optional(group,'Prepared'))
    observed.setdefault(key,[]).append((snap,payload,selection[0] if len(selection)==1 else None))
 comparisons=[];frame_mappings=[];frame_context=None;source_bytes=rawpath.stat().st_size
 with rawpath.open('rb') as raw:
  for candidate in p.get(partition,'Candidates'):
   if p.get(candidate,'Date')!=date:continue
   key=(POLICY[p.get(candidate,'Policy')],p.get(candidate,'DCRow'),p.get(candidate,'SignalRow'))
   for ordinal in key[1:]:
    if not isinstance(ordinal,int) or ordinal<1 or ordinal>source_bytes//12:raise ValueError('candidate original ordinal out of bounds')
   found=observed.get(key,[])
   if len(found)>1 and optional(m,'ActualSourceEvents') is not None and optional(m,'ActualDispatchTimeline') is not None:
    if frame_context is None:
     eventpath=p.readpin(p.get(m,'ActualSourceEvents'));timelinepath=p.readpin(p.get(m,'ActualDispatchTimeline'))
     events=[json.loads(line) for line in eventpath.open()];timeline=[json.loads(line) for line in timelinepath.open()]
     spec=importlib.util.spec_from_file_location('frame_mapping',Path(__file__).with_name('ResearchCandidateFrameMapping.py'));mapper=importlib.util.module_from_spec(spec);spec.loader.exec_module(mapper)
     frame_context=(mapper,events,timeline)
    mapper,events,timeline=frame_context;selected,proof=mapper.select_first_owned(found,events,timeline,actual_context)
    proof['Implementation']=p.pin(Path(__file__).with_name('ResearchCandidateFrameMapping.py'));proof['SourceEvents']=p.pin(eventpath);proof['OwnedTimeline']=p.pin(timelinepath)
    frame_mappings.append(proof);found=[selected]
   if len(found)!=1:
    exact_signal=by_signal.get((key[0],key[2]),[]);native_event=[]
    for actual_key,entries in observed.items():
     if actual_key[0]!=key[0] or actual_key[1]!=key[1] or actual_key[2]<=key[2]:continue
     for later,later_payload,_ in entries:
      actual_wave=value(p.get(later_payload,'Wave'))
      for event_name in ['First15Crossing','First25Crossing','FirstHalfCrossing','FirstExtension']:
       event=value(optional(actual_wave,event_name))
       if event is not None and number(p.get(event,'SourceOrdinal'))==key[2]:native_event.append(dict(SnapshotHash=p.get(later,'SnapshotHash'),ActualTriggerOrdinal=actual_key[2],NativeEvent=event_name,NativeEventOrdinal=key[2],NativeEventNs=str(number(p.get(event,'EventNs')))))
    explanation='Native first-event tuple exists at the exact expected source row, but no ITI snapshot was generated there' if native_event else 'Exact same source signal has a different/missing native DC' if exact_signal else 'No unique actual snapshot at exact source/native ordinal; no nearest matching'
    comparisons.append(dict(Identity=key,Verdict='UnexplainedMismatch' if found or exact_signal or native_event else 'NotQualifiedForScope',Explanation=explanation,ActualMatches=len(found),ExactSignalDifferentNativeEvidence=exact_signal,LaterExactNativeEventEvidence=native_event));continue
   snap,payload,selection=found[0];fields=[]
   def check(name,expected,actual,known_null=False,explanation=None):
    verdict='ExactMatch' if expected is None and actual is None and known_null else 'NotQualifiedForScope' if actual is None else 'ExactMatch' if expected==actual else 'UnexplainedMismatch'
    fields.append(dict(Field=name,Expected=None if expected is None else str(expected),Actual=None if actual is None else str(actual),Verdict=verdict,Explanation=explanation))
   cut=value(p.get(snap,'ObservationCut'));raw.seek((key[2]-1)*12);signal_ns,q=struct.unpack('<qi',raw.read(12));check('Source.SignalNs',signal_ns,number(p.get(cut,'SignalCreatedNs')));raw.seek((key[1]-1)*12);dc_ns,dc_q=struct.unpack('<qi',raw.read(12));actual_dc=value(p.get(value(p.get(payload,'Wave')),'Dc'));check('Source.DCNs',dc_ns,number(p.get(actual_dc,'EventNs')));check('Source.DCPrice',p.Decimal(dc_q)/4,number(p.get(actual_dc,'Price')))
   pressure=value(p.get(payload,'Pressure'));history=value(p.get(payload,'History'));expected_pressure=p.get(candidate,'Pressure')
   qualified=value(p.get(pressure,'Qualification'))=='Qualified' if pressure else None
   hflag=value(optional(history,'Qualified')) if history else None;history_qualified=optional(hflag,'Value') if hflag else None
   check('Pressure.Qualified',p.get(expected_pressure,'Qualified'),qualified)
   check('Pressure.HistoryQualified',p.get(expected_pressure,'HistoryQualified'),history_qualified)
   for name,actualname in [('Activity','Activity'),('Efficiency','Efficiency'),('GapVolumeShare','GapVolumeShare'),('CoverageSeconds','BaselineUsableSeconds'),('MaximumSourceNs','MaximumSourceNs')]:
    e=p.get(expected_pressure,name);check('Pressure.'+name,None if e is None else p.Decimal(str(e)),number(p.get(pressure,actualname)) if pressure else None,qualified is False)
   severity=p.get(expected_pressure,'FailureSeverity');check('Pressure.FailureSeverity',None if severity is None else p.Decimal(str(severity)),number(p.get(history,'FailureSeverity')) if history else None,history_qualified is False)
   assessment=optional(selection,'CandidateAssessment') if selection else None
   checks=p.get(assessment,'Checks') if assessment else [];outcomes=[c for c in checks if p.get(c,'RuleCode')=='TS.PRESSURE_OUTCOME']
   keep=reason=None
   if len(outcomes)==1:
    outcome=p.get(outcomes[0],'Actual');mapped=p.get(outcome,'Value') if optional(outcome,'Type')=='Map' else {};keep=optional(optional(mapped,'keep'),'Value');reason=optional(optional(mapped,'reason'),'Value')
   check('Accepted',p.get(candidate,'Accepted'),keep,explanation='Exact genuine pressure outcome retained by actual pipeline; no recomputation or inferred group arbitration.')
   check('Reason',p.get(candidate,'Reason'),reason,explanation='Missing affirmative outcome remains unqualified; never inferred from final PnL or recomputed pressure rules.')
   verdict='UnexplainedMismatch' if any(f['Verdict']=='UnexplainedMismatch' for f in fields) else 'NotQualifiedForScope' if any(f['Verdict']=='NotQualifiedForScope' for f in fields) else 'ExactMatch'
   comparisons.append(dict(Identity=key,SnapshotHash=p.get(snap,'SnapshotHash'),ActualSelectionReason=optional(selection,'ReasonCode') if selection else None,Fields=fields,FirstDivergence=next((f for f in fields if f['Verdict']!='ExactMatch'),None),Verdict=verdict))
 verdict='UnexplainedMismatch' if any(c['Verdict']=='UnexplainedMismatch' for c in comparisons) else 'NotQualifiedForScope' if not comparisons or any(c['Verdict']=='NotQualifiedForScope' for c in comparisons) else 'ExactMatch'
 report=dict(Contract='ResearchCandidateComparisonResult.v1',ObservableCandidateFieldsParity=verdict,FullPipelineLegacyParity='NotQualifiedForScope',ComparisonScope='AvailableSavedThreePolicyCandidateFieldsOnly',SourceFrameMappings=frame_mappings,Comparisons=comparisons,FirstDivergence=next((c for c in comparisons if c['Verdict']!='ExactMatch'),None),Inputs=m,OriginalFullPerItiTraceAbsent=True,OriginalMorningBearCandidateTraceAbsent=True,FinancialEffects=False,StrategyRulesRecomputed=False,NoNearestTimeMatching=True,ExpectedReferencesChanged=False)
 with Path(new_report).open('x',encoding='utf8') as f:json.dump(report,f,indent=2)
 return report
if __name__=='__main__':
 if len(sys.argv)!=3:raise SystemExit('usage: <pinned-candidate-input.json> <NEW-report.json>')
 result=compare(sys.argv[1],sys.argv[2]);print(json.dumps(dict(Verdict=result['ObservableCandidateFieldsParity'],Candidates=len(result['Comparisons']),Report=str(Path(sys.argv[2]).resolve())),indent=2));raise SystemExit(0 if result['ObservableCandidateFieldsParity']=='ExactMatch' else 2)


