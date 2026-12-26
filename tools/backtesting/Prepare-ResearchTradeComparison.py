"""Read-only exact-source projection into the existing C# parity comparator."""
import json,hashlib,struct,sys,re,gzip
from pathlib import Path
from decimal import Decimal

def open_workflow(path):
 p=Path(path)
 return gzip.open(p,'rt',encoding='utf-8-sig') if p.suffix=='.gz' else p.open(encoding='utf-8-sig')

def load(p):
 def unique(items):
  d={}
  for k,v in items:
   if k in d:raise ValueError('duplicate JSON key: '+k)
   d[k]=v
  return d
 return json.loads(Path(p).read_text(encoding='utf-8-sig'),object_pairs_hook=unique)
def get(d,k):
 keys=[x for x in d if x.lower()==k.lower()]
 if len(keys)!=1:raise ValueError('required unique property: '+k)
 return d[keys[0]]
def pin(path):
 p=Path(path).resolve();h=hashlib.sha256()
 with p.open('rb') as f:
  for b in iter(lambda:f.read(1024*1024),b''):h.update(b)
 return dict(path=str(p),bytes=p.stat().st_size,sha256=h.hexdigest())
def readpin(p):
 actual=pin(get(p,'Path'))
 if actual['bytes']!=get(p,'Bytes') or actual['sha256']!=get(p,'Sha256'):raise ValueError('input pin mismatch')
 return Path(actual['path'])
def number(v):return str(Decimal(str(v)))
def field(kind,v):return dict(kind=kind,value=number(v) if not isinstance(v,str) else v)
def layer(stage,hash,fields):return dict(stage=stage,evidenceSha256=hash,fields=fields)
STRATEGIES={'MorningBull':'MorningBull','MorningBearATR10DD2000':'MorningBear','AfternoonBull':'AfternoonBullFade','AfternoonBearExtension':'AfternoonBearExtension','EarlyBearExtension':'AfternoonBearExtension','LateBearExtension':'AfternoonBearExtension'}
def validate_reason_vocabulary(vocabulary):
 vocabulary_source=readpin(get(vocabulary,'Source'));code=vocabulary_source.read_text(encoding='utf-8-sig');pairs=get(vocabulary,'Pairs')
 if not pairs or len(pairs)>16:raise ValueError('bounded original reason vocabulary required')
 for actual_reason,legacy_reason in pairs.items():
  if actual_reason=='PLAN.ES_DAILY.TRAILING_DRAWDOWN' and legacy_reason=='Drawdown' and get(vocabulary,'Contract')=='ResearchLegacyReasonVocabulary.v2':
   binding=get(vocabulary,'CashDrawdownBinding');original=readpin(get(binding,'Original')).read_text(encoding='utf-8-sig');current=readpin(get(binding,'Current')).read_text(encoding='utf-8-sig');start=readpin(get(binding,'TypedStart')).read_text(encoding='utf-8-sig')
   if get(binding,'OriginalBudgetCents')!=200000 or get(binding,'ActualPreparedCashUsdRequired')!=2000 or get(binding,'ActualProtectionKind')!='CashDrawdownNativeDown':raise ValueError('cash drawdown vocabulary policy mismatch')
   if 'peaks-marks>=200000' not in original or "reason='Drawdown'if hit" not in original or "hit=variant=='DD2000'" not in original:raise ValueError('original cash high-water branch absent')
   if 'MaximumUsd: 2000m' not in current or 'cash.MaximumUsd - cash.OpeningCostsUsd - cash.PeakMarkedPnl' not in current or 'cash is null ? "PLAN.ES_DAILY.TRAILING_STOP" : "PLAN.ES_DAILY.TRAILING_DRAWDOWN"' not in current:raise ValueError('normal cash drawdown branch absent')
   if 'morningBear ? new EsDailyCashDrawdown' not in start:raise ValueError('normal cash protection handoff absent')
   continue
  if not re.search('"'+re.escape(actual_reason)+'"'+r'\s*=>\s*'+'"'+re.escape(legacy_reason)+'"',code):raise ValueError('reason pair absent from pinned original source')

def prepare(manifest_path,new_dir):
 m=load(manifest_path)
 if get(m,'Contract')!='ResearchTradeProjectionInput.v1':raise ValueError('projection contract')
 output=Path(new_dir).resolve();output.mkdir(exist_ok=False)
 refpath=readpin(get(m,'ReferenceTrades'));actualpath=readpin(get(m,'ActualExecution'));healthpath=readpin(get(m,'ActualHealth'));sourcepath=readpin(get(m,'RawSource'));absencepath=readpin(get(m,'OriginalAbsentEvidence'));qualification=readpin(get(m,'QualificationArtifact'))
 vocabulary=None;vocabulary_pin=None
 if any(k.lower()=='reasonvocabulary' for k in m):
  vocabulary_path=readpin(get(m,'ReasonVocabulary'));vocabulary_pin=pin(vocabulary_path);vocabulary=load(vocabulary_path)
  if get(vocabulary,'Contract') not in ['ResearchLegacyReasonVocabulary.v1','ResearchLegacyReasonVocabulary.v2']:raise ValueError('reason vocabulary contract')
  validate_reason_vocabulary(vocabulary)
 target_roles=None;target_roles_pin=None
 cash_policy=None
 if any(k.lower()=='targetroles' for k in m):
  target_path=readpin(get(m,'TargetRoles'));target_roles_pin=pin(target_path);target_roles=load(target_path)
  if get(target_roles,'Contract')!='ResearchLegacyTargetRoles.v1':raise ValueError('target role contract')
  sources=[readpin(s).read_text(encoding='utf-8-sig') for s in get(target_roles,'Sources')]
  if len(sources)!=2 or 'target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0' not in sources[0] or 'EsDailyPolicyIds.Morning => frame.BullExtension' not in sources[1]:raise ValueError('pinned original entry-guard/native-exit semantics required')
  if any(k.lower()=='cashdrawdownpolicy' for k in target_roles):
   cash_policy=get(target_roles,'CashDrawdownPolicy');code=readpin(get(cash_policy,'Source')).read_text(encoding='utf-8-sig')
   if get(cash_policy,'StopVariant')!='DD2000' or get(cash_policy,'Usd')!=2000 or 'FrozenParameters=[2000]' not in code or 'peaks-marks>=200000' not in code or 'Distance=None' not in code:raise ValueError('original frozen DD2000 cash policy required')
 date=get(m,'SessionDate');contract=get(m,'FuturesContract');epoch=get(m,'SourceEpoch');sourcepin=pin(sourcepath);sourcehash=sourcepin['sha256']
 if sourcepin['bytes']%12:raise ValueError('raw12 geometry')
 q=load(qualification)
 if get(q,'Contract')!='FourStrategyLegacyResearchBaselineQualification.v1' or get(q,'CombinedTrades')!=428 or not get(q,'OriginalInputsAndReferencesUnchanged'):raise ValueError('frozen baseline qualification required')
 invocation=load(readpin(get(q,'Invocation')));members=get(invocation,'Materialized')
 for artifact in [sourcepin,pin(refpath)]:
  if not any(get(x,'Sha256')==artifact['sha256'] and get(x,'Bytes')==artifact['bytes'] for x in members):raise ValueError('artifact is outside independently frozen baseline roster')
 if pin(readpin(get(q,'CandidateTraceInventory')))!=pin(absencepath):raise ValueError('original absence proof must be exact independently inventoried artifact')
 rows=sourcepin['bytes']//12;actual=load(actualpath);health=load(healthpath)
 if get(actual,'FinancialActionsPerformed') or not get(actual,'ResearchSimulationOnly'):raise ValueError('research-only output required')
 expected=[t for t in get(load(refpath),'PlusMorningBear') if get(t,'Date')==date and get(t,'Contract')==contract]
 observed=get(actual,'Trades')
 proof={'contract':'ResearchExactSourceRowMapping.v1','savedLegacyOrdinalConvention':'OneBased: archived generator indexes raw[Row-1]','physicalRawIndexConvention':'ZeroBased+1 only for direct raw-reader index','source':sourcepin,'reference':pin(refpath),'actual':pin(actualpath),'reasonVocabulary':vocabulary_pin,'targetRoles':target_roles_pin,'rawExitReasons':[],'rawTargetRoles':[],'checks':[]}
 with sourcepath.open('rb') as raw:
  def row(ordinal):
   if not isinstance(ordinal,int) or ordinal<1 or ordinal>rows:raise ValueError('one-based source ordinal out of bounds')
   raw.seek((ordinal-1)*12);ns,q=struct.unpack('<qi',raw.read(12));return ns,Decimal(q)/4
  def checked(t,is_actual):
   if get(t,'Date')!=date or get(t,'Contract')!=contract:raise ValueError('actual trade outside exact scope')
   if is_actual and get(t,'SourceEpoch')!=epoch:raise ValueError('actual source epoch mismatch')
   dc=get(t,'SignalDcRow' if is_actual else 'DCRow');signal=get(t,'SignalRow')
   dc_ns,dc_price=row(dc);signal_ns,signal_price=row(signal)
   if signal_ns!=get(t,'SignalNs'):raise ValueError('original signal timestamp mismatch')
   if not is_actual and dc_ns!=get(t,'DCNs'):raise ValueError('original DC timestamp mismatch')
   for point in ['Entry','Exit']:
    ns,price=row(get(t,point+'Row'))
    if ns!=get(t,point+'Ns') or price!=Decimal(str(get(t,point+'Price'))):raise ValueError('original '+point+' row/time/tick price mismatch')
   proof['checks'].append(dict(side='Actual' if is_actual else 'Reference',dcRow=dc,dcNs=dc_ns,signalRow=signal,signalNs=signal_ns,signalPrice=str(signal_price),entryRow=get(t,'EntryRow'),exitRow=get(t,'ExitRow')))
   return dc,signal,dc_ns,signal_price
  verified_expected=[(t,checked(t,False)) for t in expected];verified_actual=[(t,checked(t,True)) for t in observed]
 def save(name,value):
  p=output/name
  with p.open('x',encoding='utf8') as f:json.dump(value,f,indent=2)
  return pin(p)
 if vocabulary:
  pairs=get(vocabulary,'Pairs')
  for is_actual,trades in [(False,expected),(True,observed)]:
   for trade in trades:
    raw_reason=get(trade,'Reason')
    if raw_reason in ['Drawdown','PLAN.ES_DAILY.TRAILING_DRAWDOWN']:
     strategy=get(trade,'StrategyCode') if is_actual else STRATEGIES[get(trade,'Branch')]
     if strategy!='MorningBear' or cash_policy is None:raise ValueError('cash drawdown reason on unsupported strategy or unqualified model')
    semantic=pairs.get(raw_reason) if is_actual else raw_reason if raw_reason in pairs.values() else None
    if semantic is None:raise ValueError('exit reason not qualified by original pinned vocabulary: '+str(raw_reason))
    proof['rawExitReasons'].append(dict(side='Actual' if is_actual else 'Reference',signalRow=get(trade,'SignalRow'),raw=raw_reason,semantic=semantic))
 if target_roles:
  for is_actual,trades in [(False,expected),(True,observed)]:
   for trade in trades:
    strategy=get(trade,'StrategyCode') if is_actual else STRATEGIES[get(trade,'Branch')];raw=get(trade,'Target')
    entry=get(trade,'LogicalEntryTarget') if is_actual else raw if strategy in ['MorningBull','AfternoonBullFade'] else None
    fixed=get(trade,'BrokerFixedExitTarget') if is_actual else raw if strategy in ['AfternoonBullFade','AfternoonBearExtension'] else None
    proof['rawTargetRoles'].append(dict(side='Actual' if is_actual else 'Reference',strategy=strategy,signalRow=get(trade,'SignalRow'),originalTarget=raw,logicalEntryTarget=entry,brokerFixedExitTarget=fixed,brokerAuthorityClaimed=False))
 actual_cash={};proof['cashDrawdownProtectionRoles']=[]
 if cash_policy and any(get(t,'StrategyCode')=='MorningBear' for t in observed):
  workflow=readpin(get(m,'ActualWorkflow'));proof['actualPreparedWorkflow']=pin(workflow);wanted={get(t,'SnapshotHash'):t for t in observed if get(t,'StrategyCode')=='MorningBear'}
  with open_workflow(workflow) as f:
   for line in f:
    if len(line)>16*1024*1024:raise ValueError('bounded actual workflow group required')
    group=json.loads(line)
    for item in get(group,'Prepared'):
     instruction=get(item,'Instruction');snapshot_hash=get(instruction,'SnapshotHash')
     if snapshot_hash not in wanted:continue
     if snapshot_hash in actual_cash:raise ValueError('actual cash drawdown instruction is not unique')
     if get(instruction,'CandidateId')!=get(wanted[snapshot_hash],'CandidateId') or get(instruction,'ProtectionKind')!='CashDrawdownNativeDown' or get(get(item,'Risk'),'BusinessDecision')!='RiskApproved':raise ValueError('actual prepared cash policy identity required')
     amount=get(instruction,'DrawdownUsd')
     if amount is None:raise ValueError('actual prepared DrawdownUsd is missing')
     actual_cash[snapshot_hash]=Decimal(str(amount));proof['cashDrawdownProtectionRoles'].append(dict(snapshotHash=snapshot_hash,actualNominalPointDistance=get(wanted[snapshot_hash],'TrailDistance'),originalPointDistance=None,originalPointDistanceState='NotApplicableToCashDrawdown',expectedCashDrawdownUsd=get(cash_policy,'Usd'),actualCashDrawdownUsd=amount,actualPrepared=item))
  if set(actual_cash)!=set(wanted):raise ValueError('actual prepared DrawdownUsd readback missing')
 proofpin=save('source-mapping-proof.json',proof);expectedhash=pin(refpath)['sha256'];actualhash=pin(actualpath)['sha256']
 mappings=[]
 def project(verified,is_actual):
  cumulative=Decimal(0);result=[]
  for t,(dc,signal,dc_ns,signal_price) in sorted(verified,key=lambda pair:(get(pair[0],'ExitRow'),get(pair[0],'SignalRow'))):
   strategy=get(t,'StrategyCode') if is_actual else STRATEGIES[get(t,'Branch')]
   cumulative+=Decimal(str(get(t,'Net')))
   common=dict(sourceSha256=sourcehash,mode='Ticks',session=date,contract=contract,strategy=strategy)
   if is_actual:op=dict(common,opportunityKey=get(t,'SnapshotHash'),nativeDcOrdinal=dc,nativeSignalOrdinal=signal,snapshotHash=get(t,'SnapshotHash'))
   else:
    op=dict(common,offerId=get(t,'OfferID'),dcSourceRow=dc,signalSourceRow=signal)
    mappings.append(dict(common,version=1,legacyDcRow=dc,legacySignalRow=signal,nativeDcOrdinal=dc,nativeSignalOrdinal=signal,mappingEvidenceSha256=proofpin['sha256']))
   source={k:field('DiscreteIdentity',v) for k,v in [('SourceSha256',sourcehash),('Date',date),('Contract',contract),('Mode','Ticks')]}
   source.update(DCRow=field('SourceOrdinal',dc),SignalRow=field('SourceOrdinal',signal),DCNs=field('SourceTimeNs',dc_ns),SignalNs=field('SourceTimeNs',get(t,'SignalNs')),SignalPrice=field('TickPrice',str(signal_price)))
   opportunity=dict(Strategy=field('DiscreteIdentity',strategy),DCRow=field('SourceOrdinal',dc),SignalRow=field('SourceOrdinal',signal),Direction=field('Quantity',get(t,'Direction')),LockedThreshold=field('NumericalDiagnostic',get(t,'LockedThreshold' if is_actual else 'Threshold')))
   fills={k:field(kind,get(t,k)) for k,kind in [('EntryRow','SourceOrdinal'),('EntryNs','SourceTimeNs'),('EntryPrice','TickPrice'),('ExitRow','SourceOrdinal'),('ExitNs','SourceTimeNs'),('ExitPrice','TickPrice'),('Gross','ExactMoney'),('Costs','ExactMoney'),('Net','ExactMoney')]}
   fraction=get(t,'EntryFraction' if is_actual else 'Fraction')
   opportunity['EntryFractionPresent']=field('DiscreteIdentity','false' if fraction is None else 'true')
   if fraction is not None:opportunity['EntryFraction']=field('NumericalDiagnostic',fraction)
   target=get(t,'Target')
   reason=get(t,'Reason');reason=get(vocabulary,'Pairs')[reason] if vocabulary and is_actual else reason
   trade=dict(Reason=field('DiscreteIdentity',reason),TargetPresent=field('DiscreteIdentity','false' if target is None else 'true'))
   if cash_policy and strategy=='MorningBear':
    if not is_actual and (get(t,'StopVariant')!=get(cash_policy,'StopVariant') or get(t,'Distance') is not None):raise ValueError('original cash drawdown distance role conflict')
    trade['PointTrailDistanceApplicability']=field('DiscreteIdentity','NotApplicableToCashDrawdown')
    trade['CashDrawdownUsd']=field('ExactMoney',actual_cash[get(t,'SnapshotHash')] if is_actual else get(cash_policy,'Usd'))
   else:trade['TrailDistance']=field('NumericalDiagnostic',get(t,'TrailDistance' if is_actual else 'Distance'))
   if target is not None:trade['Target']=field('NumericalDiagnostic',target)
   if target_roles:
    del trade['TargetPresent'];trade.pop('Target',None)
    roles=next(r for r in proof['rawTargetRoles'] if r['side']==('Actual' if is_actual else 'Reference') and r['signalRow']==signal and r['strategy']==strategy)
    for name,key in [('LogicalEntryTarget','logicalEntryTarget'),('BrokerFixedExitTarget','brokerFixedExitTarget')]:
     value=roles[key];trade[name+'Present']=field('DiscreteIdentity','false' if value is None else 'true')
     if value is not None:trade[name]=field('NumericalDiagnostic',value)
   trade.update({k:field('NumericalDiagnostic',get(t,k)) for k in ['Min','Max','LocalDrawdown']})
   h=actualhash if is_actual else expectedhash
   result.append(dict(opportunity=op,layers=[layer('Source',h,source),layer('Opportunity',h,opportunity),layer('FillsAndCosts',h,fills),layer('Trade',h,trade),layer('Aggregate',h,dict(SessionCumulativeClosedCash=field('ExactMoney',str(cumulative))))]))
  return result
 left=project(verified_expected,False);right=project(verified_actual,True)
 refpin=save('reference-traces.json',left);actpin=save('actual-traces.json',right);mappin=save('ordinal-mappings.json',mappings)
 tail=get(actual,'Tail');complete=get(actual,'TapeState')=='CompleteFlat' and tail is not None and get(tail,'Row')==rows
 coverage=dict(version=1,policyId='ObservableResearch.SourceTradeAccount.v1',requestedStages=['Source','Opportunity','FillsAndCosts','Trade','Aggregate'],originalAbsentEvidence={k:pin(absencepath)['sha256'] for k in ['Snapshot','Operators','Instructions']})
 inp=dict(version=1,contract='ResearchLifecycleComparisonInput.v1',reference=refpin,actual=actpin,ordinalMappings=mappin,qualificationArtifact=pin(qualification),qualification=dict(scope='DeclaredModelPipeline',sourcesComplete=complete,modeledSourceUsed=True,qualificationReceiptSha256=pin(qualification)['sha256']),coverage=coverage,healthArtifact=pin(healthpath))
 manifest=save('comparison-input.json',inp)
 summary={'ObservableComparisonScope':'AcceptedTrade.SourceOpportunityExecutionAndClosedCashOnly','FullRequestedObservableResearchParity':'NotQualifiedForScope','RemainingAvailableEvidence':['Preserved three-policy tick candidate Pressure/Accepted/Reason traces require separate comparison','Actual selected-entry fraction instrumentation now compared when retained'], 'Contract':'ResearchTradeProjectionResult.v1','ComparisonManifest':manifest,'SourceRows':rows,'ActualTail':tail,'CompleteSourceSession':complete,'LegacyTrades':len(left),'ActualTrades':len(right),'OriginalTraceLimitations':pin(absencepath),'NoNearestTimeMatching':True,'SavedReferencesChanged':False,'FinancialEffects':False,'ComparisonExecuted':False}
 save('projection-result.json',summary);return summary
if __name__=='__main__':
 if len(sys.argv)!=3:raise SystemExit('usage: <pinned-projection-input.json> <NEW-directory>')
 print(json.dumps(prepare(sys.argv[1],sys.argv[2]),indent=2))



