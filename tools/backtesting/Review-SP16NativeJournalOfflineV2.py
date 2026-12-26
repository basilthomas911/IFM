"""Offline original-source review. No database, native or strategy invocation.
Command summaries come from a separately pinned, data-only genuine MessagePack codec.
"""
import argparse,base64,hashlib,importlib.util,json,struct,uuid,os
from decimal import Decimal
from pathlib import Path
ORIGINAL_SHA='2b3f567db499cd021a9b9b22f8374e4dfb7eeeb1348c131f0c08e97a055ac54d'
EMPTY_FINANCE=hashlib.sha256(b'[]').hexdigest()
NORMAL_SEQUENCES={"public."+n.lower() for n in '''FuturesTickData_TickId FuturesOptionTickData_TickId FuturesItiSignal_SequenceId ReservedPredictiveClassData_SequenceId ReservedPredictiveDeltaData_SequenceId FuturesTradeSignal_SequenceId SpreadDistribution_Id TradePlan_SequenceId OptionTradeSpreadData_SequenceId StreamingRequest_RequestId MarketDataFeed_RequestId TradePlacementSignal_SequenceId FundTransaction_TransactionId FuturesIntraDay_SequenceId FuturesOptionTickPriceData_TickId Fund_FundId Trade_OrderId Trade_TradeId ScheduledJob_JobId Portfolio_PortfolioId PortfolioPolicy_PolicyId Reference_TradeStrategyFamilyId MarketDataService_WatchdogStatusLogId Reference_TradeStrategySymbolId PortfolioLedger_BookId PortfolioLedger_AccountId PortfolioLedger_JournalId PortfolioLedger_TransactionId'''.split()}
def io_path(p):
 p=Path(p).absolute();return Path('\\\\?\\'+str(p)) if os.name=='nt' and not str(p).startswith('\\\\?\\') else p
def sha(p):
 h=hashlib.sha256()
 with io_path(p).open('rb') as stream:
  while chunk:=stream.read(1048576):h.update(chunk)
 return h.hexdigest()
def pin(p):return dict(Path=str(Path(p).absolute()),Length=io_path(p).stat().st_size,Sha256=sha(p))
def load(p,cap=134217728):
 if not 0<io_path(p).stat().st_size<=cap:raise ValueError('BoundedOriginalInput:'+str(p))
 return json.loads(io_path(p).read_text(encoding='utf-8-sig'),parse_float=Decimal)
def require(value,name):
 if not value:raise ValueError(name)
def mapping_codec(path):
 spec=importlib.util.spec_from_file_location('mapping_codec',path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
def original_frames(raw,check=require):
 check(len(raw)<=1048576 and hashlib.sha256(raw).hexdigest()==ORIGINAL_SHA,'ExactPreservedRawDbn')
 check(raw[:4]==b'DBN\x03','OriginalDbnVersion3');offset=8+struct.unpack_from('<I',raw,4)[0];frames=[]
 while offset<len(raw):
  size=raw[offset]*4;check(size==368 and raw[offset+1]==10 and offset+size<=len(raw),'ExactMbp10RawRecord');b=raw[offset:offset+size];ordinal=len(frames)+1;trade=b[28]==ord('T');check(b[28] in (84,77),'OriginalTradeOrBookModification')
  publisher=struct.unpack_from('<H',b,2)[0];instrument=struct.unpack_from('<I',b,4)[0];event=struct.unpack_from('<q',b,8)[0];receive=struct.unpack_from('<q',b,32)[0]
  f=dict(Source=1,Sequence=ordinal,Ordinal=ordinal,AvailableNs=max(event,receive),EventNs=event,ReceiveNs=receive,Instrument=instrument,ProviderSequence=struct.unpack_from('<I',b,44)[0],Publisher=publisher,Schema=2,QuoteFlags=0,Presence=3 if trade else 1,Warmup=0,TradeFlags=0,Bid=struct.unpack_from('<q',b,48)[0],Ask=struct.unpack_from('<q',b,56)[0],BidSize=struct.unpack_from('<I',b,64)[0],AskSize=struct.unpack_from('<I',b,68)[0],BidCount=struct.unpack_from('<I',b,72)[0],AskCount=struct.unpack_from('<I',b,76)[0],Price=struct.unpack_from('<q',b,16)[0] if trade else 0,TradeSize=struct.unpack_from('<I',b,24)[0] if trade else 0,DeltaNs=struct.unpack_from('<i',b,40)[0] if trade else 0,Action=b[28] if trade else 0,Side=b[29] if trade else 0,DbnFlags=b[30] if trade else 0,Depth=b[31] if trade else 0)
  check(publisher==1 and instrument==10252,'ExactOriginalInstrumentPublisher');frames.append(f);offset+=size;check(len(frames)<=4096,'FiniteRawFrames')
 check(len(frames)==1710 and sum(bool(f['Presence']&2) for f in frames)==1706,'Original1710Frames1706Trades4Quotes');return frames
def financial_dimension(o,check=require):
 check(o['Complete'] is True and o['HasUnclassifiedRows'] is False and o['HasFinancialEffects'] is False and o['FinancialStateSha256']==EMPTY_FINANCE and o['Diagnostics']==[],'CompleteIndependentlyClassifiedEmptyFinancialDimension')
 for s in o['Sequences']:
  if s['Name'] in NORMAL_SEQUENCES:check(s['Start']==1 and s['Increment']==100 and s['LastValue']==1 and s['Called'] is False,'UntouchedNormalSequence:'+s['Name'])
  elif s['Name'] in {'public.entity_type_id_entitytypeid_seq','public.event_name_id_eventnameid_seq','public.event_log_eventversion_seq'}:check(s['Start']==s['Increment']==1 and 1<=s['LastValue']<=65536,'OriginalSourceIdentitySequence:'+s['Name'])
  elif s['Name']=='public.futures_iti_input_journal_input_id_seq':check(s['Start']==s['Increment']==s['LastValue']==1 and s['Called'] is False,'UntouchedOriginalItiWalSequence')
  else:check(False,'UnknownSequenceCannotBeEmptyFinancialDimension:'+s['Name'])
 check(len(o['Tables'])<=128 and sum(t['Rows'] for t in o['Tables'])<=32768,'FiniteObservedTablesAndRows')
def validate_source(operation,decoded,frames,codec,check=require,typed_events=None):
 check(operation['Accepted'] is True and operation['Joined'] is True and operation['PrimaryFailure'] is None and operation['CleanupFailure'] is None,'ActualSourceCompletedJoined')
 check(operation['StrategyEvaluated'] is False and operation['FinancialLifecycleExecuted'] is False,'NoStrategyOrFinancialEvaluation')
 before,after=operation['Before'],operation['After'];financial_dimension(before,check);financial_dimension(after,check)
 check(before['Tables']==[] and before['Events']==[],'GenuineFreshEmptyPreSourceDatabase');check(before['Database']==after['Database'] and before['Principal']==after['Principal'],'SameControllerObservedDatabasePrincipal')
 source=operation['ActualSource'];check(source['Scope']=='SP16.ActualNativeSourceJournalOnly.v1' and not source['StrategyEvaluated'] and not source['FinancialLifecycleExecuted'] and not source['FullFeedIntegrationQualified'],'SourceOnlyNoFullFeedClaim')
 validate_materials(source,check)
 acks=source['Acknowledgments'];journal=source['ActualAcknowledgedJournalFrames'];commands=source['ActualOriginalCommands'];summaries=decoded['Commands'];check(len(acks)==len(journal)==1710 and len(commands)==len(summaries)==1706,'AllRawAcksOnlyTradeCommands')
 check(decoded['Schema']=='IFM.SP16.ActualFrozenCommandDecode.v1' and decoded['CommandCount']==1706 and 0<decoded['TotalOriginalBytes']<=67108864 and decoded['StrategyEvaluations']==decoded['DatabaseOperations']==decoded['NativeStarts']==0,'BoundedDataOnlyOriginalCommandDecoder')
 check(len({c['OriginalCommandId'] for c in commands})==1706 and len({c['OriginalPublicationId'] for c in commands})==1706,'UniqueOriginalCommandAndPublicationIds')
 events=after['Events'];check(len(events)<=32768 and [e['StreamVersion'] for e in events]==list(range(1,len(events)+1)) and len({e['Id'] for e in events})==len(events),'ContiguousUniqueOriginalSourceStream')
 allowed={'TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionStateSnapshottedEvent','TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyFramesObservedEvent'};check(all(e['EventType'].split(',')[0] in allowed for e in events),'OnlyActualSourceEventTypes')
 sqlframes={(e['Id'],e['StreamVersion'],f['JournalOrdinal']):f for e in events for f in e['NativeFrames']};check(len(sqlframes)==sum(len(e['NativeFrames']) for e in events)==1706,'AllUniqueSqlNativeFrames')
 native=0;revision=0;seen=set();epoch=source['NativeEpoch'];committed=source['ActualCommittedSource']
 for index,(expected,ack,row) in enumerate(zip(frames,acks,journal,strict=True),1):
  check(ack['OriginalRawOrdinal']==row['OriginalRawOrdinal']==index and ack['AssignedNativeSequence']==row['ActualApplySequence']==index,'RawAndApplyCoordinate:'+str(index))
  applied=ack['OriginalAppliedPublicFieldsJson'];check(hashlib.sha256(applied.encode()).hexdigest()==ack['OriginalAppliedPublicFieldsSha256']==row['OriginalPublicFieldsSha256'],'OriginalAppliedDigest:'+str(index));check(json.loads(applied)==expected,'IndependentOriginalRawFields:'+str(index))
  check(ack['OriginalProviderSequence']==row['ProviderSequence']==expected['ProviderSequence'] and all(row[k]==expected[k] for k in ['EventNs','ReceiveNs','AvailableNs']),'ProviderAndNanosecondCoordinates:'+str(index))
  pubs=ack['ApplyPublications'];check(row['ActualPublicationSha256']==[v['Sha256'] for v in pubs],'CopiedApplyPublicationRoster:'+str(index));pubsdecoded=[codec.decode_publication(v) for v in pubs];assoc=row['OriginalAssociations'];revision+=len(pubs)
  cut=ack['ReadCutFrozenDuringOriginalFrame'];check(cut['ValueDate']=='2026-11-04' and cut['Revision']==revision and len(cut['Values'])==1 and cut['Values'][0]==pubs[-1] and codec.instant_ns(cut['AtUtc'])==(expected['AvailableNs']+99)//100*100,'ReadCutBeforeAnyLaterOriginalAdvance:'+str(index))
  for pub in pubsdecoded:
   fields=pub['Fields'];check(pub['Instrument']==10252 and pub['Publisher']==1 and pub['Generation']==epoch and fields[1]==expected['ProviderSequence'] and fields[2]==expected['EventNs']//100 and fields[3]==expected['ReceiveNs']//100 and fields[5]==fields[9]==1 and all(fields[n]==expected[k] for n,k in [(6,'Bid'),(7,'BidSize'),(8,'BidCount'),(10,'Ask'),(11,'AskSize'),(12,'AskCount')]),'OriginalQuoteFieldsInNativeAbi:'+str(index))
  if expected['Presence']&2:
   native+=1;check(len(assoc)==1,'ExactlyOneTradeAssociation:'+str(index));r=commands[native-1];s=summaries[native-1];a=assoc[0];c=a['Committed'];f=c['Frame']
   check(r['NativeTradeEpoch']==a['NativeEpoch']==epoch and r['NativeTradeOrdinal']==a['NativeOrdinal']==native and r['OriginalEventNs']==a['OriginalEventNs']==expected['EventNs'],'DistinctRawNativeCoordinate:'+str(index))
   check(r['OriginalCommandId']==a['CommandId']==s['CommandId'] and r['FrozenCommandSha256']==a['CommandSha256']==s['OriginalSha256'],'FrozenCommandBeforeAck:'+str(index))
   m=r['OriginalCommand'];raw=base64.b64decode(m['Base64'],validate=True);check(len(raw)==m['Bytes']==s['OriginalBytes'] and hashlib.sha256(raw).hexdigest()==m['Sha256']==r['FrozenCommandSha256'],'RetainedIntermediateCommandBytes:'+str(index))
   validate_command(s,r,expected,native,epoch,codec,check)
   check(c['Session']==committed['Session'] and c['JournalEpoch']==committed['JournalEpoch'] and f['Ordinal']==native and f['OriginalNativeOrdinal']==native and f['OriginalNativeEpoch']==epoch and f['OriginalNativeObservationId']==r['OriginalCommandId'] and not f['SourceUnqualified'],'CommittedSourceOnlyFrameIdentity:'+str(index))
   key=(c['FramesObservedId'],c['FramesObservedRevision'],f['Ordinal']);check(key in sqlframes and key not in seen,'CommittedGuidStreamRevisionBeforeAck:'+str(index));seen.add(key);observed=sqlframes[key]
   check(observed['NativeEpoch']==epoch and observed['NativeOrdinal']==native and observed['OriginalObservationId']==r['OriginalCommandId'] and observed['EventNs']==expected['EventNs'] and Decimal(observed['Price'])==Decimal(expected['Price'])/Decimal(1000000000) and observed['Size']==expected['TradeSize'],'IndependentSqlPayloadEqualsPreAckReceipt:'+str(index))
   trades=[p for p in pubsdecoded if p['Kind']==2 and p['Update'] in (2,3)];check(len(trades)==1 and trades[0]['NativeTradeOrdinal']==native and trades[0]['NativeTradeStreamEpoch']==epoch and trades[0]['TradeProviderSequence']==expected['ProviderSequence'],'ActualNativeAbiTradeCoordinate:'+str(index))
   t=trades[0]['Fields'];check(t[15]==expected['EventNs']//100 and t[16]==expected['ReceiveNs']//100 and t[17]==expected['Price'] and t[18]==expected['TradeSize'],'OriginalTradeFieldsInNativeAbi:'+str(index))
  else:check(assoc==[] and row['ActualSourceReplayFrameId'] is None and all(p['Kind']!=2 for p in pubsdecoded),'QuoteOnlyNeverCreatesTradeAssociation:'+str(index))
 check(len(seen)==len(sqlframes) and committed['SourceFrames']==1706 and committed['TradeDecisions']==committed['Settlements']==0 and committed['CapacityDecisionId'] is None,'CompleteFinalSourceCutNoFinancialDecision')
 validate_session_revisions(operation,typed_events,check)
 return dict(RawFrames=1710,NativeTrades=native,QuoteOnly=4,OriginalCommands=len(commands),CommittedFrames=len(sqlframes),OriginalEvents=len(events),StateSnapshots=1707,FrameEvents=1706,DomainRevision=committed['CommittedRevision'],EventStreamRevision=len(events))
def validate_session_revisions(operation,typed,check=require):
 check(typed is not None and typed['Schema']=='IFM.SP16.ActualOriginalSourceEventDecode.v1' and typed['DatabaseOperations']==typed['StrategyEvaluations']==typed['NativeStarts']==0,'ActualBoundedTypedOriginalEventDecodeRequired')
 source=operation['ActualSource'];committed=source['ActualCommittedSource'];events=operation['After']['Events'];commands=source['ActualOriginalCommands'];rows=typed['Rows'];n=len(commands)
 check(0<n<=2047 and len(events)==len(rows)==1+2*n,'ExactActivationPlusStateAndFrameEventRoster')
 check([e['StreamVersion']for e in rows]==list(range(1,2*n+2)) and len({e['Id']for e in rows})==len(rows),'TypedContiguousUniqueStreamRoster')
 state_name='TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionStateSnapshottedEvent';frame_name='TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyFramesObservedEvent'
 for actual,observed in zip(rows,events,strict=True):
  check(all(actual[k]==observed[k]for k in ['EventVersion','StreamVersion','Id','PayloadSha256']) and actual['Session']==committed['Session'],'TypedOriginalPayloadIdRevisionScopeBound')
  expected_kind='State' if observed['EventType'].split(',')[0]==state_name else 'Frame' if observed['EventType'].split(',')[0]==frame_name else 'Unknown'
  check(actual['Kind']==expected_kind and expected_kind!='Unknown','TypedSourceTypeEqualsIndependentSqlType')
 states=[rows[0]]+[rows[2*i-1]for i in range(1,n+1)];frames=[rows[2*i]for i in range(1,n+1)]
 check([x['Kind']for x in states]==['State']*(n+1) and [x['Kind']for x in frames]==['Frame']*n,'OneActivationThenExactStateFramePairs')
 session=committed['Session'];session_key=uuid.UUID(session['ScopeId']).hex+'/'+session['Date']+'/'+session['Contract']+'/'+session['SourceLineage'];epoch=source['NativeEpoch'];journal=committed['JournalEpoch'];activation=states[0]['CommandId']
 def identity(*parts):return str(uuid.UUID(bytes_le=hashlib.sha256('|'.join(parts).encode()).digest()[:16]))
 def opshash(values):return hashlib.sha256(''.join(uuid.UUID(v).hex+':'+kind+';'for v,kind in values).encode('ascii')).hexdigest()
 batch_ids=[identity('es-daily-native-batch',session_key,uuid.UUID(epoch).hex,str(i),str(i))for i in range(1,n+1)]
 check(activation not in batch_ids and states[0]['Id']==identity('es-daily-session',session_key,uuid.UUID(activation).hex),'ActualActivationOriginalIdentity')
 for i,state in enumerate(states):
  retained=batch_ids[max(0,i-512):i];expected_ops=[(activation,'O')]+[(v,'N')for v in retained]
  check(state['DomainRevision']==i+1 and state['LastOrdinal']==i and state['OperationCount']==1+min(i,512) and state['NativeOperationCount']==min(i,512) and state['NativeOperationsPruned']==max(0,i-512) and state['OperationCount']+state['NativeOperationsPruned']==state['DomainRevision'] and state['OrderedOperationsSha256']==opshash(expected_ops),'DomainCommandRevisionAndExactRetainedOperationConservation:'+str(i))
  check(state['CaptureOnly'] is True and state['SourceEpoch']==journal and state['TradeDecisions']==state['Settlements']==state['NewDecisionIds']==0 and state['CapacityDecisionId'] is None and state['PortfolioAbsent'] is True and state['GuardAbsent'] is True and state['AccountAlias']=='' and state['PortfolioId']==state['FundId']==state['AssignmentRevision']==0 and state['AssignmentId']=='00000000-0000-0000-0000-000000000000','EachActualStateRemainsNonFinancial:'+str(i))
  if i==0:check(state['NativeCursor'] is None and state['LastEventNs']==0 and events[0]['Frames']==0 and events[0]['NativeFrames']==[],'ActualActivationDomainRevisionOneNoSourceFrames');continue
  frame=frames[i-1];observed=events[2*i];command=commands[i-1];batch=batch_ids[i-1];cursor=state['NativeCursor']
  check(state['CommandId']==frame['CommandId']==batch and state['Id']==identity('es-daily-session',session_key,uuid.UUID(batch).hex) and frame['Id']==identity('es-daily-source-frames',session_key,uuid.UUID(batch).hex),'IndependentNormalBatchAndEventIdentity:'+str(i))
  check(frame['SessionRevision']==state['DomainRevision']==i+1 and frame['PreviousOrdinal']==i-1 and frame['PreviousNs']==states[i-1]['LastEventNs'] and len(frame['Frames'])==observed['Frames']==1 and frame['SourceEpoch']==journal and frame['FactCalibrationReceiptSha256']==committed['CalibrationReceiptSha256'],'FrameReferencesDomainRevisionNotStreamVersion:'+str(i))
  check(cursor==frame['NativeCursor'] and cursor['Epoch']==epoch and cursor['FirstOrdinal']==cursor['LastOrdinal']==i and cursor['SourceIds']==[command['OriginalCommandId']] and cursor['EntryAllowed'] is False and cursor['IndicatorsUnavailable'] is True,'ExactFactsOnlyCurrentNativeCursor:'+str(i))
  f=frame['Frames'][0];o=observed['NativeFrames'][0]
  check(f['Ordinal']==o['JournalOrdinal']==i and f['EventNs']==o['EventNs']==state['LastEventNs']==command['OriginalEventNs'] and Decimal(str(f['Price']))==Decimal(str(o['Price'])) and f['Size']==o['Size'] and f['OriginalNativeEpoch']==o['NativeEpoch']==epoch and f['OriginalNativeOrdinal']==o['NativeOrdinal']==i and f['OriginalNativeObservationId']==o['OriginalObservationId']==command['OriginalCommandId'] and f['SourceUnqualified'] is False,'TypedOriginalFrameEqualsBeforeAckAndIndependentSql:'+str(i))
 final=typed['FinalSnapshot'];body=final['Definition'];last=states[-1]
 check(final['StreamVersion']==last['StreamVersion']==2*n and final['EventVersion']==last['EventVersion'] and final['Id']==last['Id'] and final['CommandId']==last['CommandId'] and final['PayloadSha256']==last['PayloadSha256'] and body['Id']==committed['Session'],'ActualFinalSnapshotBodyBoundToOriginalPayload')
 check(body['Revision']==committed['CommittedRevision']==last['DomainRevision']==1+n and rows[-1]['StreamVersion']==len(events)==1+2*n and body['LastOrdinal']==committed['SourceFrames']==n and body['LastEventNs']==committed['LastEventNs']==last['LastEventNs'],'DistinctExactDomainAndEventStreamFinalRevisions')
 check(body['NativeOperationsPruned']==max(0,n-512) and len(body['Operations'])==1+min(n,512) and opshash([(x['CommandId'],'N'if x['NativeSource']else'O')for x in body['Operations']])==last['OrderedOperationsSha256'] and body['NativeCursor']==last['NativeCursor'] and body['NativeFactCalibrationReceiptSha256']==committed['CalibrationReceiptSha256'],'FinalBodyOperationPruningAndNativeSourceConservation')
 check(body['Decisions']==body['Settlements']==final['NewDecisionIds']==[] and body['CapacityDecisionId'] is None and body['Activation']['CaptureOnly'] is True and body['Activation']['SourceEpoch']==journal and body['Activation']['Portfolio'] is None and body['Activation']['Guard'] is None,'FinalBodyContainsNoFinancialDecisionOrAuthority')

def validate_materials(source,check=require):
 prefix='TomasAI.IFM.Domain.MarketData.Feed.Shared.'
 names={prefix+n for n in ['Events.FuturesSessionStatisticsUpdatedRealtimeEvent','TickAggregation.LiveTickTradeServiceEvent','TickAggregation.LiveTickQuoteServiceEvent','TickAggregation.Events.FuturesTickTradeDataChangedEvent','TickAggregation.Events.FuturesTickQuoteDataChangedEvent','FuturesMarketPrice.Events.FuturesTradeReplayBatchRealtimeEvent','FuturesMarketPrice.Events.FuturesMarketPriceUpdatedRealtimeEvent']}
 values=source['OriginalAssembledMaterials'];check(0<len(values)<=65536,'BoundedActualNormalAssemblerRoster');total=0;market=set()
 for item in values:
  check(item['EventType'].split(',')[0] in names and item['Encoding']=='TypedMessagePack.ContractlessStandard.v1' and 0<item['OriginalBytes']<=1048576,'OnlyDeclaredOriginalNormalAssemblerType')
  b=base64.b64decode(item['OriginalMessagePackBase64'],validate=True);total+=len(b);check(len(b)==item['OriginalBytes'] and total<=67108864 and hashlib.sha256(b).hexdigest()==item['MessagePackSha256'],'ExactOriginalAssembledBytes')
  check(item['OriginalSourceDataset']=='GLBX.MDP3' and item['OriginalSourceGenerationId'] in (None,source['NativeEpoch']) and item['Origin']['Generation']==source['NativeEpoch'] and item['Origin']['ReplayFrameId'] and item['Origin']['ReplayMessageId'],'ActualOriginalAssemblerSourceAndFrameProvenance')
  if item['EventType'].split(',')[0]==prefix+'FuturesMarketPrice.Events.FuturesMarketPriceUpdatedRealtimeEvent':market.add(item['MessagePackSha256'])
 check(all(c['OriginalPublicationSha256'] in market for c in source['ActualOriginalCommands']),'EveryOriginalCommandBoundRetainedNormalAssembledPublication')
def validate_command(s,r,raw,native,epoch,codec,check=require):
 check(s['ContractId']=='ES20261218' and s['ValueDate']=='2026-11-04' and s['TimePeriod']=='Daily' and s['InputsFrozen'] and s['RequireDailyAtr'] and not s['DailyAtrPresent'],'GenuineNormalSourceOnlyFrozenInputs:'+str(native))
 cursor=s['SourceCursor'];obs=s['Observation']
 check(cursor['Dataset']=='GLBX.MDP3' and cursor['PublisherId']==1 and cursor['InstrumentId']==10252 and cursor['Epoch']==epoch and cursor['Ordinal']==native and cursor['SourceSequence']==raw['ProviderSequence'],'ExactDecodedCommandCursor:'+str(native))
 check(codec.instant_ns(cursor['EventAtUtc'])==raw['EventNs']//100*100 and codec.instant_ns(cursor['ReceivedAtUtc'])==raw['ReceiveNs']//100*100 and obs['EventTimestampNanoseconds']==raw['EventNs'] and obs['Size']==raw['TradeSize'],'OriginalNsBesideDotNetTicks:'+str(native))
 check(Decimal(s['FuturesPrice'])==Decimal(raw['Price'])/Decimal(1000000000) and obs['SourceId']==r['OriginalPublicationId'] and obs['ContractVerified'] and obs['TradeUsable'],'OriginalTradeEconomicsAndPublication:'+str(native))
 identity=f"ITI|ES20261218|20261104|GLBX.MDP3|1|10252|{uuid.UUID(epoch).hex}|{native}"
 check(str(uuid.UUID(bytes_le=hashlib.sha256(identity.encode()).digest()[:16]))==r['OriginalCommandId'],'NormalOriginalCommandIdentity:'+str(native))
 check(s['SourceCaptureRequired'] is False and s['SourceEventId']=='00000000-0000-0000-0000-000000000000','NonFinancialDirectOriginalCommandNotStagedReplay:'+str(native))

def validate_bootstrap(source,codec,check=require):
 b=source['MarketBootstrap'];check(b['Schema']=='IFM.SP16.GenuineNativeMarketBootstrap.v1' and b['OriginalRawOrdinal']==1 and b['Startup']=='ActualNormalRustMarketDataApi.StartAsyncAfterOriginalPublication' and b['HistoryAndIndicators']=='NotQualified.NoHistoryIndicatorsOrFinancialAuthority','GenuineFirstOriginalTradeBootstrapNoHistoryClaim')
 a=source['Acknowledgments'][0];check(any(v['Sha256']==b['OriginalPublicationSha256'] and v['Base64']==b['OriginalPublicationBase64'] and v['Kind']==2 for v in a['ApplyPublications']),'BootstrapExactActualCopiedFirstTradePublication')
 raw=json.loads(a['OriginalAppliedPublicFieldsJson']);check(all(b['Original'+k]==raw[k] for k in ['EventNs','ReceiveNs','AvailableNs']),'BootstrapOriginalNanosecondCoordinates')
 check(b['ActualReadCut']['Revision']==2,'BootstrapAfterActualQuoteAndTradeBeforeAnyLaterFrame')

def validate_observer(o,source,operation,check=require):
 check(o['NotRegisteredInSourceDi'] is True and len(o['IdentityReceipts'])==3,'ControllerOnlyBindBeforeAfterReadOnlyReceipts')
 first=o['IdentityReceipts'][0]
 for i in o['IdentityReceipts']:
  check(i['RunId']==first['RunId'] and i['Generation']==first['Generation'] and i['Database']==operation['After']['Database'] and i['ObservedPrincipal']==operation['After']['Principal'] and i['ObservedPrincipal']!=i['RuntimePrincipal'] and i['SystemIdentifier']==first['SystemIdentifier'] and i['TransactionReadOnly'] is True and i['SqlBackendPid']>0,'ActualSameOwnedReadonlyAdminTransaction')
 check(o['Access']['Counters'] and all(c['Denied']==0 for c in o['Access']['Counters']),'NoUndeclaredControllerObservationAccess')

def validate_supervision(o,check=require):
 s=o['Snapshot'];check(o['Joined'] is True and o['ExternalMonitorFailure'] is None and s['Failure'] is None and s['UnjoinedEffects']==s['OwnedExpectedWaits']==s['CompletedFaultedEffects']==0 and s['UntrackedPhysicalEffects'] is False,'OriginalPhysicalOwnerAndMonitorJoinedWithoutFault')

def review_source(operation_path,decoded_path,original_dbn,mapping_path,output,typed_events_path):
 require(not output.exists(),'FreshAppendOnlyOutput');checks=[]
 def check(value,name):require(value,name);checks.append(name)
 operation=load(operation_path);decoded=load(decoded_path);check(decoded['InputSha256']==sha(operation_path),'DataCodecBoundExactOriginalOperation')
 codec=mapping_codec(mapping_path);counts=validate_source(operation,decoded,original_frames(original_dbn.read_bytes(),check),codec,check,load(typed_events_path));validate_bootstrap(operation['ActualSource'],codec,check)
 output.parent.mkdir(parents=True,exist_ok=True);output.write_text(json.dumps(dict(Schema='IFM.SP16.NativeJournalOriginalSourceOfflineReview.v2',SourceAssociationAccepted=True,OwnedArchiveRetirementAndOsStopAccepted=False,FullFeedIntegrationQualified=False,FinancialLifecycleQualified=False,Scope='SourceAssociationOnly.RequiresSeparateOwnedClosureReview',Counts=counts,ChecksPassed=len(checks),Checks=checks,OriginalPins=[pin(p) for p in [operation_path,decoded_path,original_dbn,mapping_path,typed_events_path]],ReviewDatabaseAccessed=False,ReviewNativeStarted=False,ReviewStrategyEvaluated=False),indent=2));return pin(output)
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--operation',type=Path,required=True);p.add_argument('--decoded-commands',type=Path,required=True);p.add_argument('--original-dbn',type=Path,required=True);p.add_argument('--mapping-codec',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--decoded-events',type=Path,required=True);a=p.parse_args();print(json.dumps(review_source(a.operation,a.decoded_commands,a.original_dbn,a.mapping_codec,a.output,a.decoded_events)))
