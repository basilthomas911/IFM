"""Stage declared templates; normal C# capture replaces all wave/trigger facts."""
from pathlib import Path
import hashlib,json,uuid,sys
ROOT=Path(sys.argv[1]) if len(sys.argv)>1 else Path('D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-morning-bull-profit-v1')
BASE=Path('D:/IFM/Backtesting/B3-Candidate-Components/morning-bull-exp050-profit-v1/final-case-v1')
REPO=Path(__file__).resolve().parents[3]
CASE='IM.MorningBull.Short.Exp050.Profit.v1';START=1793802600000000000;OPEN=START+3000000000
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def save(p,v):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(v,indent=2)+'\n',encoding='utf-8')
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def num(n,unit='nanoseconds'):return dict(numericType='Int64',unit=unit,producerVersion='SyntheticControlled.IM.Short.v1',exactText=str(n),bitsHex=None,displayText=None)
def present(v):return dict(status='Present',value=v,sourceReceipt=None,reason=None,knownThroughWatermark=None,rawDiagnostic=None)
def absent():return dict(status='NotCaptured',value=None,sourceReceipt=None,reason=None,knownThroughWatermark=None,rawDiagnostic=None)
if (ROOT/'provisional-case.json').exists():raise ValueError('Fresh staged context required')
case=load(BASE/'case.json');oldid=case['caseId'];oldns=case['snapshots'][0]['identity']['namespace'];newns='SyntheticControlled.IM.Short'
def reroot(v):
 if isinstance(v,dict):return {k:reroot(x)for k,x in v.items()}
 if isinstance(v,list):return [reroot(x)for x in v]
 return CASE if v==oldid else newns if v==oldns else v
case=reroot(case);case['caseId']=CASE;case['clock']['scenarioDomain']='backtesting/im-morning-bull-short-exp050-profit.v1';case['assertions']=[];case['contentHash']=''
for s in case['snapshots']:
 s['snapshotHash']=None;i=s['identity'];i['originalTriggerId']=str(uuid.uuid5(uuid.NAMESPACE_URL,CASE+'/Opening'));i['evaluationId']='pending';i['snapshotId']='pending';i['groupId']='pending'
 cut=s['observationCut']['value']
 for k in ['signalCreatedNs','exchangeEventNs','originalCreatedOnNs']:cut[k]=present(num(OPEN))
 for k in ['generatedNs','receivedNs','capturedNs','knowledgeCutNs']:cut[k]=present(num(OPEN+1000))
 cut['sourceEpoch']=present('SyntheticControlled.IM.Short.InitialZero.v1');cut['sourceOrdinal']=present(num(4,'recordOrdinal'));cut['providerSequence']=present(num(4,'providerSequence'));cut['sessionRevision']=absent()
 for k in ['morningBull','morningBear','afternoonBullFade','afternoonBearExtension']:
  if s.get(k,{}).get('value') is not None:s[k]['value']['wave']=absent()
 for indicators in [s.get('dcIndicators',{}).get('value'),s.get('market',{}).get('value',{}).get('currentIndicators',{}).get('value')]:
  if indicators:
   for k in ['barEndNs','publishedNs','availableNs']:indicators[k]=present(num(START))
for item in case['scenario']:
 first=item['kind']=='EvaluateSnapshotGroup';item['eventNs']=num(OPEN+1000 if first else OPEN+20001000,'ns');item['sourceSequence']=num(4 if first else 5,'ordinal')
manifests=[]
for m in case['causalSourceManifests']:
 if m['id'] in ['native-seed-header.json','actual-opening-native-checkpoint.messagepack','SP02.MorningBull.Opening']:continue
 if m.get('locator'):m['contentSha256']=digest(ROOT/'fixture'/m['locator'])
 manifests.append(m)
save(ROOT/'fixture/sources/declared-context.json',dict(schema='IM.Short.DeclaredContext.v1',caseId=CASE,sourceSha256=digest(ROOT/'fixture/sources/source.dbn'),rows=13,prefixRows=3,openingRawOrdinal=4,templateCaseSha256=digest(BASE/'case.json'),templatePurpose='Unchanged configuration/history/indicator inputs only; normal capture replaces wave/trigger facts',initialCohort=dict(barEndNs=START,publishedNs=START,availableNs=START,classification='SyntheticControlled'),nativeCheckpointImported=False,legacySourceRowsCopied=False))
manifests.append(dict(kind='SyntheticControlledDeclaredContext.v1',id='IM.Short.DeclaredContext',contentSha256=digest(ROOT/'fixture/sources/declared-context.json'),locator='sources/declared-context.json'));case['causalSourceManifests']=manifests
case['provenance']['sourceModelId']=present('SyntheticControlled.IM.ShortMorningBull.v1');case['provenance']['derivationId']=present('IndependentSyntheticPath.NormalCaptureRequired');case['provenance']['sourceSegments']=present(dict(items=manifests));case['freshState']['reusableImmutablePreparation']=manifests+case['operatorConfigurationPreparation']
for m in case['operatorConfigurationPreparation']:
 p=ROOT/'fixture'/m['locator'];p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes((BASE/m['locator']).read_bytes())
save(ROOT/'provisional-case.json',case)
recipe=load(REPO/'.artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json')
for k in ['preparationNs','PreparationNs']:
 if k in recipe:recipe[k]=OPEN-1000000000
save(ROOT/'preparation-recipe.json',recipe)
print(ROOT/'provisional-case.json')
