"""Independent read-only, exact cold-source classification. Never changes decisions."""
import math,struct,re

def present(field):
 if field.get('status')!='Present' or field.get('value') is None:raise ValueError('not present')
 return field['value']
def integer(field):
 n=present(field)
 if n['numericType']!='Int64':raise ValueError('not int64')
 text=n['exactText']
 if not isinstance(text,str) or not re.fullmatch(r'[0-9]+',text):raise ValueError('not unsigned decimal int64')
 result=int(text)
 if not 0<result<=9223372036854775807:raise ValueError('outside positive int64')
 return result
def normal_number(field):
 n=present(field)
 if n['numericType']!='Float64' or n['producerVersion']!='ActualNormalAccumulator.ResearchSource.v1':raise ValueError('not original accumulator')
 bits=n['bitsHex']
 if not isinstance(bits,str) or not re.fullmatch(r'[0-9A-Fa-f]{16}',bits):raise ValueError('not IEEE754 hex64')
 value=struct.unpack('>d',bytes.fromhex(bits))[0]
 if not math.isfinite(value) or value<=0:raise ValueError('not positive finite')
 return value

def classify(snapshot,record,source_sha):
 try:
  if not re.fullmatch(r'[0-9a-f]{64}',source_sha):return None
  if record['identity']!=snapshot['identity'] or record['snapshotHash']!=snapshot['snapshotHash']:return None
  if (record['executionStatus'],record['operator'],record['businessDecision'],record['reasonCode'])!=('Evaluated','RegimeDiscovery','InputUnavailable','RD.INPUT_UNAVAILABLE'):return None
  if record.get('incidentCategory') is not None:return None
  if any(field!='DcIndicators.UsableCohort' for c in record['checks'] for field in c['missingFields']):return None
  missing=[c for c in record['checks'] if c['state']=='InputUnavailable']
  if len(missing)!=1 or missing[0]['missingFields']!=['DcIndicators.UsableCohort']:return None
  if missing[0]['ruleCode']!='RD.INPUT_UNAVAILABLE':return None
  dc=present(snapshot['dcIndicators'])
  if present(dc['valid'])['value'] is not True or present(dc['warm'])['value'] is not False:return None
  absent=[]
  for period in (20,50,200):
   f=dc['ema'+str(period)]
   if f['status']=='NotCaptured' and f.get('value') is None and f.get('reason')==f'Actual causal EMA{period} seed is incomplete.':absent.append(period)
   else:normal_number(f)
  if absent not in [[200],[50,200],[20,50,200]]:return None
  normal_number(dc['atr14'])
  cut=present(snapshot['observationCut']);ordinal=integer(cut['sourceOrdinal']);knowledge=integer(cut['knowledgeCutNs'])
  bar=integer(dc['barEndNs']);published=integer(dc['publishedNs']);available=integer(dc['availableNs'])
  if not (bar<=9223372036854775807-1000000000 and bar+1000000000==published==available and available<=knowledge):return None
  for name in ['emaReceipt','atrReceipt']:
   receipt=present(dc[name])
   if present(receipt['sourceId'])!='ResearchCausalCompletedBar/'+source_sha:return None
   if present(receipt['payloadSha256'])!=source_sha:return None
   if present(receipt['sourceVersion'])!='Declared.CompletedBarPlusOneSecond.PublicationAvailability.v1':return None
   if present(receipt['clockDomain'])!='HistoricalModeledAvailability.UTC':return None
   if not 0<integer(receipt['sourceOrdinal'])<=ordinal:return None
   if integer(receipt['calculatedNs'])!=available or integer(receipt['availableNs'])!=available:return None
  return dict(DecisionId=record['decisionId'],SnapshotHash=snapshot['snapshotHash'],MissingSeedPeriods=absent,AvailableNs=available,BarEndNs=bar,PublishedNs=published,SourceOrdinal=ordinal,Identity=record['identity'],KnowledgeCutNs=knowledge,SourceSha256=source_sha,Classification='EvaluatedWithSourceUnavailable')
 except (KeyError,ValueError,TypeError,OverflowError,struct.error):return None
