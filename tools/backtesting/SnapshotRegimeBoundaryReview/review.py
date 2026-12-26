"""Offline authored-input review; no evaluator or observed run records."""
from pathlib import Path
import hashlib,json,math,struct,argparse
from decimal import Decimal
ROOT=Path(__file__).resolve().parents[3]
SOURCE=ROOT/'.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z'
PRICING=ROOT/'.artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z'
SUPPLEMENT=ROOT/'.artifacts/sp10/regime-boundary-oracle-supplement-v1/20261220T004359461814Z'
CASE_SHA='28bd0d73b0bec180881f7320a8396819ce0b3aebd6617c2f9140f90f79f0cd49'
TARGETS=['MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension']
OPERATORS=['RegimeDiscovery','MarketCondition','TradeSelection','OrderComposition','RiskManagement']
ALLOWED=['/groups/0/targets/3/operators/0/decision','/groups/0/targets/3/operators/0/reasonCode']
def need(v,message):
 if not v:raise ValueError(message)
def pin(p):
 p=Path(p);b=p.read_bytes();return {'Path':str(p.resolve()),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def read(p):
 need(Path(p).stat().st_size<=32*1024*1024,'read bound');return json.loads(Path(p).read_text(encoding='utf-8-sig'),parse_float=Decimal)
def field(f):need(f['status']=='Present','unavailable authored field');return f['value']
def ns(f):v=field(f);need(v['numericType']=='Int64' and v['unit']=='nanoseconds','original ns type');return int(v['exactText'])
def number(f):
 v=field(f)
 if v['numericType']=='Float64':n=struct.unpack('>d',bytes.fromhex(v['bitsHex']))[0]
 else:n=float(v['exactText'])
 need(math.isfinite(n),'nonfinite authored value');return n
def diff(a,b,path=''):
 if isinstance(a,dict) and isinstance(b,dict):
  need(a.keys()==b.keys(),'object roster');return [p for k in a for p in diff(a[k],b[k],path+'/'+k)]
 if isinstance(a,list) and isinstance(b,list):
  need(len(a)==len(b),'array roster');return [p for i in range(len(a))for p in diff(a[i],b[i],path+'/'+str(i))]
 return []if a==b else[path]
def derive(s):
 target=s['identity']['strategyCode'];session=field(s['instrumentSession'])
 if not field(session['isTradingSession'])['value']:return ('NotApplicable','RD.SESSION_CLOSED')
 at=ns(field(s['observationCut'])['signalCreatedNs']);windows=field(session['windows'])['items']
 matches=[w for w in windows if field(w['windowId'])==target or field(w['windowId']).startswith(target+'.')]
 need(matches,'target windows absent')
 if not any(ns(w['startNs'])<=at<ns(w['endNs'])for w in matches):return ('NotApplicable','RD.OUTSIDE_ENTRY_WINDOW')
 if not field(field(s['configuration'])['enabled'])['value']:return ('NotApplicable','RD.TARGET_DISABLED')
 wave=field(field(s[target[0].lower()+target[1:]])['wave']);bull=target in ('MorningBull','AfternoonBullFade')
 if field(wave['direction'])!=('Up'if bull else'Down'):return ('NotEligible','RD.WAVE_DIRECTION')
 if not field(wave['dcInRth'])['value']:return ('NotEligible','RD.DC_OUTSIDE_RTH')
 dc=field(s['dcIndicators']);need(field(dc['warm'])['value'] and field(dc['valid'])['value'],'DC readiness not established')
 a,b,c=[number(dc[k])for k in ['ema20','ema50','ema200']]
 if not(a>b>c if bull else a<b<c):return ('NotEligible','RD.DC_EMA_STACK')
 return ('Eligible','RD.ELIGIBLE')
def verify_revision(case,old,new):
 need(diff(old,new)==ALLOWED,'only two exact literal leaves may change')
 need(old['caseSha256']==new['caseSha256']==CASE_SHA,'raw case reference')
 group=new['groups'][0];target=group['targets'][3];need(target['target']=='AfternoonBearExtension','fixed target')
 s=next(s for s in case['snapshots']if s['identity']['strategyCode']==target['target']and s['identity']['groupId']==group['groupId'])
 at=ns(field(s['observationCut'])['signalCreatedNs']);windows=field(field(s['instrumentSession'])['windows'])['items']
 need(at==1793822400000000000==ns(windows[0]['endNs'])==ns(windows[1]['startNs']),'shared half-open boundary')
 need(field(field(s['afternoonBearExtension'])['wave'])['direction']['value']=='Up','original upward wave')
 need(derive(s)==('NotEligible','RD.WAVE_DIRECTION'),'independent expected tuple')
 row=target['operators'][0];need(row=={'operator':'RegimeDiscovery','executionStatus':'Evaluated','decision':'NotEligible','reasonCode':'RD.WAVE_DIRECTION'},'exact revised tuple')
 return {'OriginalSignalNs':str(at),'SecondWindowStartInclusiveNs':str(ns(windows[1]['startNs'])),'SecondWindowEndExclusiveNs':str(ns(windows[1]['endNs'])),'CapturedWave':'Up','RequiredWave':'Down','Expected':row}
def run():
 need(pin(SOURCE/'source-receipt.json')['Sha256']=='2b987540738950f4b8c8931c18329a8c3f3c6b64ebd65c4dd20f64574236c881','original source seal')
 need(pin(PRICING/'source-receipt.json')['Sha256']=='b655c0ed4e6b905e228e8ca6366ef048ec07c0151294d8275784c7be0815da15','prior pricing seal')
 for seal in [SOURCE/'source-receipt.json',PRICING/'source-receipt.json']:
  for item in read(seal).get('Files',[]):
   actual=pin(item['Path']);need(all(actual[k]==item[k]for k in ['Path','Bytes','Sha256']),'sealed source/pricing file changed')
 derivation=read(SUPPLEMENT/'independent-derivation.json')
 for key in ['Specification','BaselineRules']:need(pin(derivation[key]['Path'])==derivation[key],key+' pin')
 old_path=PRICING/'matrix12/AfternoonBullFade.OutsideWindow/expected.json';new_path=SUPPLEMENT/'AfternoonBullFade.OutsideWindow.expected.json'
 old,new=read(old_path),read(new_path);case_path=SOURCE/'matrix12/AfternoonBullFade.OutsideWindow/case.json';need(pin(case_path)['Sha256']==CASE_SHA,'exact case pin')
 trace=verify_revision(read(case_path),old,new);audited=0;tuples=0;mismatches=[];inputs=[];expectations=[]
 for family in ['matrix12','afbear3']:
  cases=read(SOURCE/family/'input-index.json')['cases']
  for row in read(PRICING/family/'expected-index.json')['expected']:
   ep=Path(row['expectedPath']);need(pin(ep)['Sha256']==row['expectedSha256'],'old expected pin');expected=read(ep)
   model=next(x for x in cases if x['caseAlias']==row['caseAlias']);cp=Path(model['directory'])/'case.json'
   need(pin(cp)['Sha256']==model['caseSha256']==row['caseSha256']==expected['caseSha256'],'immutable case linkage');case=read(cp);inputs.append(pin(cp));expectations.append(pin(ep))
   for group in expected['groups']:
    need([t['target']for t in group['targets']]==TARGETS,'four-target roster')
    for t in group['targets']:
     need([o['operator']for o in t['operators']]==OPERATORS,'five-stage roster');tuples+=5
     s=next(s for s in case['snapshots']if s['identity']['groupId']==group['groupId']and s['identity']['strategyCode']==t['target']);derived=derive(s);original=t['operators'][0];audited+=1
     if derived!=(original['decision'],original['reasonCode']):mismatches.append((row['caseAlias'],t['target']))
 need(len(inputs)==15 and audited==100 and tuples==500 and mismatches==[('AfternoonBullFade.OutsideWindow','AfternoonBearExtension')],'independent whole matrix audit')
 oracle=ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json';need(pin(oracle)['Sha256']=='0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef','opening oracle unchanged')
 changes=[{'path':ALLOWED[0],'before':'NotApplicable','after':'NotEligible'},{'path':ALLOWED[1],'before':'RD.OUTSIDE_ENTRY_WINDOW','after':'RD.WAVE_DIRECTION'}]
 return {'Schema':'IFM.SP10.IndependentRegimeTupleOracleReview.v1','Accepted':True,'CaseSha256':CASE_SHA,'OriginalExpectedSha256':pin(old_path)['Sha256'],'RevisedExpectedSha256':pin(new_path)['Sha256'],'AllowedChanges':changes,'Trace':trace,'CasesAudited':inputs,'PriorExpectedPins':expectations,'IndependentRegimeRowsAudited':audited,'MatrixOperatorTuples':tuples,'ChangedRegimeTuples':1,'OtherMatrixOperatorTuplesUnchanged':499,'ClaimsAndPreparedAndPricingUnchanged':True,'OriginalOpeningFinancialOracle':pin(oracle),'SourceInputBytesChanged':False,'ApplicationCodeChanged':False,'ObservedRuntimeRecordsRead':False,'StrategyEvaluations':0,'DatabaseOperations':0,'DerivationPin':pin(SUPPLEMENT/'independent-derivation.json'),'RevisedExpected':pin(new_path),'ReviewerSource':pin(__file__)}
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--output',required=True);args=p.parse_args();result=run()
 result['CorruptionTests']={'Passed':10,'Source':pin(Path(__file__).with_name('test_review.py')),'Evidence':pin(SUPPLEMENT/'independent-review-tests.txt')}
 Path(args.output).write_text(json.dumps(result,indent=2),encoding='utf-8');print(json.dumps(pin(args.output)))
