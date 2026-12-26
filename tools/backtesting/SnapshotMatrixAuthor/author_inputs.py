"""Materialize SyntheticControlled inputs only; does not read expected assertions."""
from pathlib import Path
from datetime import datetime,timezone
from decimal import Decimal
import copy,json,struct,sys,uuid
from canonical_data import ROOT,ref,digest,sha,project
TARGETS=['MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension'];OLD=1793802780000000000;INTERVAL=300000000000
PRODUCER='SyntheticControlled.SP10.Matrix.v1';FROZEN=ROOT/'.artifacts/sp11a/worker-component-v2-20261219T1916432766104Z'
BASE=ROOT/'.artifacts/sp10/cases/morning-bull-profit-opening-v3-20261219T201651579930Z'
SOURCES={
 'MorningBull':dict(at=OLD,dc='6000',threshold='10',wave='Up',trade='6002.5',waitingTrade='6001.25',bid='6002.25',ask='6002.50',ema=['6010','6005','5995']),
 'MorningBear':dict(at=OLD,dc='6000',threshold='15',wave='Down',trade='5992.5',waitingTrade='5992.75',bid='5992.25',ask='5992.50',ema=['5990','5995','6005']),
 'AfternoonBullFade':dict(at=1793817180000000000,dc='6000',threshold='10',wave='Up',trade='6010.25',waitingTrade='6009.75',bid='6010',ask='6010.25',ema=['6010','6005','5995']),
 'AfternoonBearExtension':dict(at=1793817180000000000,dc='6000',threshold='15',wave='Down',trade='5984.75',waitingTrade='5985.25',bid='5984.75',ask='5985',ema=['5990','5995','6005'])}
def clone(x):return copy.deepcopy(x)
def load(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'),object_pairs_hook=ref.unique)
def raw(x):return json.dumps(x,separators=(',',':'),ensure_ascii=False).encode()
def field(v,status='Present',watermark=None):return dict(status=status,value=v,sourceReceipt=None,reason=None,knownThroughWatermark=watermark,rawDiagnostic=None)
def missing():return field(None,'NotCaptured')
def number(v,unit='nanoseconds',kind='Int64'):return field(dict(numericType=kind,unit=unit,producerVersion=PRODUCER,exactText=str(v),bitsHex=None,displayText=None))
def dec(v,unit='points'):return number(v,unit,'Decimal')
def f64(v,unit='points'):return field(dict(numericType='Float64',unit=unit,producerVersion=PRODUCER,exactText=None,bitsHex=struct.pack('>d',float(v)).hex(),displayText=None))
def ns(f):return int(f['value']['exactText'])
def typed(t,v):return{'type':t,'value':v}
def body(s):return s[s['identity']['strategyCode'][0].lower()+s['identity']['strategyCode'][1:]]['value']
def retime(x,at):
 if isinstance(x,dict):
  if x.get('numericType')=='Int64'and x.get('unit')in('ns','nanoseconds')and x.get('exactText'):
   n=int(x['exactText'])
   if OLD-900000000000<=n<=OLD+1000:x['exactText']=str(at+n-OLD);x['producerVersion']=PRODUCER
  for v in x.values():retime(v,at)
 elif isinstance(x,list):
  for v in x:retime(v,at)
def receipt(template,epoch,ordinal,at,available=None):
 r=clone(template);r['sourceId']=field(PRODUCER);r['sourceVersion']=field('AuthoredSourceObservation.v1');r['sourceEpoch']=field(epoch);r['sourceOrdinal']=number(ordinal,'recordOrdinal');r['eventNs']=number(at);r['observedNs']=number(at);r['availableNs']=number(at if available is None else available);r['knownThroughNs']=number(at);r['knownThroughOrdinal']=number(ordinal,'recordOrdinal');r['clockDomain']=field('Original.UTC');return r
def stamp(x,epoch,ordinal,at):
 if isinstance(x,dict):
  if 'sourceVersion'in x and 'knownThroughOrdinal'in x:x.update(receipt(x,epoch,ordinal,at));return
  for v in x.values():stamp(v,epoch,ordinal,at)
 elif isinstance(x,list):
  for v in x:stamp(v,epoch,ordinal,at)
def event(template,ordinal,at,price,epoch):
 e=clone(template);e['observationId']=field(epoch+':raw:'+str(ordinal));e['sourceOrdinal']=number(ordinal,'recordOrdinal');e['eventNs']=number(at);e['price']=dec(price);return field(e)
def noevent(watermark):return field(None,'NotObserved',clone(watermark))
base=load(BASE/'case.json');TEMPLATE_RECEIPT=base['snapshots'][0]['morningBull']['value']['wave']['value']['knownThrough']['value'];TEMPLATE_EVENT=base['snapshots'][0]['morningBull']['value']['wave']['value']['dc']['value']
HISTORY=base['snapshots'][0]['morningBull']['value']['history'];PRESSURE=base['snapshots'][0]['morningBull']['value']['pressure']
def history(code,epoch):
 h=clone(HISTORY);b=h['value'];up=code in('MorningBull','AfternoonBullFade');b['clockId']=field('Bull.ATRmax10'if up else'Bear.Fixed15');b['direction']=field('Up'if up else'Down')
 for name in('expectedSessions','eligibleSessions'):
  for i,row in enumerate(b[name]['value']['items']):
   date=row['valueDate']['value'];row['sessionId']=field(epoch+':h2:'+code+':'+date);row['complete']=field({'value':True});row['eligible']=field({'value':True});row['resolvedWaves']=number(1,'waves');row['failedWaves']=number(1 if i<2 else 0,'waves');end=int(datetime.fromisoformat(date+'T'+('20'if date<'2026-11-01'else'21')+':00:00+00:00').timestamp())*1000000000;row['receipt']=field(receipt(TEMPLATE_RECEIPT,epoch+':h2:'+code,i+1,end,end+1000))
 maximum=max(ns(r['receipt']['value']['eventNs'])for r in b['eligibleSessions']['value']['items']);b['resolvedWaves']=number(5,'waves');b['failedWaves']=number(2,'waves');b['failureSeverity']=f64(.4,'ratio');b['maximumSourceNs']=number(maximum);b['completionReceipt']=field(receipt(TEMPLATE_RECEIPT,epoch+':h2:'+code,5,maximum,maximum+1000));return h
def indicators(source,ema,bar,epoch):
 x=clone(source);b=x['value']
 for k,v in zip(('ema20','ema50','ema200'),ema):b[k]=f64(v)
 b['atr14']=f64(10);b['barEndNs']=number(bar);b['publishedNs']=number(bar-500000000);b['availableNs']=number(bar+500000000);b['observedNs']=number(bar+500000000);b['intervalNs']=number(INTERVAL);b['cohortId']=field(epoch+':5m:'+str(bar));b['warm']=field({'value':True});b['valid']=field({'value':True});b['completionPolicyId']=field('ES.Daily.CompletedFiveMinute.BoundedClockSkew.v1')
 for name in('emaReceipt','atrReceipt'):
  b[name]=field(receipt(TEMPLATE_RECEIPT,epoch+':indicators',bar//INTERVAL,bar-500000000,bar+500000000));b[name]['value']['calculatedNs']=number(bar-500000000)
 return x

def build_group(alias,focus,kind,case_namespace):
 spec=SOURCES[focus];at=spec['at']+(-1000000000 if kind=='Waiting'else 1000000000 if kind=='Later'else 0)
 if kind=='OutsideWindow':at=1793808000000000000 if focus in TARGETS[:2]else 1793825100000000000 if focus=='AfternoonBearExtension'else 1793822400000000000
 ordinal=1406 if kind=='Waiting'else 1408 if kind=='Later'else 1407;cut=at+(1000000000 if kind=='OutsideWindow'else 1000);epoch=case_namespace+':native';trigger=str(uuid.uuid5(uuid.NAMESPACE_URL,case_namespace+'/'+kind));result=[];prepared_at=1793799000000000000
 trade=spec['waitingTrade']if kind=='Waiting'else spec['trade'];bid=str(Decimal(trade)-Decimal('.25'))if kind=='Waiting'else spec['bid'];ask=trade if kind=='Waiting'else spec['ask']
 for original in base['snapshots']:
  s=clone(original);retime(s,at);code=s['identity']['strategyCode'];i=s['identity'];i.update(namespace=case_namespace,evaluationScopeId=alias,originalTriggerId=trigger,builderVersion=PRODUCER)
  for k,key in[('eval','evaluationId'),('snapshot','snapshotId'),('group','groupId')]:i[key]=ref.identity(k,case_namespace,alias,trigger,code)
  obs=s['observationCut']['value']
  for k in('signalCreatedNs','exchangeEventNs','originalCreatedOnNs'):obs[k]=number(at)
  for k in('receivedNs','capturedNs','knowledgeCutNs'):obs[k]=number(cut)
  obs['sourceEpoch']=field(epoch);obs['sourceOrdinal']=number(ordinal,'recordOrdinal');obs['providerSequence']=number(ordinal,'providerSequence');obs['clockDomain']=field('Original.UTC')
  s['trigger']['value']['price']=dec(trade);s['trigger']['value']['trend']=field(spec['wave']);s['trigger']['value']['checkpointReceipt']=field(receipt(TEMPLATE_RECEIPT,epoch,ordinal,at,cut))
  ins=s['instrumentSession']['value']
  if code=='AfternoonBearExtension':
   first=clone(ins['windows']['value']['items'][0]);first['windowId']=field(code+'.0');second=clone(first);second['windowId']=field(code+'.1');second['startNs']=number(1793822400000000000);second['endNs']=number(1793825100000000000);ins['windows']['value']['items']=[first,second]
  ins['flattenNs']=number(1793825700000000000);s['instrumentSession']['sourceReceipt']=receipt(TEMPLATE_RECEIPT,epoch+':calendar',ordinal,at,cut)
  m=s['market']['value'];m['bid']=dec(bid);m['ask']=dec(ask);m['lastTrade']=dec(trade);m['feedGeneration']=field(epoch)
  for k in('quoteReceipt','tradeReceipt','feedReceipt'):m[k]=field(receipt(TEMPLATE_RECEIPT,epoch,ordinal,at,cut))
  m['eventCoverageStartNs']=number(1793746800000000000);m['eventCoverageEndNs']=number(1793919600000000000);m['eventCoverageReceipt']=field(receipt(TEMPLATE_RECEIPT,epoch+':calendar',ordinal,at,cut));m['eventCoverageReceipt']['value']['sourceVersion']=field('ControlledCalendar.v1');m['currentIndicators']=indicators(m['currentIndicators'],spec['ema'],at//INTERVAL*INTERVAL,epoch)
  if code==focus and kind=='Unavailable':m['currentIndicators']['value']['atr14']=missing()
  s['dcIndicators']=indicators(s['dcIndicators'],spec['ema'],(spec['at']-60000000000)//INTERVAL*INTERVAL-INTERVAL,epoch+':dc')
  b=body(s);w=b['wave']['value'];isup=spec['wave']=='Up';threshold=Decimal(10 if code in('MorningBull','AfternoonBullFade')else 15);w['clockId']=field('Bull.ATRmax10'if code in('MorningBull','AfternoonBullFade')else 'Bear.Fixed15');w['direction']=field(spec['wave']);w['lockedThreshold']=dec(str(threshold));w['dc']=event(TEMPLATE_EVENT,1400,spec['at']-60000000000,spec['dc'],epoch);w['dcInRth']=field({'value':True});watermark=receipt(TEMPLATE_RECEIPT,epoch,ordinal,at,cut);w['knownThrough']=field(watermark);distance=(Decimal(trade)-Decimal(spec['dc']))*(1 if isup else -1)
  for k,fraction in[('first15Crossing',Decimal('.15')),('first25Crossing',Decimal('.25')),('firstHalfCrossing',Decimal('.5')),('firstExtension',Decimal(1)),('firstStrictAboveFullThreshold',Decimal(1))]:
   occurred=distance>=threshold*fraction
   if k in('firstExtension','firstStrictAboveFullThreshold'):occurred=distance>threshold
   wait_distance=(Decimal(spec['waitingTrade'])-Decimal(spec['dc']))*(1 if isup else -1);earlier=wait_distance>=threshold*fraction and (k not in('firstExtension','firstStrictAboveFullThreshold')or wait_distance>threshold);w[k]=event(TEMPLATE_EVENT,1405 if earlier else 1407,spec['at']-2000000000 if earlier else spec['at'],spec['waitingTrade']if earlier else spec['trade'],epoch)if occurred else noevent(watermark)
  w['replacement']=noevent(watermark)
  if code=='MorningBull':stamp(b['guard'],epoch+':guard',1,prepared_at);b['features']['value']['first15DownsideT']=missing()if kind=='Waiting'else f64(.1,'ratio')
  if code!='MorningBear':b['history']=history(code,epoch);b['pressure']=clone(PRESSURE);retime(b['pressure'],at);stamp(b['pressure'],epoch+':pressure',ordinal,at);b['pressure']['value']['maximumSourceNs']=number(at)
  else:b['signalIndicators']=indicators(b['signalIndicators'],spec['ema'],at//INTERVAL*INTERVAL,epoch+':signal')
  if code=='AfternoonBearExtension':b['originalEventWindow']=field(clone(ins['windows']['value']['items'][0]))
  prior=s['priorContext']['value'];prior['opportunityKey']=field(epoch+':'+code+':dc1400');prior['knownConsumed']=missing()if kind=='Later'else field({'value':False})
  cfg=s['configuration']['value'];cfg['effectiveStartNs']=number(prepared_at);cfg['effectiveEndNs']=number(1793829600000000000);cfg['contentSha256']=missing();cfg['riskPolicy']=clone(original['configuration']['value']['riskPolicy']);cfg['bundleId']=field(case_namespace+':configuration')
  cat=s['catalog']['value'];cat['effectiveStartNs']=number(prepared_at);cat['effectiveEndNs']=number(1793829600000000000);cat['receipt']=field(receipt(TEMPLATE_RECEIPT,epoch+':catalog',1,prepared_at))
  config_bytes=raw(cfg);config_sha=__import__('hashlib').sha256(config_bytes).hexdigest();cfg['contentSha256']=field(config_sha);s['configuration']['sourceReceipt']=receipt(TEMPLATE_RECEIPT,epoch+':configuration',1,prepared_at);s['configuration']['sourceReceipt']['payloadSha256']=field(config_sha)
  ext=s['extensions'];ext['ES.Daily.SyntheticControlledCaseInputs.v1']['value']['configurationObservation']=typed('String',config_sha);r=ext['ES.Daily.ResolvedProtectionConstruction.v1']['value'];r['profilePayloadSha256']=typed('String',config_sha);r['configurationSha256']=typed('String',config_sha);r.pop('contentHash');r['contentHash']=typed('String',digest({'type':'Map','value':r}))
  a=ext['ES.Daily.CapturedRiskSizingAuthority.v1']['value'];a['namespace']=typed('String',case_namespace);a['evaluationScopeId']=typed('String',alias);a['receipt']=project(receipt(TEMPLATE_RECEIPT,epoch+':financial-observation',ordinal,at,cut));authority=a['authority']['value'];authority['evaluatedAtUtcTicks']=typed('Integer',str(621355968000000000+at//100));authority['validUntilUtcTicks']=typed('Integer',str(621355968000000000+(at+5000000000)//100))
  s['provenance']['value']['sourceModelId']=field('ExplicitSyntheticNativeCalendarH2Capacity.v1');s['provenance']['value']['derivationId']=field('SP10.Matrix.DataOnly.NoEvaluation.v1');s['snapshotHash']=None;s['snapshotHash']=digest(s,True);result.append((s,config_bytes))
 return result,at,ordinal

def main():
 target=Path(sys.argv[1]).resolve()if len(sys.argv)>1 else ROOT/'.artifacts/sp10/matrix-cases-v1'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
 if target.exists():raise FileExistsError(target)
 target.mkdir(parents=True);index=[]
 for focus in TARGETS:
  for mode in('StatefulOneShot','OutsideWindow','Unavailable'):
   alias=focus+'.'+mode;directory=target/alias;directory.mkdir();(directory/'configuration').mkdir();(directory/'sources').mkdir();profile='StatefulSnapshotSequence'if mode=='StatefulOneShot'else 'SnapshotDecision';namespace=PRODUCER+':'+alias;groups=[];snapshots=[];scenario=[];configs={};steps=['Waiting','Selected','Later']if mode=='StatefulOneShot'else [mode]
   for kind in steps:
    entries,at,ordinal=build_group(alias,focus,kind,namespace);group_id=entries[0][0]['identity']['groupId'];groups.append({'alias':focus+'.'+kind,'groupId':group_id,'kind':kind});snapshots.extend(s for s,_ in entries)
    for s,data in entries:configs[s['identity']['strategyCode']]=(data,s['configuration']['value']['contentSha256']['value'])
    item={'itemId':kind,'eventNs':number(at,'ns')['value'],'sourceSequence':number(ordinal,'ordinal')['value'],'priority':0,'kind':'EvaluateSnapshotGroup','input':typed('String',group_id),'releaseAfterBarrier':None};scenario.append(item)
    if kind=='Selected'and mode=='StatefulOneShot':duplicate=clone(item);duplicate['itemId']='SelectedDuplicateDelivery';duplicate['priority']=1;scenario.append(duplicate)
   case=clone(base);case['caseId']='SP10.Matrix.'+alias+'.v1';case['profile']=profile;case['snapshots']=snapshots;case['scenario']=scenario;case['effectPolicy']=load(FROZEN/'profiles'/profile/'effect-policy.json');case['clock']['mappingId']='SP10.Matrix.OriginalIdentity.v1';case['freshState']['namespace']=namespace;case['freshState']['resourceRecipeId']=profile+'.Resources.v1';case['operatorConfigurationPreparation']=[]
   for code,(data,h)in configs.items():path='configuration/'+code+'.json';(directory/path).write_bytes(data);case['operatorConfigurationPreparation'].append(dict(kind='SyntheticControlledConfiguration.v1',id=code,contentSha256=h,locator=path))
   model={'schema':'IFM.SP10.AuthoredMatrixSource.v1','classification':'SyntheticControlled','caseAlias':alias,'focusTarget':focus,'marketNativeInputs':SOURCES[focus],'sessionModel':'CME weekday RTH on2026-11-04; explicitly authored source publications','h2Model':'Five explicitly authored complete prior-session observations;5resolved/2failed, severity0.4; no trained-history claim','financialModel':'Authored complete scoped capacity observation, not grant/broker authority','originalSp02Sha256':sha(BASE/'sources/sp02-opening-facts.json'),'frozenWorkerManifestSha256':sha(FROZEN/'runtime-package-SnapshotDecision.json'),'strategyEvaluated':False,'expectedAssertionsRead':False}
   model_bytes=raw(model);(directory/'sources/authored-inputs.json').write_bytes(model_bytes);source_ref=dict(kind='SyntheticControlledMatrixSource.v1',id=alias,contentSha256=__import__('hashlib').sha256(model_bytes).hexdigest(),locator='sources/authored-inputs.json');case['causalSourceManifests'].append(source_ref);case['freshState']['reusableImmutablePreparation'].append(source_ref);case['provenance']['sourceModelId']=field('ExplicitSyntheticNativeCalendarH2Capacity.v1');case['contentHash']='';case['contentHash']=digest(case,True)
   (directory/'case.json').write_bytes(raw(case));(directory/'clock.json').write_bytes(raw(case['clock']));(directory/'effect-policy.json').write_bytes(raw(case['effectPolicy']));coverage={'schema':'IFM.SP10.MatrixDeliveryCoverage.v1','caseAlias':alias,'focusTarget':focus,'profile':profile,'groups':groups,'duplicateItemIds':['SelectedDuplicateDelivery']if mode=='StatefulOneShot'else [],'requiredEventTypes':case['requiredEvents'],'optionalSelectionGroupEvent':'NotProducedBySelectedProfile','strategyEvaluations':0};(directory/'coverage.json').write_bytes(raw(coverage));index.append({'caseAlias':alias,'directory':str(directory),'caseSha256':sha(directory/'case.json'),'caseContentHash':case['contentHash'],'profile':profile,'uniqueGroups':len(groups)})
 (target/'input-index.json').write_text(json.dumps({'schema':'IFM.SP10.MatrixInputIndex.v1','status':'AuthoredNotEvaluated','cases':index,'strategyEvaluations':0,'expectedAssertionsReadByInputAuthor':False,'originalSp02Preserved':True},indent=2)+'\n');print(json.dumps({'Root':str(target),'Cases':len(index),'UniqueGroups':sum(x['uniqueGroups']for x in index),'StrategyEvaluations':0}))
if __name__=='__main__':main()
