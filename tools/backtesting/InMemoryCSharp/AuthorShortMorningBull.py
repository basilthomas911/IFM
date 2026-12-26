"""New complete synthetic source + predeclared economics; never a V33 truncation."""
import argparse,datetime as dt,hashlib,json,struct
from decimal import Decimal as D
from pathlib import Path
REPO=Path(__file__).resolve().parents[3]
WORK=Path('D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z')
BASE=Path('D:/IFM/Backtesting/B3-Candidate-Components/morning-bull-exp050-profit-v1/final-case-v1')
CASE='IM.MorningBull.Short.Exp050.Profit.v1'
START=int(dt.datetime(2026,11,4,14,30,tzinfo=dt.timezone.utc).timestamp())*1_000_000_000
POLICY='MorningBull.DualExtension.EntryTradeLockedThreshold.Exponential050.FullExtremeField.v3'
def sha(b):return hashlib.sha256(b).hexdigest()
def pin(p):b=p.read_bytes();return dict(path=str(p.resolve()),bytes=len(b),sha256=sha(b))
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def save(p,v):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(v,indent=2,allow_nan=False)+'\n',encoding='utf-8')
def author(out):
 out=out.resolve()
 if out.exists() or out.parent!=WORK.resolve():raise ValueError('Fresh owned work-root required')
 sources=out/'fixture/sources';sources.mkdir(parents=True);assertions=out/'assertions';assertions.mkdir()
 path=[(0,'T','6000',None,None),(1,'T','5990',None,None),(2,'T','6000',None,None),(3,'T','6002.5',None,None),
 (3.02,'M','0','6002','6002.25'),(3.04,'M','0','6002.5','6002.75'),(4,'T','6010.25',None,None),(5,'T','6007.25',None,None),
 (6,'T','6015.25',None,None),(7,'T','6010.25',None,None),(8,'T','6020.25',None,None),(9,'T','6013',None,None),
 (10,'T','6025.25',None,None),(11,'T','6019.5',None,None),(12,'T','6030.25',None,None),(13,'T','6026',None,None),
 (14,'T','6032.25',None,None),(15,'T','6028',None,None),(16,'T','6031.75',None,None),(17,'T','6027.25',None,None),
 (17.02,'M','0','6027.25','6027.5'),(17.04,'M','0','6027.25','6027.5'),(18,'T','6027.25',None,None)]
 original=(BASE/'sources/source.dbn').read_bytes()
 if original[:4]!=b'DBN\x03' or 8+struct.unpack_from('<I',original,4)[0]!=128:raise ValueError('DBN format template required')
 header=bytearray(original[:128]);struct.pack_into('<Q',header,26,START);struct.pack_into('<Q',header,34,START+18_000_001_100);struct.pack_into('<Q',header,42,0)
 rows=[];tape=[]
 for ordinal,(sec,action,price,bid,ask) in enumerate(path,1):
  at=START+int(D(str(sec))*1_000_000_000);p=D(price);bid=D(bid)if bid is not None else p-D('.25');ask=D(ask)if ask is not None else p
  r=bytearray(368);struct.pack_into('<BBHIQqI',r,0,92,10,1,10252,at,int(p*1_000_000_000),1 if action=='T'else 0);r[28]=ord(action);r[29]=ord('A'if action=='T'else'N');struct.pack_into('<Q',r,32,at+1000);struct.pack_into('<I',r,44,ordinal)
  for level in range(10):struct.pack_into('<qqIIII',r,48+level*32,int((bid-level*D('.25'))*1_000_000_000),int((ask+level*D('.25'))*1_000_000_000),20,20,1,1)
  rows.append(bytes(r));tape.append(dict(ordinal=ordinal,eventNs=at,receiveNs=at+1000,action=action,tradePrice=float(p),size=1 if action=='T'else 0,bid=float(bid),ask=float(ask),providerSequence=ordinal,hash=sha(r)))
 raw=sources/'source.dbn';raw.write_bytes(bytes(header)+b''.join(rows));source=pin(raw)
 save(sources/'calibration.json',dict(schema='ES.Daily.NativeFactCalibrationInput.v1',classification='SyntheticControlled',contract='ES20261218',valueDate='2026-11-04',originalSourceSha256=source['sha256'],rows=[dict(rawOrdinal=r['ordinal'],atr14=10.0)for r in tape if r['action']=='T']))
 save(sources/'complete-future-tape.json',dict(schema='EsDailySyntheticControlledFutureTape.v1',classification='SyntheticControlled',originalSourceSha256=source['sha256'],startExclusiveOrdinal=3,endInclusiveOrdinal=23,records=tape[3:],financialOutputsInjected=False,nativeExtensionEventsInjected=False))
 save(sources/'selected-exit-input.json',dict(schema='MorningBull.SelectedExit.Inputs.v2',caseId=CASE,policy=POLICY,source=source,captureSelectedExitFacts=True,entryNativeCalibration=pin(sources/'calibration.json'),entryThresholdBasis='CommittedEntryTrade.Wave.LockedThreshold.v1',lockedEntryThresholdPoints='10',exponentialTightening=dict(seedPoints='0.50',milestoneSpacingPoints='5',growthFactor='2',minimumWidthFraction='0.50'),costs=dict(fullRoundTripUsd='2',commissionUsd='2',modeledSlippageUsd='0',costModelId='SyntheticControlled.RoundTripCommission2.NoSlippage.v1',priceBasis='ActualFillPerOneES'),expectedValuesInRuntime=False,financialLifecycleAllowed=False))
 save(sources/'causal-release-plan.json',dict(schema='IFM.SP12.CausalLifecycleReleasePlan.v1',classification='SyntheticControlled',records=[dict(originalRawOrdinal=r['ordinal'],originalRawSha256=r['hash'],originalReceiveNs=r['receiveNs'],requireBefore='OpeningSubmissionCommitted'if r['ordinal']==5 else None,requireAfter='ActualNativeApplyAckAndOriginalSourceCommittedThenMonitorJoined'if r['action']=='T'else None,nativeOrdinalInferred=False,nativeExtensionInjected=False)for r in tape[3:]],releaseOnTimeout=False,strategyDecisionInjected=False,executionQualified=False))
 economics=dict(schema='MorningBull.Short.Exp050.IndependentDeclaredEconomics.v1',caseId=CASE,classification='SyntheticControlled',source=source,entryTradeRawOrdinal=4,entryQuoteRawOrdinal=5,openingFillPrice='6002.25',lockedEntryThreshold='10',roundTripFeesUsd='2',costCoveredFloor='6002.50',expectedFinalExtreme='6032.25',expectedActiveStop='6027.25',closingTradeRawOrdinal=20,closingQuoteRawOrdinal=21,closingFillPrice='6027.25',grossPnlUsd='1250.00',feesUsd='2',netPnlUsd='1248.00',initialCashUsd='100000',finalCashUsd='101248.00',firstPullback='6007.25',firstPullbackMustSurvive=True,stopVectors=[dict(extreme=e,width=w,stop=s)for e,w,s in [('6010.25','10','6002.50'),('6015.25','9.5','6005.75'),('6020.25','8.5','6011.75'),('6025.25','6.5','6018.75'),('6030.25','5','6025.25'),('6032.25','5','6027.25')]],observedFinancialOutputsRead=False,workflowDecisionsRead=False,normalNativeProofPending=True)
 save(assertions/'independent-source-economics.json',economics)
 save(assertions/'expected.json',dict(schema='EsDailyExpectedAssertions.v1',caseId=CASE,strategyCode='MorningBull',classification='SyntheticControlled',sourceOracleSha256=pin(assertions/'independent-source-economics.json')['sha256'],observedFinancialOutputsRead=False,tradingAuthorized=False,fullLifecycleQualified=False,expected=dict(Contract='ES20261218',OpeningQuantity=1,ClosingQuantity=-1,OpeningFillPrice='6002.25',ClosingFillPrice='6027.25',PointValueUsd='50',GrossPnlUsd='1250.00',FeesUsd='2',NetPnlUsd='1248.00',InitialCashUsd='100000',FinalCashUsd='101248.00',FinalOpenPositions=0,NormalExitReason='PLAN.ES_DAILY.EXPONENTIAL_ENTRY_THRESHOLD')))
 save(out/'source-authoring-receipt.json',dict(schema='IM.Short.Profit.SourceAuthoring.v1',caseId=CASE,source=source,rows=23,prefixRows=3,openingRawOrdinal=4,independentOracle=pin(assertions/'expected.json'),independentEconomics=pin(assertions/'independent-source-economics.json'),formatOnlyTemplate=pin(BASE/'sources/source.dbn'),allRecordsNewlySynthesized=True,legacyDataOrOracleModified=False,financialOutputsInjected=False,nativeItiEventsInjected=False,applicationResultsRead=False,workflowExecuted=False,financialLifecycleExecuted=False,developmentStarted=False,author=pin(Path(__file__))))
 print(json.dumps(dict(output=str(out),source=source,rows=23,prefixRows=3,openingRawOrdinal=4,oracle=pin(assertions/'expected.json'))))
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--new-output',type=Path,required=True);a=p.parse_args();author(a.new_output)
