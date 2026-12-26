"""Offline corpus reviewer. Runtime never consumes references. New output only."""
import argparse,collections,importlib.util,json,pathlib,subprocess,ast,statistics,math
ROOT=pathlib.Path(__file__).resolve().parents[2]
def module(name,file):
 s=importlib.util.spec_from_file_location(name,ROOT/'tools/backtesting'/file);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
readiness_predicate=module('readiness_predicate','ResearchSourceReadiness.py')
p=module('projection','Prepare-ResearchTradeComparison.py');c=module('candidates','Compare-ResearchCandidates.py')
FIVE={'RegimeDiscovery','MarketCondition','TradeSelection','OrderComposition','RiskManagement'}
FOUR={'MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension'}
def save(path,obj):
 with pathlib.Path(path).open('x',encoding='utf8') as f:json.dump(obj,f,indent=2)
 return p.pin(path)
def workflow(session):
 paths=[x for x in [session/'workflow.ndjson',session/'workflow.ndjson.gz'] if x.exists()]
 if len(paths)!=1:raise ValueError('Exactly one sealed workflow stream required')
 return paths[0]
def readback(session,readiness_profile=None):
 summary=p.load(session/'summary.json');health=p.load(session/'health.json');execution=p.load(session/'execution.json');queue=p.load(session/'entry-dispatch-final.json')
 assert execution['completeFlat'] and execution['tail']['row']==summary['rows'] and not execution['financialActionsPerformed']
 assert health['missingDecisions']==0 and not health['financialEffectsObserved']
 source_input=p.load(session/'session-input.json');primary=source_input.get('tradeCsv') or source_input['raw12']
 source_sha=source_input['scope']['tradesSha256'];assert source_sha==p.get(primary,'Sha256');p.readpin(primary)
 readiness_records=[];decision_ids=set()
 assert queue['joined'] and queue['status']['joined'] and queue['status']['ownedBatches']==queue['status']['declaredBytes']==0
 assert all(queue['status'][k]==0 for k in ['failed','rejected','expired'])
 events=[json.loads(l) for l in (session/'source-events.ndjson').open()];eventids={e['groupId'] for e in events};assert len(eventids)==len(events)==summary['groups']
 accepted={t['snapshotHash']:t for t in execution['trades']};clocks={}
 reference=p.load(ROOT/'.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json')['PlusMorningBear']
 groups=set();fingerprints=set();records=0;order={k:i for i,k in enumerate(['MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension'])}
 with p.open_workflow(workflow(session)) as stream:
  for line in stream:
   assert len(line)<=16*1024*1024
   body=json.loads(line)['actual'];snaps=body['snapshots'];decisions=body['decisions'];assert len(snaps)==4 and len(decisions)==20 and not body['financialActionsPerformed']
   ids={s['identity']['groupId'] for s in snaps};assert len(ids)==1;gid=next(iter(ids));assert gid not in groups;groups.add(gid)
   assert {s['identity']['strategyCode'] for s in snaps}==FOUR
   for snap in snaps:
    if snap['snapshotHash'] in accepted:
     t=accepted[snap['snapshotHash']];code=t['strategyCode'];legacy=next((x for x in reference if x['Date']==t['date'] and x['Contract']==t['contract'] and p.STRATEGIES[x['Branch']]==code and x['DCRow']==t['signalDcRow'] and x['SignalRow']==t['signalRow']),None);actual_clock=snap[code[0].lower()+code[1:]]['value']['wave']['value']['clockId']['value'];assert legacy is None or actual_clock==legacy['Clock'];clocks[snap['snapshotHash']]=dict(ActualClock=actual_clock,OriginalClock=None if legacy is None else legacy['Clock'],Verdict='UnmatchedActualOpportunity' if legacy is None else 'ExactMatch')
    ds=[d for d in decisions if d['identity']==snap['identity'] and d['snapshotHash']==snap['snapshotHash']]
    assert len(ds)==5 and {d['operator'] for d in ds}==FIVE
    assert all(d['executionStatus']=='Evaluated' and d['businessDecision'] not in ['ConfigurationUnavailable','NoDecision'] and isinstance(d['reasonCode'],str) and d['reasonCode'].strip() and isinstance(d['explanation'],str) and d['explanation'].strip() for d in ds)
    for d in ds:
     assert d['decisionId'] not in decision_ids;decision_ids.add(d['decisionId'])
     if d['businessDecision']=='InputUnavailable':
      assert readiness_profile is not None
      evidence=readiness_predicate.classify(snap,d,source_sha);assert evidence is not None
      readiness_records.append(evidence)
   records+=len(decisions);fingerprints.add('/'.join(s['snapshotHash'] for s in sorted(snaps,key=lambda s:order[s['identity']['strategyCode']])))
 assert set(clocks)==set(accepted)
 assert groups==eventids and records==health['operatorDecisions']==20*len(groups) and health['snapshots']==4*len(groups)
 timeline=collections.defaultdict(list);active=maximum=0
 for line in (session/'entry-dispatch-timeline.ndjson').open():
  e=json.loads(line);timeline[e['SourceKey']].append(e)
  if e['Phase']=='DispatchStarted':active+=1;maximum=max(maximum,active);assert active==1
  if e['Phase']=='DispatchFinished':active-=1;assert active==0
  if e['Phase']=='WorkerCompletionObserved':assert e['Detail']['Disposition']=='Completed' and e['Detail']['FailureCategory'] is None
 assert active==0 and maximum==(1 if groups else 0) and len(timeline)==len(groups)
 for phases in timeline.values():
  assert collections.Counter(e['Phase'] for e in phases)==collections.Counter(['CapturedFourBeforeEnqueue','Enqueued','DispatchStarted','DispatchFinished','WorkerCompletionObserved','ReplayBarrierCompleted'])
  captured=next(e for e in phases if e['Phase']=='CapturedFourBeforeEnqueue');assert captured['Fingerprint'] in fingerprints and captured['Sequence']<next(e for e in phases if e['Phase']=='DispatchStarted')['Sequence']
 assert health['technicalStops']==len(readiness_records)
 if readiness_profile is not None:
  typed_path=session/'source-readiness-qualification.json';typed=p.load(typed_path)
  assert typed['executionQualified'] and typed['unexpectedTechnicalStops']==0 and typed['missingDecisions']==0
  assert typed['rawTechnicalStops']==health['technicalStops']==typed['expectedSourceUnavailableRecords']==len(readiness_records)
  assert p.get(typed['profile'],'Sha256')==p.get(readiness_profile,'Sha256')
  actual_by_id={r['DecisionId']:r for r in readiness_records};typed_by_id={r['decisionId']:r for r in typed['records']}
  assert len(typed_by_id)==len(typed['records']) and actual_by_id.keys()==typed_by_id.keys()
  for key,e in actual_by_id.items():
   t=typed_by_id[key]
   assert t['snapshotHash']==e['SnapshotHash'] and t['identity']==e['Identity'] and t['rawSourceSha256']==source_sha
   assert t['absentEmaSeeds']==['EMA'+str(n) for n in e['MissingSeedPeriods']]
   assert all(t[k]==e[v] for k,v in [('barEndNs','BarEndNs'),('publishedNs','PublishedNs'),('knowledgeCutNs','KnowledgeCutNs'),('sourceOrdinal','SourceOrdinal')])
   assert len(t['rawDecisionSha256'])==64 and t['capturedValid'] is True and t['capturedWarm'] is False
 else:assert health['technicalStops']==0
 return dict(RawTechnicalStops=health['technicalStops'],ExpectedSourceUnavailableRecords=len(readiness_records),UnexpectedTechnicalStops=0,ReadinessRecords=readiness_records,SourceReadinessProfile=readiness_profile,RawHealth=p.pin(session/'health.json'),TypedCanonicalReadinessProof=p.pin(session/'source-readiness-qualification.json') if readiness_profile else None,Groups=len(groups),Snapshots=4*len(groups),OperatorRecords=records,AllFiveExplained=True,AcceptedOriginalClocksMatched=sum(x['Verdict']=='ExactMatch' for x in clocks.values()),AcceptedClockEvidence=clocks,MaximumInFlight=maximum,CompleteFlat=True)
def candidate_scope(partition,report):
 assert p.get(partition,'Status')=='Passed' and p.get(partition,'Mode')=='Ticks'
 if not p.get(partition,'Candidates'):
  assert not report['Comparisons']
  return 'NoSavedCandidateFieldsToCompare'
 return report['ObservableCandidateFieldsParity']
def trade_scope(projected,trade):
 if projected['LegacyTrades']==projected['ActualTrades']==0 and projected['CompleteSourceSession']:
  assert not trade['trades']
  return 'NoTradesInEitherExactRoster'
 return trade['observableResearchParity']
def legacy_coverage(decision_path,decision_sha,plan,date,contract):
 if decision_path is None:return dict(Scope='LegacyStrictComparison',Decision=None)
 pin=p.pin(decision_path)
 assert pin['sha256']==decision_sha
 d=p.load(decision_path)
 assert d['Contract']=='ResearchLegacyExclusionCoverageDecision.v1' and d['Decision']=='KeepCurrentWorkflow'
 assert d['NoRuntimeEligibilityGate'] is True
 coverage_pin=p.get(d,'Coverage');coverage=p.load(p.readpin(coverage_pin))
 assert coverage['Contract']=='ResearchReadOnlyOriginalStudyCoverage.v1' and coverage['RuntimeUseForbidden'] is True
 assert coverage['Manifest']['sha256']==p.get(p.get(d,'SourceManifest'),'Sha256')
 rows=[x for x in coverage['Sessions'] if x['PlanKey']==plan and x['Date']==date and x['Contract']==contract]
 assert len(rows)==1
 row=rows[0]
 return dict(Scope='LegacyEligibleSubset' if row['EffectiveLegacyStudyEligible'] else 'LegacyStudyExcluded',
  LegacyEvaluation=row['Scope'],Decision=pin,Coverage=p.pin(p.readpin(coverage_pin)),Evidence=row)
def review(session,output,comparator,decision=None,decision_sha=None,readiness_path=None,readiness_sha=None,reason_path=None,reason_sha=None):
 session=pathlib.Path(session).resolve();output=pathlib.Path(output).resolve();output.mkdir(exist_ok=False)
 data=p.load(session/'session-input.json');state=p.load(session/'source-state.json');qpath=ROOT/'.artifacts/sp14-reproduction/legacy-v1/qualification-receipt.json';q=p.load(qpath);archive=ROOT/'.artifacts/sp14/archive-manifest.json';members=p.get(p.load(archive),'ArchiveFiles');plan=p.get(data,'PlanKey')
 coverage=legacy_coverage(decision,decision_sha,plan,p.get(data,'ValueDate'),p.get(data,'Contract'))
 part=next(x for x in members if p.get(x,'OriginalPath').replace('\\','/').endswith('/actor-parity/'+plan+'.json'));partition=archive.parent/p.get(part,'ArchiveBlob')
 manifest=dict(Contract='ResearchTradeProjectionInput.v1',ReferenceTrades=p.pin(ROOT/'.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json'),ActualExecution=p.pin(session/'execution.json'),ActualHealth=p.pin(session/'health.json'),RawSource=p.get(data,'Raw12'),OriginalAbsentEvidence=p.get(q,'CandidateTraceInventory'),QualificationArtifact=p.pin(qpath),SessionDate=p.get(data,'ValueDate'),FuturesContract=p.get(data,'Contract'),SourceEpoch=p.get(state,'SourceEpoch'),ReasonVocabulary=p.pin(ROOT/'.artifacts/research-parity/legacy-semantic-vocabularies-v1/reason-vocabulary.json'),TargetRoles=p.pin(ROOT/'.artifacts/research-parity/legacy-semantic-vocabularies-v2/target-roles.json'),ActualWorkflow=p.pin(workflow(session)))
 if reason_path:
  reason_pin=p.pin(reason_path);assert reason_pin['sha256']==reason_sha
  manifest['ReasonVocabulary']=reason_pin
 profile=None
 if readiness_path:
  profile=p.pin(readiness_path);assert profile['sha256']==readiness_sha=='11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a'
  profile_data=p.load(readiness_path);assert profile_data['KeepWorkflowAndRawHealthUnchanged'] is True
  assert coverage['Decision'] and p.get(profile_data['CoverageDecision'],'Sha256')==p.get(coverage['Decision'],'Sha256')
 actual=readback(session,profile)
 qualification_pin=save(output/'independent-source-readiness.json',dict(Contract='ResearchIndependentSourceReadinessReadback.v1',Actual=actual,Predicate=p.pin(ROOT/'tools/backtesting/ResearchSourceReadiness.py'),CanonicalHashAssurance='Actual typed C# qualification proofs plus sealed workflow pins; Python independently checks fields, identities, source and causal receipts.'))
 raw_health=manifest['ActualHealth']
 if profile:
  derived=p.load(session/'health.json');derived['technicalStops']=actual['UnexpectedTechnicalStops']
  manifest['ActualHealth']=save(output/'comparison-health.json',derived)
 m=output/'projection-input.json';save(m,manifest);projected=p.prepare(m,output/'trade');cm=projected['ComparisonManifest'];report=output/'trade/comparison-report.json'
 run=subprocess.run(['dotnet',str(comparator),cm['path'],cm['sha256'],str(report)],capture_output=True,text=True);save(output/'comparator-process.json',dict(ExitCode=run.returncode,Stdout=run.stdout,Stderr=run.stderr))
 raw_comparison=None
 if actual['RawTechnicalStops']:
  raw_input=p.load(cm['path']);raw_input['healthArtifact']=raw_health
  raw_input_pin=save(output/'raw-health-comparison-input.json',raw_input);raw_report=output/'raw-health-comparison-report.json'
  raw_run=subprocess.run(['dotnet',str(comparator),raw_input_pin['path'],raw_input_pin['sha256'],str(raw_report)],capture_output=True,text=True)
  assert raw_run.returncode==2
  raw_comparison=p.pin(raw_report)
 trade=p.load(report)['result'];trade_disposition=trade_scope(projected,trade);candidate_manifest=dict(Contract='ResearchCandidateComparisonInput.v1',ArchiveManifest=p.pin(archive),LegacyCandidatePartition=p.pin(partition),ActualWorkflow=manifest['ActualWorkflow'],ActualSourceEvents=p.pin(session/'source-events.ndjson'),ActualDispatchTimeline=p.pin(session/'entry-dispatch-timeline.ndjson'),ActualSourceState=p.pin(session/'source-state.json'),RawSource=manifest['RawSource'],PlanKey=plan,SessionDate=manifest['SessionDate'],FuturesContract=manifest['FuturesContract'])
 candidate_input=output/'candidate-input.json';save(candidate_input,candidate_manifest);candidate=c.compare(candidate_input,output/'candidate-comparison.json')
 candidate_disposition=candidate_scope(p.load(partition),candidate)
 excluded=coverage['Scope']=='LegacyStudyExcluded'
 if excluded:assert projected['LegacyTrades']==0 and not p.get(p.load(partition),'Candidates')
 result=dict(Contract='ResearchCorpusSessionReview.v1',Session=str(session),PlanKey=plan,Date=manifest['SessionDate'],FuturesContract=manifest['FuturesContract'],Passed=excluded or ((run.returncode==0 or trade_disposition=='NoTradesInEitherExactRoster') and trade_disposition in ['ExactMatch','NoTradesInEitherExactRoster'] and candidate_disposition in ['ExactMatch','NoSavedCandidateFieldsToCompare']),LegacyComparisonCoverage=coverage,RawHealth=raw_health,RawHealthComparisonReport=raw_comparison,ComparisonHealth=manifest['ActualHealth'],ReadinessQualification=qualification_pin,RawStrictHealthVerdict='NotQualifiedForScope' if actual['RawTechnicalStops'] else 'ExactMatch',ObservableResearchParity=trade['observableResearchParity'],TradeScope=trade_disposition,CandidateParity=candidate['ObservableCandidateFieldsParity'],CandidateScope=candidate_disposition,FullPipelineLegacyParity='NotQualifiedForScope',Actual=actual,RawSource=manifest['RawSource'],SessionInput=p.pin(session/'session-input.json'),TradeReport=p.pin(report),CandidateReport=p.pin(output/'candidate-comparison.json'),Execution=p.pin(session/'execution.json'),Reviewer=p.pin(__file__),NoFinancialEffects=True)
 save(output/'session-review.json',result);return result

def aggregate(manifest_path,review_paths,new_output):
 manifest=p.load(manifest_path);inputs=p.get(manifest,'Sessions');reviews=[p.load(x) for x in review_paths];assert len(reviews)==len(inputs)==499
 keys=[(r['PlanKey'],r['Date'],r['FuturesContract']) for r in reviews];assert len(set(keys))==499 and set(keys)=={(p.get(s,'PlanKey'),p.get(s,'ValueDate'),p.get(s,'Contract')) for s in inputs}
 original_path=ROOT/'.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json';expected=p.load(original_path)['PlusMorningBear'];observed=[];vocab=p.load(ROOT/'.artifacts/research-parity/legacy-semantic-vocabularies-v1/reason-vocabulary.json')['Pairs']
 for r in reviews:
  item=next(s for s in inputs if p.get(s,'PlanKey')==r['PlanKey']);assert p.readpin(r['RawSource'])==p.readpin(p.get(item,'Raw12'))
  for t in p.load(p.readpin(r['Execution']))['trades']:
   observed.append(dict(Date=t['date'],EntryRow=t['entryRow'],ExitRow=t['exitRow'],SignalRow=t['signalRow'],Gross=t['gross'],Costs=t['costs'],Net=t['net'],Min=t['min'],Max=t['max'],LocalDrawdown=t['localDrawdown'],Reason=vocab[t['reason']],Fraction=t['entryFraction'],Strategy=t['strategyCode'],CoverageScope=r['LegacyComparisonCoverage']['Scope']))
 # Execute ONLY the frozen original pure statistics function AST, not its module/imports or trading code.
 source=ROOT/'.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/iti-dynamic-entry-geometry-v1/common.py';assert p.pin(source)['sha256']=='6e655e17848b4f8c5ed48225fa0b6ffb0397a84b52464ef931f5e72d3cb6e4b8';assert len(expected)==428;tree=ast.parse(source.read_text());fn=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='stats');namespace=dict(collections=collections,statistics=statistics,math=math);exec(compile(ast.Module(body=[fn],type_ignores=[]),str(source),'exec'),namespace)
 assert all(p.get(r['Actual']['SourceReadinessProfile'],'Sha256')=='11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a' for r in reviews)
 decision_pins=[r['LegacyComparisonCoverage']['Decision'] for r in reviews]
 assert all(x is not None for x in decision_pins)
 assert len({p.get(x,'Sha256') for x in decision_pins})==1
 decision=p.load(p.readpin(decision_pins[0]))
 coverage=p.load(p.readpin(decision['Coverage']))
 assert coverage['Manifest']['sha256']==p.pin(manifest_path)['sha256']
 eligible_days=sorted(x['Date'] for x in coverage['Sessions'] if x['EffectiveLegacyStudyEligible'])
 excluded_days=sorted(x['Date'] for x in coverage['Sessions'] if not x['EffectiveLegacyStudyEligible'])
 assert len(eligible_days)==482 and len(excluded_days)==17
 assert not any(t['Date'] in excluded_days for t in expected)
 days=sorted(p.get(s,'ValueDate') for s in inputs)
 eligible_actual=[t for t in observed if t['Date'] in eligible_days]
 excluded_actual=[t for t in observed if t['Date'] in excluded_days]
 left=namespace['stats'](expected,eligible_days)
 right=namespace['stats'](eligible_actual,eligible_days)
 per_strategy={code:dict(Expected=namespace['stats']([t for t in expected if p.STRATEGIES[t['Branch']]==code],eligible_days),
  ActualLegacyEligibleSubset=namespace['stats']([t for t in eligible_actual if t['Strategy']==code],eligible_days),
  All499Current=namespace['stats']([t for t in observed if t['Strategy']==code],days)) for code in sorted(FOUR)}
 source_unavailable=sum(r['Actual']['ExpectedSourceUnavailableRecords'] for r in reviews)
 raw_technical=sum(r['Actual']['RawTechnicalStops'] for r in reviews)
 unexpected=sum(r['Actual']['UnexpectedTechnicalStops'] for r in reviews)
 assert raw_technical==source_unavailable+unexpected and unexpected==0
 parity=left==right and all(x['Expected']==x['ActualLegacyEligibleSubset'] for x in per_strategy.values())
 result=dict(Contract='ResearchFull499ObservableReview.v2',Passed=all(r['Passed'] for r in reviews) and parity,
  LegacyEligibleSubsetParity='ExactMatch' if parity else 'UnexplainedMismatch',
  All499CurrentWorkflowResults=('EvaluatedWithSourceUnavailable' if source_unavailable else 'Healthy') if all(r['Passed'] for r in reviews) else 'Failed',
  RawTechnicalStops=raw_technical,ExpectedSourceUnavailableRecords=source_unavailable,UnexpectedTechnicalStops=unexpected,
  SourceUnavailableSessionDates=[r['Date'] for r in reviews if r['Actual']['ExpectedSourceUnavailableRecords']],
  RawHealthNotQualifiedSessions=[r['Date'] for r in reviews if r['Actual']['RawTechnicalStops']],
  SessionCount=499,LegacyEligibleSessions=len(eligible_days),LegacyExcludedSessions=len(excluded_days),
  ExpectedLegacyTrades=len(expected),ActualLegacyEligibleTrades=len(eligible_actual),ActualAll499Trades=len(observed),
  ExpectedStatistics=left,ActualLegacyEligibleStatistics=right,
  All499CurrentStatistics=namespace['stats'](observed,days),
  LegacyExcludedCurrentStatistics=namespace['stats'](excluded_actual,excluded_days),
  LegacyExcludedDates=excluded_days,LegacyExcludedActualTrades=excluded_actual,
  PerStrategyStatistics=per_strategy,OriginalStatisticsSource=p.pin(source),Manifest=p.pin(manifest_path),
  CoverageDecision=decision_pins[0],Coverage=decision['Coverage'],SessionReviews=[p.pin(x) for x in review_paths],
  StrategyCounts=dict(collections.Counter(t['Strategy'] for t in observed)),
  FullPipelineLegacyParity='NotQualifiedForScope',
  Excluded=['Original complete intermediate traces absent','Additional MorningBear experiment/monitor diagnostics remain outside prior scope'],
  NoClaimAll499EconomicsEqualOriginalReference=True,ContinuousProductionFinancialStateQualified=False,FinancialEffects=False)
 save(new_output,result);return result
if __name__=='__main__':
 a=argparse.ArgumentParser();sub=a.add_subparsers(dest='mode',required=True);one=sub.add_parser('session');one.add_argument('session');one.add_argument('new_output');one.add_argument('--coverage-decision');one.add_argument('--coverage-decision-sha');one.add_argument('--source-readiness-profile');one.add_argument('--source-readiness-sha');one.add_argument('--reason-vocabulary');one.add_argument('--reason-vocabulary-sha');one.add_argument('--comparator',default=str(ROOT/'.artifacts/research-parity/comparison-cli-v4/ResearchLifecycleComparison.dll'));allp=sub.add_parser('aggregate');allp.add_argument('manifest');allp.add_argument('review_list');allp.add_argument('new_output');args=a.parse_args()
 result=review(args.session,args.new_output,args.comparator,args.coverage_decision,args.coverage_decision_sha,args.source_readiness_profile,args.source_readiness_sha,args.reason_vocabulary,args.reason_vocabulary_sha) if args.mode=='session' else aggregate(args.manifest,p.load(args.review_list),args.new_output)
 print(json.dumps({k:v for k,v in result.items() if k in ['Contract','Passed','SessionCount','ExpectedTrades','ActualTrades','ObservableResearchParity','CandidateParity']}));raise SystemExit(0 if result['Passed'] else 2)
