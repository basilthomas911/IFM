"""New AF Bear window-boundary inputs; imports immutable data constructors, never an evaluator."""
from pathlib import Path
from datetime import datetime,timezone
import copy,json,sys,uuid
import author_inputs as data
from canonical_data import ROOT,digest,sha,ref,project
BOUNDARY=1793822400000000000;FOCUS='AfternoonBearExtension'
def clone(x):return copy.deepcopy(x)
def patch_group(entries,alias,kind,at,ordinal,first_at):
 cut=at+1000000000 if at%data.INTERVAL==0 else at+1000
 result=[]
 for snapshot,configuration in entries:
  s=clone(snapshot);i=s['identity'];code=i['strategyCode'];epoch=s['observationCut']['value']['sourceEpoch']['value'];trigger=str(uuid.uuid5(uuid.NAMESPACE_URL,i['namespace']+'/'+kind))
  i['originalTriggerId']=trigger
  for tag,key in[('eval','evaluationId'),('snapshot','snapshotId'),('group','groupId')]:i[key]=ref.identity(tag,i['namespace'],alias,trigger,code)
  obs=s['observationCut']['value']
  for name in('signalCreatedNs','exchangeEventNs','originalCreatedOnNs'):obs[name]=data.number(at)
  for name in('receivedNs','capturedNs','knowledgeCutNs'):obs[name]=data.number(cut)
  obs['sourceOrdinal']=data.number(ordinal,'recordOrdinal');obs['providerSequence']=data.number(ordinal,'providerSequence')
  s['trigger']['value']['checkpointReceipt']=data.field(data.receipt(data.TEMPLATE_RECEIPT,epoch,ordinal,at,at+1000))
  market=s['market']['value']
  for name in('quoteReceipt','tradeReceipt','feedReceipt'):market[name]=data.field(data.receipt(data.TEMPLATE_RECEIPT,epoch,ordinal,at,at+1000))
  market['eventCoverageReceipt']=data.field(data.receipt(data.TEMPLATE_RECEIPT,epoch+':calendar',ordinal,at,at+1000));market['eventCoverageReceipt']['value']['sourceVersion']=data.field('ControlledCalendar.v1')
  s['instrumentSession']['sourceReceipt']=data.receipt(data.TEMPLATE_RECEIPT,epoch+':calendar',ordinal,at,at+1000)
  market['currentIndicators']=data.indicators(market['currentIndicators'],data.SOURCES[FOCUS]['ema'],at//data.INTERVAL*data.INTERVAL,epoch)
  b=data.body(s);w=b['wave']['value'];watermark=data.receipt(data.TEMPLATE_RECEIPT,epoch,ordinal,at,at+1000);w['knownThrough']=data.field(watermark)
  for name in('replacement','first15Crossing','first25Crossing','firstHalfCrossing','firstExtension','firstStrictAboveFullThreshold'):
   if w[name]['status']=='NotObserved':w[name]['knownThroughWatermark']=clone(watermark)
  if code==FOCUS:
   windows=s['instrumentSession']['value']['windows']['value']['items'];original=next(x for x in windows if data.ns(x['startNs'])<=first_at<data.ns(x['endNs']));b['originalEventWindow']=data.field(clone(original))
  # The independent publisher observation remains source-shaped, not a prior financial grant.
  authority=s['extensions']['ES.Daily.CapturedRiskSizingAuthority.v1']['value'];authority['receipt']=project(data.receipt(data.TEMPLATE_RECEIPT,epoch+':financial-observation',ordinal,at,at+1000));a=authority['authority']['value'];a['evaluatedAtUtcTicks']=data.typed('Integer',str(621355968000000000+at//100));a['validUntilUtcTicks']=data.typed('Integer',str(621355968000000000+(at+5000000000)//100))
  s['snapshotHash']=None;s['snapshotHash']=digest(s,True);result.append((s,configuration))
 return result
def main():
 root=Path(sys.argv[1]).resolve()if len(sys.argv)>1 else ROOT/'.artifacts/sp10/afbear-window-supplement-v1'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
 if root.exists():raise FileExistsError(root)
 root.mkdir(parents=True);index=[]
 definitions=[('SecondWindowPositive','SnapshotDecision',BOUNDARY,[('SecondWindowFirst','Selected',BOUNDARY,1407)]),('CrossWindowConsumed','StatefulSnapshotSequence',BOUNDARY-1000000000,[('ConsumedBefore','Selected',BOUNDARY-1000000000,1407),('AfterConsumed','Later',BOUNDARY,1408)]),('CrossWindowClosed','StatefulSnapshotSequence',BOUNDARY-2000000000,[('MissedBefore','Later',BOUNDARY-1000000000,1408),('AfterClosed','Later',BOUNDARY,1409)])]
 for mode,profile,first_at,steps in definitions:
  alias=FOCUS+'.'+mode+'.v1';namespace=data.PRODUCER+':Supplement:'+mode;directory=root/mode;directory.mkdir();(directory/'configuration').mkdir();(directory/'sources').mkdir();snapshots=[];groups=[];scenario=[];configurations={};data.SOURCES[FOCUS]=clone(data.SOURCES[FOCUS]);data.SOURCES[FOCUS]['at']=first_at
  for label,base_kind,at,ordinal in steps:
   entries,_,_=data.build_group(alias,FOCUS,base_kind,namespace);entries=patch_group(entries,alias,label,at,ordinal,first_at);gid=entries[0][0]['identity']['groupId'];snapshots.extend(s for s,_ in entries);groups.append({'alias':label,'groupId':gid,'kind':label,'signalNs':str(at),'ordinal':ordinal,'originalFirstExtensionNs':str(first_at),'originalFirstExtensionOrdinal':1407})
   for s,config in entries:configurations[s['identity']['strategyCode']]=(config,s['configuration']['value']['contentSha256']['value'])
   scenario.append({'itemId':label,'eventNs':data.number(at,'ns')['value'],'sourceSequence':data.number(ordinal,'ordinal')['value'],'priority':0,'kind':'EvaluateSnapshotGroup','input':data.typed('String',gid),'releaseAfterBarrier':None})
  case=clone(data.base);case['caseId']='SP10.Supplement.'+alias;case['profile']=profile;case['snapshots']=snapshots;case['scenario']=scenario;case['effectPolicy']=data.load(data.FROZEN/'profiles'/profile/'effect-policy.json');case['clock']['mappingId']='SP10.AFBear.WindowBoundary.Identity.v1';case['freshState']['namespace']=namespace;case['freshState']['resourceRecipeId']=profile+'.Resources.v1';case['operatorConfigurationPreparation']=[]
  for code,(raw,h)in configurations.items():path='configuration/'+code+'.json';(directory/path).write_bytes(raw);case['operatorConfigurationPreparation'].append(dict(kind='SyntheticControlledConfiguration.v1',id=code,contentSha256=h,locator=path))
  source={'schema':'IFM.SP10.AFBearWindowSource.v1','classification':'SyntheticControlled','caseAlias':alias,'nativeFirstExtensionEventNs':str(first_at),'nativeFirstExtensionOrdinal':1407,'nativePrice':'5984.75','threshold':'15','dcPrice':'6000','wave':'Down','sourceModel':data.SOURCES[FOCUS],'calendarWindowPolicy':'[13:30,15:00),[15:00,15:45) America/New_York','afterBoundaryCaptureLagNs':'1000000000','originalSp02Sha256':sha(data.BASE/'sources/sp02-opening-facts.json'),'requiresFakeAcceptedOrGrant':False,'strategyEvaluated':False,'expectedAssertionsRead':False};raw=data.raw(source);(directory/'sources/authored-window-inputs.json').write_bytes(raw);reference=dict(kind='SyntheticControlledAFBearWindowSource.v1',id=alias,contentSha256=__import__('hashlib').sha256(raw).hexdigest(),locator='sources/authored-window-inputs.json');case['causalSourceManifests'].append(reference);case['freshState']['reusableImmutablePreparation'].append(reference);case['contentHash']='';case['contentHash']=digest(case,True)
  (directory/'case.json').write_bytes(data.raw(case));(directory/'clock.json').write_bytes(data.raw(case['clock']));(directory/'effect-policy.json').write_bytes(data.raw(case['effectPolicy']));(directory/'coverage.json').write_bytes(data.raw({'schema':'IFM.SP10.MatrixDeliveryCoverage.v1','caseAlias':alias,'focusTarget':FOCUS,'profile':profile,'groups':groups,'duplicateItemIds':[],'requiredEventTypes':case['requiredEvents'],'optionalSelectionGroupEvent':'NotProducedBySelectedProfile','strategyEvaluations':0}));index.append({'caseAlias':alias,'directory':str(directory),'caseSha256':sha(directory/'case.json'),'caseContentHash':case['contentHash'],'profile':profile,'uniqueGroups':len(groups)})
 (root/'input-index.json').write_text(json.dumps({'schema':'IFM.SP10.MatrixInputIndex.v1','status':'AuthoredNotEvaluated','cases':index,'strategyEvaluations':0,'expectedAssertionsReadByInputAuthor':False,'originalSp02Preserved':True},indent=2)+'\n');print(json.dumps({'Root':str(root),'Cases':len(index),'Groups':5,'StrategyEvaluations':0}))
if __name__=='__main__':main()
