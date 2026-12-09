"""Pure initial review comparator fixtures; no historical or execution proof."""
import copy,importlib.util,unittest,uuid
from pathlib import Path
from unittest.mock import patch
spec=importlib.util.spec_from_file_location('research_review',Path(__file__).resolve().parents[1]/'Compare-BacktestingResearchDay.py');m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class ResearchReviewTests(unittest.TestCase):
 def setUp(self):
  self.source={'BusinessExclusiveEndUtc':'2026-11-04T22:00:00Z'};self.preset={'CommissionPerContractSideUsd':2.24,'SlippageTicks':0}
  self.baseline={'Scope':'PredeclaredGenuineFullDayResearchInitialManualReview_NotFinalAcceptance','PredeclaredValueDate':'2026-11-04','FullSource':{'Sha256':'a'*64},'Policies':['ES.Daily.MorningBull.GuardedEntry.v1'],'PredeclaredBackendExecution':{'Preset':{'Sha256':'b'*64},'InitialCapitalUsdSuppliedAtStartOnly':50000},'ExpectedSummary':{'Trades':3,'WinsNetOfCosts':1,'LossesNetOfCosts':2,'Breakevens':0,'GrossPnlUsd':-112.5,'CommissionUsd':13.44,'ModeledSlippageUsd':75,'TotalCostsUsd':88.44,'NetPnlUsd':-200.94,'ClosedEquityDrawdownUsd':558.96},'ExpectedTrades':[{'Net':n}for n in [358.02,-254.48,-304.48]]}
  accepted={'runId':str(uuid.UUID(int=1)),'generation':1,'requestSha256':'c'*64,'targetRegistrySha256':'d'*64,'operationId':str(uuid.UUID(int=2))}
  financial={'reconciled':True,'differences':[],'capitalAudit':{'verified':True,'capitalJournalCount':1,'capitalCashUsd':50000},'strategyTrades':[]}
  for key in ['openPositions','heldCapacityRows','workingCapacityRows','positionCapacityRows','unrealizedPnlUsd','marginHeldUsd','cashFundingReservedUsd','fundingAboveMarginUsd','financialMarginReservedUsd']:financial[key]=0
  for i,gross in enumerate([362.5,-250,-300]):
   opening={'ExecutionFillId':str(uuid.UUID(int=10+i*2)),'ExternalExecutionId':f'open{i}','ContractId':'ES20261218','SignedQuantity':1,'Price':7700,'Commission':2.24,'FilledAtUtc':f'2026-11-04T14:{35+i*2:02d}:00Z'}
   closing={'ExecutionFillId':str(uuid.UUID(int=11+i*2)),'ExternalExecutionId':f'close{i}','ContractId':'ES20261218','SignedQuantity':-1,'Price':7700+gross/50,'Commission':2.24,'FilledAtUtc':f'2026-11-04T14:{36+i*2:02d}:00Z'}
   financial['strategyTrades'].append({'TradeId':f'101.701.{i+1}.1','Policy':self.baseline['Policies'][0],'ValueDate':'2026-11-04','Status':'Closed','ClosedAtUtc':closing['FilledAtUtc'],'OpeningWorkflowId':str(uuid.UUID(int=100+i)),'DecisionId':str(uuid.UUID(int=200+i)),'OpeningFills':[opening],'ClosingFills':[closing]})
  financial.update(establishedTrades=3,closedTrades=3,brokerFills=6,grossPnlUsd=-187.5,commissionsUsd=13.44,netPnlUsd=-200.94,ledgerCashUsd=49799.06,emulatorCashUsd=49799.06)
  subscriptions={'reconciled':True,'differences':[],**dict.fromkeys(['unknownAuthorities','activeBusinessLeases','pendingHandoffs','pendingProjectionEvents','rejectedProjectionEvents','pendingOutbox'],0)}
  output={'run':{**accepted,'stage':'Completed','isTerminal':True},'completion':{**accepted,'outcome':'Completed','admissionStopped':True,'causalWorkDrained':True,'financialReconciled':True},'worker':None,'failure':None,'effectiveInput':{'operationId':accepted['operationId'],'startDate':'2026-11-04','endDateInclusive':'2026-11-04','initialCapitalUsd':50000,'sourceManifestSha256':'a'*64,'strategyPresetSha256':'b'*64},'effectiveSettings':self.preset,'results':{'replay':{'stopped':False,'endedAtUtc':self.source['BusinessExclusiveEndUtc'],'inputFrames':100},'financial':financial,'subscriptions':subscriptions}}
  output['completion']['operationId']=m.c.module('test_research_identity','Read-BacktestingTechnicalZeroOrders.py').replay_operation_id(accepted['runId'],1,'d'*64)
  self.report={'evidenceKind':'Historical','workerJoined':True,'paidData':False,'liveOrders':False,'accepted':accepted,'output':output,'result':'Passed'}
 def compare(self):
  with patch.object(m,'reference',side_effect=lambda r:self.source if r is self.baseline['FullSource']else self.preset):return m.compare(self.baseline,self.report)
 def test_initial_gate_pass_still_exposes_gross_and_cost_model_differences(self):
  r=self.compare();self.assertTrue(r['InitialNetGate']['Passed']);self.assertEqual(558.96,r['Actual']['ClosedEquityDrawdownUsd']);self.assertIn('GrossPnlUsd',r['Differences']);self.assertFalse(r['FinalAcceptanceQualified'])
 def test_actual_fill_cash_fees_pending_or_identity_tamper_rejected(self):
  cases=[('grossPnlUsd',-100),('ledgerCashUsd',50000),('commissionsUsd',0)]
  for key,value in cases:
   saved=copy.deepcopy(self.report);self.report['output']['results']['financial'][key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):self.compare()
   self.report=saved
  self.report['output']['results']['subscriptions']['rejectedProjectionEvents']=1
  with self.assertRaises(ValueError):self.compare()
 def test_duplicate_fills_or_wrong_contract_rejected(self):
  fill=self.report['output']['results']['financial']['strategyTrades'][1]['OpeningFills'][0];fill['ExecutionFillId']=str(uuid.UUID(int=10))
  with self.assertRaises(ValueError):self.compare()
 def test_expected_zero_is_not_percentage_qualified(self):
  self.baseline['ExpectedSummary']['NetPnlUsd']=0;r=self.compare();self.assertFalse(r['InitialNetGate']['Applicable']);self.assertIsNone(r['InitialNetGate']['Passed'])
 def test_negative_to_positive_crossing_visible_and_fails_band(self):
  self.baseline['ExpectedSummary']['NetPnlUsd']=200.94;r=self.compare();self.assertTrue(r['InitialNetGate']['DirectionCrossing']);self.assertFalse(r['InitialNetGate']['Passed'])
 def test_incomplete_source_and_changed_frozen_inputs_rejected(self):
  self.report['output']['results']['replay']['endedAtUtc']='2026-11-04T21:59:59Z'
  with self.assertRaises(ValueError):self.compare()
 def test_breakevens_separate_from_wins_and_losses(self):
  r=self.compare();self.assertEqual((1,2,0),(r['Actual']['WinsNetOfCosts'],r['Actual']['LossesNetOfCosts'],r['Actual']['Breakevens']))

if __name__=='__main__':unittest.main()
