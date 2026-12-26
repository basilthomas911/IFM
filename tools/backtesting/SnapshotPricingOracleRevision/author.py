"""Independent rational + Decimal oracle derivation from pinned inputs and baseline rules only."""
from pathlib import Path
from fractions import Fraction
from decimal import Decimal,ROUND_FLOOR,localcontext
from datetime import datetime,timezone
import json,hashlib,copy
ROOT=Path(__file__).resolve().parents[3]
SOURCE=ROOT/'.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z'
OUT=ROOT/'.artifacts/sp10/pricing-oracle-supplement-v1'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ');OUT.mkdir(parents=True,exist_ok=False)
def pin(p):p=Path(p);return {'Path':str(p.resolve()),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def save(p,x):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(x,indent=2),encoding='utf-8')
def number(field):
 assert field['status']=='Present';n=field['value'];assert n['numericType']=='Decimal' and n['bitsHex']is None;return Fraction(n['exactText'])
def text(x):return str(Decimal(x.numerator)/Decimal(x.denominator))
def derive(bid,ask,tick,fraction,direction):
 assert bid>0 and ask>=bid and tick>0 and 0<=fraction<=1 and direction in(-1,1)
 natural=ask if direction==1 else -bid;best=bid if direction==1 else -ask
 mid=(natural+best)/2;raw=mid+fraction*(natural-mid)
 first=(raw//tick)*tick;second=(first//tick)*tick;broker=direction*second
 with localcontext()as ctx:
  ctx.prec=60;B=Decimal(bid.numerator)/Decimal(bid.denominator);A=Decimal(ask.numerator)/Decimal(ask.denominator);T=Decimal(tick.numerator)/Decimal(tick.denominator);F=Decimal(fraction.numerator)/Decimal(fraction.denominator)
  N=A if direction==1 else -B;Z=B if direction==1 else -A;M=(N+Z)/2;R=M+F*(N-M);L=(R/T).to_integral_value(rounding=ROUND_FLOOR)*T;L=(L/T).to_integral_value(rounding=ROUND_FLOOR)*T
  assert Fraction(direction*L)==broker
 return {'natural':text(natural),'best':text(best),'midpoint':text(mid),'rawSignedDebit':text(raw),'firstFloor':text(first),'secondFloor':text(second),'brokerLimit':text(broker)},broker
def diff(a,b,path=''):
 if a==b:return []
 if isinstance(a,dict)and isinstance(b,dict):
  assert a.keys()==b.keys();return [r for k in a for r in diff(a[k],b[k],path+'/'+k)]
 if isinstance(a,list)and isinstance(b,list):
  assert len(a)==len(b);return [r for i in range(len(a))for r in diff(a[i],b[i],path+'/'+str(i))]
 return [{'path':path,'before':a,'after':b}]
audit=[];changed=[];casepins=[];oldexpectedpins=[];newexpectedpins=[]
for family in ['matrix12','afbear3']:
 oldindex=load(SOURCE/family/'expected-index.json');newindex=copy.deepcopy(oldindex);inputs=load(SOURCE/family/'input-index.json')['cases']
 for row in newindex['expected']:
  oldpath=Path(row['expectedPath']);assert pin(oldpath)['Sha256']==row['expectedSha256'];expected=load(oldpath);original=copy.deepcopy(expected)
  model=next(c for c in inputs if c['caseAlias']==row['caseAlias']);casepath=Path(model['directory'])/'case.json';case=load(casepath);assert pin(casepath)['Sha256']==row['caseSha256']==model['caseSha256'];casepins.append(pin(casepath));oldexpectedpins.append(pin(oldpath))
  for index,prepared in enumerate(expected['prepared']):
   s=next(s for s in case['snapshots']if s['identity']['groupId']==prepared['groupId']and s['identity']['strategyCode']==prepared['target'])
   cfg=s['configuration']['value'];assert cfg['roundingPolicy']['value']=='ES.Daily.OrderComposer.FloorTwice.v1'
   direction={'Bullish':1,'Bearish':-1}[s['catalog']['value']['permittedOrderBias']['value']];assert direction==prepared['direction']
   bid=number(s['market']['value']['bid']);ask=number(s['market']['value']['ask']);tick=number(s['instrumentSession']['value']['tickSize']);fraction=number(next(v['value']for v in cfg['pricingSettings']['value']['items']if v['name']=='MidpointToNaturalFraction'))
   calculation,price=derive(bid,ask,tick,fraction,direction);previous=Fraction(str(prepared['brokerLimit']));audit.append({'caseAlias':row['caseAlias'],'casePin':pin(casepath),'target':prepared['target'],'groupId':prepared['groupId'],'preparedIndex':index,'directionFromCapturedCatalog':direction,'bid':text(bid),'ask':text(ask),'tick':text(tick),'fraction':text(fraction),'calculation':calculation,'previousExpected':str(prepared['brokerLimit']),'correctionNeeded':price!=previous})
   if price!=previous:prepared['brokerLimit']=float(price)
  changes=diff(original,expected);assert all(c['path'].startswith('/prepared/')and c['path'].endswith('/brokerLimit')for c in changes)
  newpath=OUT/family/Path(model['directory']).name/'expected.json'
  if changes:save(newpath,expected)
  else:newpath.parent.mkdir(parents=True,exist_ok=True);newpath.write_bytes(oldpath.read_bytes())
  row['expectedPath']=str(newpath);row['expectedSha256']=pin(newpath)['Sha256'];newexpectedpins.append(pin(newpath));changed.extend({'caseAlias':row['caseAlias'],**c}for c in changes)
 save(OUT/family/'expected-index.json',newindex)
assert len(audit)==6 and len(changed)==5
oracle=ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json';assert pin(oracle)['Sha256']=='0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef'
rules=[ROOT/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/OrderComposer/Model/OrderComposer.cs',ROOT/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/OrderComposer/Model/CompositionSignedDebitMath.cs',ROOT/'TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots/EsDailySnapshotPolicyContracts.cs',ROOT/'TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots/Composition/EsDailyComposedCandidateCodec.cs',Path('C:/repos/ifm/Documents/system/ES-Daily-Strategy-Data-Snapshot-Specification-v1.md')]
save(OUT/'independent-pricing-derivation.json',{'Schema':'IFM.SP10.IndependentSignedFloorPricingRevision.v1','Status':'DraftForIndependentReview_NotSealed','InputSourceSeal':pin(SOURCE/'source-receipt.json'),'Rules':[pin(p)for p in rules],'CasesAudited':15,'PreparedRowsAudited':6,'ChangedPrices':5,'Cases':casepins,'OldExpected':oldexpectedpins,'NewExpected':newexpectedpins,'Derivations':audit,'AllowedExpectedChanges':changed,'UnchangedOpeningFinancialOracle':pin(oracle),'CaseRawBytesChanged':False,'StageClaimOutcomeTuplesChanged':False,'ApplicationCodeChanged':False,'ObservedRuntimeRecordsRead':False,'RationalAndDecimalAgree':True,'StrategyEvaluations':0,'DatabaseOperations':0})
print(OUT)
