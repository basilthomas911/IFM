"""File-only selected-policy inputs and independent arithmetic assertions.

Never reads an application run, monitor result, order, fill or financial output.
The original DBN and legacy $398 fixture are immutable inputs. Two executable
quote observations are inserted after an already-original raw price decline.
"""
from pathlib import Path
from decimal import Decimal
from fractions import Fraction
import hashlib, importlib.util, json, struct, sys

REPO=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('source_oracle',REPO/'tools/backtesting/DeriveMorningBullInputOracle.py')
source=importlib.util.module_from_spec(spec);spec.loader.exec_module(source)
def sha(b):return hashlib.sha256(b).hexdigest()
def pin(p):b=p.read_bytes();return dict(path=str(p.resolve()),bytes=len(b),sha256=sha(b))
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def write(p,value):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(value,indent=2,allow_nan=False)+'\n',encoding='utf-8')

def author(out):
 out=out.resolve()
 if out.exists() or out.parent!=Path('D:/IFM/Backtesting/B3-Candidate-Components').resolve():raise ValueError('Fresh exact component output required')
 original=REPO/'.artifacts/sp12/causal-native-inputs-v3/source.dbn'
 legacy=REPO/'.artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4'
 oracle=Path('D:/IFM/Backtesting/B3-Candidate-Components/selected-exit-core-v1/independent-original-fill-atr-v1.json')
 calculated=Path('D:/IFM/Backtesting/B3-Candidate-Components/selected-exit-core-v1/original-fill-atr/result.json')
 normal=load(calculated);independent=load(oracle);raw=original.read_bytes();schema,rows=source.records(raw);_,market=source.quotes(raw)
 if sha(raw)!='2b3f567db499cd021a9b9b22f8374e4dfb7eeeb1348c131f0c08e97a055ac54d' or schema!=2 or len(rows)!=1710:raise ValueError('Original controlled source changed')
 if independent['source']['sha256']!=sha(raw) or normal['SourceSha256']!=sha(raw) or independent['applicationResultsRead'] or independent['expectedTradeOutcomesRead']:raise ValueError('Independent ATR provenance required')
 atr=Fraction(independent['frozenAtr14Exact']);distance=Fraction(independent['tickCeilingDistance'])
 if not(atr>0 and distance>=atr and distance-atr<Fraction(1,4)) or Decimal(str(normal['MinimumTickRoundedAtr']))!=Decimal(distance.numerator)/distance.denominator:raise ValueError('Normal and independent ATR disagree')
 opening=Decimal('6002.25');roundtrip=Decimal('2');tick=Decimal('.25');multiplier=Decimal('50')
 if market[1407]['ask']!=opening or market[1407]['receive']!=independent['actualFillCutNs']:raise ValueError('Original executable opening quote/fill cut changed')
 extension=market[1468];first_stop=market[1471]
 if extension['price']!=Decimal('6010.25') or first_stop['action']!='T' or first_stop['price']!=Decimal('6010'):raise ValueError('Original extension/decline changed')
 floor=opening+((roundtrip/(tick*multiplier)).to_integral_value(rounding='ROUND_CEILING'))*tick
 active_stop=max(floor,extension['price']-Decimal(distance.numerator)/distance.denominator)
 if first_stop['price']!=active_stop:raise ValueError('Original first decline must independently reach the selected ATR stop')
 # Original rows1..1472 survive byte-for-byte. Original later rows also survive,
 # shifted by two new quote records; no original trade price is changed.
 new=[]
 for delay in (20_000_000,40_000_000):
  row=bytearray(rows[1470]);at=first_stop['event']+delay
  struct.pack_into('<Q',row,8,at);struct.pack_into('<qI',row,16,0,0);row[28]=ord('M')
  struct.pack_into('<Q',row,32,at+1000);struct.pack_into('<I',row,44,first_stop['provider_sequence'])
  for level in range(10):struct.pack_into('<qq',row,48+level*32,int((active_stop-level*tick)*1_000_000_000),int((active_stop+tick+level*tick)*1_000_000_000))
  new.append(bytes(row))
 offset=8+struct.unpack_from('<I',raw,4)[0];derived=raw[:offset]+b''.join(rows[:1472]+new+rows[1472:])
 selected_calculated=calculated.parent.parent/'selected-fill-atr-v1/result.json'
 selected_normal=load(selected_calculated)
 if selected_normal['SourceSha256']!=sha(derived) or Decimal(str(selected_normal['MinimumTickRoundedAtr']))!=Decimal(distance.numerator)/distance.denominator:raise ValueError('Selected archive normal bar seed must independently agree')
 _,decoded=source.quotes(derived);_,derived_rows=source.records(derived)
 if derived_rows[:1472]!=rows[:1472] or derived_rows[1474:]!=rows[1472:]:raise ValueError('Original record preservation failed')
 out.mkdir();runtime=out/'runtime-inputs';runtime.mkdir();(runtime/'source.dbn').write_bytes(derived)
 checkpoint=legacy/'sources/actual-opening-native-checkpoint.messagepack';(runtime/checkpoint.name).write_bytes(checkpoint.read_bytes())
 header=load(legacy/'sources/native-seed-header.json');header['sourceSha256']=sha(derived);header['originalPrefixSourceSha256']=sha(raw);header['allOriginalPrefixRecordsPreserved']=True;write(runtime/'native-seed-header.json',header)
 def tape_row(r):return dict(ordinal=r['ordinal'],eventNs=r['event'],receiveNs=r['receive'],action=r['action'],tradePrice=float(r['price']),size=r['quantity'],bid=float(r['bid']),ask=float(r['ask']),providerSequence=r['provider_sequence'],hash=r['row_sha256'])
 future=[tape_row(r) for r in decoded[1407:1474]]
 write(runtime/'complete-future-tape.json',dict(schema='EsDailySyntheticControlledFutureTape.v1',classification='SyntheticControlled',originalSourceSha256=sha(derived),startExclusiveOrdinal=1407,endInclusiveOrdinal=1474,records=future,financialOutputsInjected=False,nativeExtensionEventsInjected=False))
 old_calibration=load(REPO/'.artifacts/sp12/morning-bull-native-calibration-v1/calibration.json')
 calibration=dict(old_calibration);calibration['originalSourceSha256']=sha(derived);calibration['rows']=[dict(x,rawOrdinal=x['rawOrdinal']+(2 if x['rawOrdinal']>1472 else 0)) for x in calibration['rows']]
 write(runtime/'calibration.json',calibration)
 write(runtime/'selected-exit-input.json',dict(schema='MorningBull.SelectedExit.Inputs.v1',policy='MorningBull.DualExtension.EntryFrozenAtr.FullExtremeField.v1',source=pin(runtime/'source.dbn'),captureSelectedExitFacts=True,entryNativeCalibration=pin(runtime/'calibration.json'),actualFillAtrSource=dict(source=pin(runtime/'source.dbn'),completedBars=pin(selected_calculated.parent/'completed-five-minute-bars.msgpack'),period=14,timeframe='FiveMinutes',requiredNormalPublicationBeforeActualFill=True,sourcePublicationAlreadyProved=False,eventLogIdSupplied=False),costs=dict(fullRoundTripUsd=str(roundtrip),commissionUsd=str(roundtrip),modeledSlippageUsd='0',costModelId='SyntheticControlled.RoundTripCommission2.NoSlippage.v1',priceBasis='ActualFillPerOneES'),expectedValuesInRuntime=False,financialLifecycleAllowed=False))
 barriers=[]
 for r in future:
  before={1408:'OpeningSubmissionCommitted',1409:'OpeningFillAndCommissionAccountingCommitted',1473:'ClosingSubmissionCommitted'}.get(r['ordinal'])
  after='ActualNativeApplyAckAndOriginalSourceCommittedThenMonitorJoined' if r['action']=='T' else 'ClosingFillCommissionAccountingCommittedAndFlat' if r['ordinal']==1474 else None
  barriers.append(dict(originalRawOrdinal=r['ordinal'],originalRawSha256=r['hash'],originalReceiveNs=r['receiveNs'],requireBefore=before,requireAfter=after,nativeOrdinalInferred=False,nativeExtensionInjected=False))
 write(runtime/'causal-release-plan.json',dict(schema='IFM.SP12.CausalLifecycleReleasePlan.v1',classification='SyntheticControlled',records=barriers,releaseOnTimeout=False,strategyDecisionInjected=False,executionQualified=False))
 gross=(active_stop-opening)*multiplier;net=gross-roundtrip
 write(out/'assertions/independent-expected.json',dict(schema='MorningBull.SelectedDual.IndependentAssertions.v1',policy='MorningBull.DualExtension.EntryFrozenAtr.FullExtremeField.v1',inputOnlyArithmetic=True,applicationRunResultsRead=False,monitorInvoked=False,financialOutputsRead=False,normalIndicatorPublicationProved=False,fullLifecycleQualified=False,expected=dict(openingPrice=str(opening),actualFillCutNs=independent['actualFillCutNs'],frozenAtr14Exact=independent['frozenAtr14Exact'],frozenAtrDistance=str(Decimal(distance.numerator)/distance.denominator),fullRoundTripCost=str(roundtrip),costCoveredFloor=str(floor),firstExtensionRawOrdinal=1469,extensionActivatesWithoutClosing=True,activationExtreme=str(extension['price']),activeAtrStop=str(active_stop),exitRawOrdinal=1472,exitReason='PLAN.ES_DAILY.DUAL_ENTRY_ATR',closingQuoteRawOrdinal=1473,closingPrice=str(active_stop),grossPnl=str(gross),fees=str(roundtrip),netPnl=str(net),startingCash='100000',endingCash=str(Decimal('100000')+net)),requiredBeforeLifecycle=['NormalATRBarPublicationReceipt','SelectedRecipeAndSnapshotReseal','OriginalOwnedNativeExitJournalBinding','ExplicitFinancialLifecycleRelease']))
 write(out/'provenance.json',dict(schema='MorningBull.SelectedDual.SourceFixture.v1',originalSource=pin(original),derivedSource=pin(runtime/'source.dbn'),allOriginal1710RecordsPreserved=True,insertedQuoteRecords=2,first1472RecordsByteIdentical=True,originalTradePricesChanged=False,legacy398Oracle=pin(legacy/'assertions/independent-expected.json'),legacyCheckpoint=pin(checkpoint),normalCompletedBarDerivation=pin(calculated),selectedArchiveBarDerivation=pin(selected_calculated),independentRawAtrOracle=pin(oracle),author=pin(Path(__file__)),runnableHarnessCase=False,expectedOracleOutsideRuntime=True,sourcePublisherAdapterQualificationPending=True,originalFixturesModified=False,servicesStarted=False,workflowExecuted=False,financialLifecycleExecuted=False))
 return dict(output=str(out),rawRecords=len(decoded),expectedNet=str(net),inputOnly=True,fullLifecycleQualified=False)
if __name__=='__main__':print(json.dumps(author(Path(sys.argv[1]))))


