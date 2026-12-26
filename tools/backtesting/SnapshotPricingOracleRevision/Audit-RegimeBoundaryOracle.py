"""Independent static oracle audit. No evaluator or actual run outputs."""
import datetime,hashlib,json,pathlib,struct
repo=pathlib.Path(__file__).resolve().parents[3]
base=repo/'.artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z'
source=repo/'.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z'
def pin(p):
 b=p.read_bytes();return {'Path':str(p.resolve()),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def get(f):
 if f.get('status')!='Present' or f.get('value') is None:raise ValueError('Unavailable')
 return f['value']
def integer(f):return int(get(f)['exactText'])
def number(f):return struct.unpack('>d',bytes.fromhex(get(f)['bitsHex']))[0]
def required(s):
 trace=[]
 try:
  session=get(s['instrumentSession']);target=s['identity']['strategyCode'];signal=integer(get(s['observationCut'])['signalCreatedNs'])
  if not get(session['isTradingSession'])['value']:return 'NotApplicable','RD.SESSION_CLOSED',trace
  windows=[w for w in get(session['windows'])['items'] if get(w['windowId'])==target or get(w['windowId']).startswith(target+'.')]
  if not windows:raise ValueError('Unavailable')
  interval=[(integer(w['startNs']),integer(w['endNs'])) for w in windows];within=any(a<=signal<b for a,b in interval);trace.append({'SignalCreatedNs':str(signal),'HalfOpenWindows':interval,'WithinAny':within})
  if not within:return 'NotApplicable','RD.OUTSIDE_ENTRY_WINDOW',trace
  if s['configuration']['status']!='Present' or s['configuration']['value']['enabled']['status']!='Present':return 'ConfigurationUnavailable','RD.ENABLED_UNAVAILABLE',trace
  if not get(get(s['configuration'])['enabled'])['value']:return 'NotApplicable','RD.TARGET_DISABLED',trace
  key={'MorningBull':'morningBull','MorningBear':'morningBear','AfternoonBullFade':'afternoonBullFade','AfternoonBearExtension':'afternoonBearExtension'}[target];wave=get(get(s[key])['wave']);want='Up' if target in ('MorningBull','AfternoonBullFade') else 'Down';direction=get(wave['direction']);trace.append({'CapturedDirection':direction,'RequiredDirection':want,'ClockId':get(wave['clockId'])})
  if direction!=want:return 'NotEligible','RD.WAVE_DIRECTION',trace
  if not get(wave['dcInRth'])['value']:return 'NotEligible','RD.DC_OUTSIDE_RTH',trace
  dc=get(s['dcIndicators'])
  if not(get(dc['warm'])['value'] and get(dc['valid'])['value']):raise ValueError('Unavailable')
  e20,e50,e200=[number(dc[k]) for k in ('ema20','ema50','ema200')]
  if not(e20>e50>e200 if want=='Up' else e20<e50<e200):return 'NotEligible','RD.DC_EMA_STACK',trace
  return 'Eligible','RD.ELIGIBLE',trace
 except (ValueError,KeyError,TypeError):return 'InputUnavailable','RD.INPUT_UNAVAILABLE',trace
def main():
 root=repo/'.artifacts/sp10/regime-boundary-oracle-supplement-v1'/datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');root.mkdir(parents=True)
 rows=[];differences=[]
 for family in ('matrix12','afbear3'):
  index=json.loads((base/family/'expected-index.json').read_text());oldindex=json.loads((source/family/'expected-index.json').read_text())
  for item in index['expected']:
   old=next(x for x in oldindex['expected'] if x['caseSha256']==item['caseSha256']);casepath=pathlib.Path(old['expectedPath']).with_name('case.json');assert pin(casepath)['Sha256']==item['caseSha256']
   case=json.loads(casepath.read_text());expectedpath=pathlib.Path(item['expectedPath']);expected=json.loads(expectedpath.read_text());assert pin(expectedpath)['Sha256']==item['expectedSha256']
   for gi,group in enumerate(expected['groups']):
    for ti,target in enumerate(group['targets']):
     snapshot=next(s for s in case['snapshots'] if s['identity']['groupId']==group['groupId'] and s['identity']['strategyCode']==target['target']);decision,reason,trace=required(snapshot);authored=target['operators'][0];assert authored['operator']=='RegimeDiscovery'
     row={'CaseAlias':item['caseAlias'],'Case':pin(casepath),'OriginalExpected':pin(expectedpath),'GroupId':group['groupId'],'Target':target['target'],'Derived':{'executionStatus':'Evaluated','decision':decision,'reasonCode':reason},'Authored':authored,'Trace':trace};rows.append(row)
     if (authored['decision'],authored['reasonCode'])!=(decision,reason):
      row['AllowedChanges']=[{'path':f'/groups/{gi}/targets/{ti}/operators/0/decision','before':authored['decision'],'after':decision},{'path':f'/groups/{gi}/targets/{ti}/operators/0/reasonCode','before':authored['reasonCode'],'after':reason}];differences.append(row)
 assert len(rows)==100,len(rows)
 assert len(differences)==1,differences
 fault=differences[0];assert fault['Case']['Sha256']=='28bd0d73b0bec180881f7320a8396819ce0b3aebd6617c2f9140f90f79f0cd49' and fault['Target']=='AfternoonBearExtension'
 revised=json.loads(pathlib.Path(fault['OriginalExpected']['Path']).read_text());op=revised['groups'][0]['targets'][3]['operators'][0];op['decision']='NotEligible';op['reasonCode']='RD.WAVE_DIRECTION'
 new=root/'AfternoonBullFade.OutsideWindow.expected.json';new.write_text(json.dumps(revised,indent=2)+'\n')
 report={'Schema':'IFM.SP10.IndependentRegimeBoundaryOracleDerivation.v1','Scope':'Immutable input + specification + frozen branch priority only; no actual run records read','CaseCount':15,'RegimeRowsAudited':len(rows),'Mismatches':differences,'Rows':rows,'RevisedExpected':pin(new),'SourceInputBytesChanged':False,'ObservedRuntimeRecordsRead':False,'StrategyEvaluations':0,'DatabaseOperations':0,'DerivationSource':pin(pathlib.Path(__file__)),'Specification':pin(pathlib.Path('C:/repos/ifm/Documents/system/ES-Daily-Strategy-Data-Snapshot-Specification-v1.md')),'BaselineRules':pin(repo/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots/Evaluation/EsDailySnapshotStages.cs')}
 p=root/'independent-derivation.json';p.write_text(json.dumps(report,indent=2)+'\n');print(json.dumps({'Root':str(root),'Derivation':pin(p),'RevisedExpected':pin(new),'OnlyChanges':fault['AllowedChanges']},indent=2))
if __name__=='__main__':main()
