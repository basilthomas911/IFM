"""Independent technical/causal input assertions, not strategy evaluation."""
from pathlib import Path
from decimal import Decimal
import copy,json,sys
from canonical_data import ROOT,sha,digest,ref
root=Path(sys.argv[1]).resolve();out=Path(sys.argv[2]).resolve()
if out.exists():raise FileExistsError(out)
index=json.loads((root/'input-index.json').read_text());checks=0;future=[];summaries=[]
def check(ok,message):
 global checks
 if not ok:raise AssertionError(message)
 checks+=1
def v(f):
 if isinstance(f,dict)and 'status'in f:return v(f.get('value'))
 if isinstance(f,dict)and 'numericType'in f:return f.get('exactText')or f.get('bitsHex')
 return f
def decanon(x):
 if isinstance(x,dict)and x.get('type')=='Map':return{k:decanon(y)for k,y in x['value'].items()}
 if isinstance(x,dict)and x.get('type')=='List':return[decanon(y)for y in x['value']]
 if isinstance(x,dict)and 'type'in x:return x.get('value')if x['type']!='Null'else None
 return x
def scan(x,path,cut):
 if isinstance(x,dict):
  if 'numericType'in x:
   check(not(x.get('exactText')is not None and x.get('bitsHex')is not None),path+' conflicting numeric representations')
  if x.get('type')=='Map':scan(decanon(x),path,cut);return
  for k,y in x.items():
   if k in('eventNs','availableNs','observedNs','calculatedNs','publishedNs','maximumSourceNs','sourceMaximumNs','receivedNs','capturedNs','generatedNs')and isinstance(y,dict)and y.get('status')=='Present':
    check(int(v(y))<=cut,path+'/'+k+' future observation')
   check(k not in('previousResults','businessDecision','executionStatus','candidateAssessment','groupEvidence'),path+' injected result')
   scan(y,path+'/'+k,cut)
 elif isinstance(x,list):
  for i,y in enumerate(x):scan(y,path+'/'+str(i),cut)
for row in index['cases']:
 directory=Path(row['directory']);case=json.loads((directory/'case.json').read_text());coverage=json.loads((directory/'coverage.json').read_text());check(sha(directory/'case.json')==row['caseSha256'],'rawcase');copycase=copy.deepcopy(case);copycase['contentHash']='';check(digest(copycase,True)==case['contentHash'],'case canonical');check(case['assertions']==[],'expected injected');check(len(set(x['identity']['evaluationId']for x in case['snapshots']))==len(case['snapshots']),'unique evaluations')
 for group in coverage['groups']:
  peers=[s for s in case['snapshots']if s['identity']['groupId']==group['groupId']];check(len(peers)==4,'four target group');shared=set()
  for s in peers:
   i=s['identity'];code=i['strategyCode'];obs=s['observationCut']['value'];cut=int(v(obs['knowledgeCutNs']));ordinal=int(v(obs['sourceOrdinal']));shared.add((v(obs['sourceEpoch']),ordinal,v(obs['signalCreatedNs']),cut));check(digest(s,True)==s['snapshotHash'],'snapshot hash');scan(s,i['evaluationId'],cut)
   for kind,key in[('eval','evaluationId'),('snapshot','snapshotId'),('group','groupId')]:check(ref.identity(kind,i['namespace'],i['evaluationScopeId'],i['originalTriggerId'],code)==i[key],'canonical identity')
   cfg=s['configuration']['value'];cfile=directory/'configuration'/f'{code}.json';check(sha(cfile)==v(cfg['contentSha256']),'config file pin');cc=copy.deepcopy(cfg);cc['contentSha256']=json.loads(cfile.read_text())['contentSha256'];check(cc==json.loads(cfile.read_text()),'config content');check(int(v(cfg['effectiveStartNs']))<=int(v(obs['signalCreatedNs']))<int(v(cfg['effectiveEndNs'])),'config effectivity')
   m=s['market']['value'];check(v(m['eventCoverageReceipt']['value']['sourceVersion'])==v(cfg['calendarCoveragePolicy']),'calendar policy');check(cut-int(v(m['eventCoverageReceipt']['value']['eventNs']))<60000000000,'calendar freshness');check(cut-int(v(s['instrumentSession']['sourceReceipt']['eventNs']))<60000000000,'session freshness');check(v(m['quoteReceipt']['value']['sourceEpoch'])==v(m['feedGeneration']),'quote generation');check(Decimal(v(m['ask']))>=Decimal(v(m['bid']))>0,'ordered quote')
   b=s[code[0].lower()+code[1:]]['value'];w=b['wave']['value'];check(int(v(w['dc']['value']['sourceOrdinal']))<ordinal,'later than DC')
   for name in('first15Crossing','first25Crossing','firstHalfCrossing','firstExtension','replacement'):
    fact=w[name]
    if fact['status']=='Present':check(int(v(fact['value']['sourceOrdinal']))<=ordinal,'future native ordinal')
    elif fact['status']=='NotObserved':check(int(v(fact['knownThroughWatermark']['sourceOrdinal']))==ordinal,'absence watermark original ordinal')
   if code!='MorningBear':
    h=b['history']['value'];check(v(h['clockId'])==v(w['clockId']),'H2 clock');er=h['expectedSessions']['value']['items'];ar=h['eligibleSessions']['value']['items'];check(len(er)==len(ar)==5,'complete H2 family');check({v(x['sessionId'])for x in er}=={v(x['sessionId'])for x in ar},'H2 exact session roster');check(all(v(x['complete'])=={'value':True}for x in ar),'H2 explicit complete');check(sum(int(v(x['resolvedWaves']))for x in ar)==int(v(h['resolvedWaves']))==5,'H2 resolved sum');check(sum(int(v(x['failedWaves']))for x in ar)==int(v(h['failedWaves']))==2,'H2 failure sum')
   if code=='AfternoonBearExtension':check(len(s['instrumentSession']['value']['windows']['value']['items'])==2,'both AF Bear windows')
  check(len(shared)==1,'shared group observation identity')
 summaries.append({'Case':row['caseAlias'],'RawCaseSha256':row['caseSha256'],'Groups':row['uniqueGroups'],'Snapshots':len(case['snapshots'])})
report={'schema':'IFM.SP10.MatrixIndependentDataQualification.v1','status':'PassedDataOnlyNotEvaluated','checks':checks,'cases':summaries,'strategyEvaluations':0,'databaseOperations':0,'sharedBuildsRun':False,'originalSp02Sha256':sha(ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json')};out.write_text(json.dumps(report,indent=2)+'\n');print(json.dumps({'Checks':checks,'Cases':len(summaries),'StrategyEvaluations':0}))
