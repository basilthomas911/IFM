"""Synthetic hand-math file fixtures; no actual historical/application acceptance claim."""
import copy
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

ROOT=Path(__file__).resolve().parents[3]
def module(name,path):
 spec=importlib.util.spec_from_file_location(name,path);value=importlib.util.module_from_spec(spec);spec.loader.exec_module(value);return value
C=module('application_research_day',ROOT/'scripts/Backtesting/Compare-BacktestingApplicationResearchDay.py')
F=module('accepted_fixture_for_day',ROOT/'scripts/Backtesting/tests/test_accepted_results_repeat.py')
POLICIES=[F.POLICY,'ES.Daily.AfternoonBull.ExtensionFade.v1','ES.Daily.AfternoonBear.ExtensionShort.v1']
END='2026-11-04T22:00:00Z'
START='2026-11-03T23:05:02.5246056Z'
def encoded(value):return json.dumps(value,separators=(',',':'),default=C.json_default).encode()
def sha(value):return hashlib.sha256(value).hexdigest()
def ns(value):return int(C.accepted.instant(value)*1_000_000_000)

class Fixture:
 def __init__(self,root):
  self.root=root;original=F.Fixture(root);self.run=original.runs[0];self.source=original.source;self.preset=original.preset
  self.settings={'version':1,'commissionPerContractSideUsd':Decimal('2.24'),'slippageTicks':0,'financialRecipe':{'portfolioId':101,'fundId':701}}
  self.preset.write_bytes(encoded(self.settings));self.source.write_bytes(encoded({'version':1,'valueDate':'2026-11-04','contract':'ES20261218','businessStartUtc':START,'businessExclusiveEndUtc':END}))
  report=self.run['report'];data=self.run['data'];report['evidenceKind']='Historical';report['scope']='ActualPublicHistoricalWorker'
  report['output']['effectiveSettings']=copy.deepcopy(self.settings);report['output']['results']['Replay']['endedAtUtc']=END
  for owner in [report['input'],report['output']['effectiveInput']]:owner.update(sourceManifestSha256=sha(self.source.read_bytes()),strategyPresetSha256=sha(self.preset.read_bytes()))
  data['scope'].update(sourceManifestSha256=sha(self.source.read_bytes()),strategyPresetSha256=sha(self.preset.read_bytes()),throughLogicalUtc=END,observedAtUtc=END,sourceReadStartedUtc=END,sourceReadEndedUtc=END)
  data['sessions']=[{'valueDate':'2026-11-04','startUtc':START,'endExclusiveUtc':END,'dailyReturnEligible':False}]
  template=data['trades'][0];data['trades']=[];expected=[]
  for i,(entry,exit)in enumerate([(100,Decimal('107.75')),(110,Decimal('105.50')),(120,Decimal('114.50'))]):
   t=copy.deepcopy(template);t.update(positionId=f'position-{i}',tradeId=f'trade-{i}',decisionId=F.uid(1000+i),openingWorkflowId=F.uid(1100+i),openingExecutionAttemptId=F.uid(1200+i))
   dc=f'2026-11-04T14:{31+4*i:02d}:00.1234567Z';signal=f'2026-11-04T14:{31+4*i:02d}:15Z';entry_at=f'2026-11-04T14:{32+4*i:02d}:00Z';exit_at=f'2026-11-04T14:{33+4*i:02d}:00Z'
   for closing,group,price,at in [(False,'openingFills',Decimal(entry),entry_at),(True,'closingFills',exit-Decimal('.5'),exit_at)]:
    fill=t[group][0];fill.update(executionFillId=F.uid(2000+2*i+int(closing)),executionAttemptId=F.uid(3000+2*i+int(closing)),componentId=F.uid(4000+2*i+int(closing)),tradeLegId=F.uid(5000+i),externalExecutionId=f'synthetic-{i}-{closing}',signedQuantity=-1 if closing else 1,price=price,commissionUsd=Decimal('2.24'),filledAtUtc=at)
   t['executionContext'].update(dcAtUtc=dc,signalAtUtc=signal,entryPrice=str(entry),exitPrice=str(exit-Decimal('.5')),grossUsd=str((exit-Decimal('.5')-entry)*50),feesUsd='4.48',netUsd=str((exit-Decimal('.5')-entry)*50-Decimal('4.48')),outcome='Win'if i==0 else 'Loss',lockedThreshold='10',entryFraction='.25',trailDistance='10')
   t['executionContext']['evidence']['decisionId']=t['decisionId'];data['trades'].append(t)
   gross=(exit-entry)*50;net=gross-Decimal('29.48')
   expected.append({'Date':'2026-11-04','Contract':'ES20261218','Policy':POLICIES[0],'Direction':1,'Quantity':1,'Multiplier':50,'DCNs':ns(dc)+89,'SignalNs':ns(signal),'EntryNs':ns(entry_at),'ExitNs':ns(exit_at),'EntryPrice':entry,'ExitPrice':exit,'Gross':gross,'Costs':Decimal('29.48'),'ResearchCommissionUsd':Decimal('4.48'),'ResearchModeledSlippageUsd':25,'Net':net,'Reason':'Extension'if i==0 else 'Stop','Threshold':10,'Fraction':Decimal('.25'),'Distance':10})
  self.baseline={'Scope':'PredeclaredGenuineFullDayResearchInitialManualReview_NotFinalAcceptance','PaidData':False,'LiveOrders':False,'PredeclaredValueDate':'2026-11-04','Policies':POLICIES,'FullSource':{'Path':str(self.source),'Bytes':self.source.stat().st_size,'Sha256':sha(self.source.read_bytes())},'PredeclaredBackendExecution':{'Preset':{'Path':str(self.preset),'Bytes':self.preset.stat().st_size,'Sha256':sha(self.preset.read_bytes())},'InitialCapitalUsdSuppliedAtStartOnly':50000},'ExpectedTrades':expected,'ExpectedSummary':{'Trades':3,'WinsNetOfCosts':1,'LossesNetOfCosts':2,'Breakevens':0,'GrossPnlUsd':Decimal('-112.50'),'CommissionUsd':Decimal('13.44'),'ModeledSlippageUsd':75,'NetPnlUsd':Decimal('-200.94'),'ClosedEquityDrawdownUsd':Decimal('558.96'),'ResearchMarkedIntratradeDrawdownUsd':Decimal('881.72')},'ResearchExecution':{'Basis':'Synthetic frozen research next-trade plus modeled25 and actualfees; not historical proof'},'InputAndStateParityLimitations':['Syntheticfixture; first5minuteinitialstate limitation remains separate']}
  self.baseline_path=root/'baseline.json';self.seal()
 def seal(self,sync=True):
  r=self.run['report'];d=self.run['data'];financial=r['output']['results']['Financial'];trades=d['trades']
  if sync:
   gross=sum((-sum(Decimal(str(f['signedQuantity']))*Decimal(str(f['price']))for f in t['openingFills']+t['closingFills'])*50 for t in trades),Decimal(0));fees=sum((Decimal(str(f['commissionUsd']))for t in trades for f in t['openingFills']+t['closingFills']),Decimal(0));cash=Decimal(50000)+gross-fees
   def report_fills(fills):return [{('commission'if k=='commissionUsd'else k):v for k,v in f.items()}for f in fills]
   financial.update(grossPnlUsd=gross,commissionsUsd=fees,netPnlUsd=gross-fees,ledgerCashUsd=cash,emulatorCashUsd=cash,brokerFills=sum(len(t['openingFills'])+len(t['closingFills'])for t in trades),establishedTrades=len(trades),closedTrades=len(trades),strategyTrades=[{'tradeId':t['tradeId'],'policy':t['policy'],'detectorPolicy':t['detectorPolicy'],'decisionId':t['decisionId'],'openingWorkflowId':t['openingWorkflowId'],'valueDate':t['entryValueDate'],'status':'Closed','closedAtUtc':t['closingFills'][-1]['filledAtUtc'],'openingFills':report_fills(t['openingFills']),'closingFills':report_fills(t['closingFills'])}for t in trades],capitalAudit={'verified':True,'differences':[],'capitalJournalCount':1,'capitalCashUsd':50000,'totalCashDeltaUsd':cash,'journalCount':3,'journalEvidenceSha256':sha(b'fixture-only')})
   d['journals']=[{'journalId':i+1,'financialRevision':4,'valueDate':'2026-11-04','committedAtUtc':END,'cashDeltaUsd':c,'grossDeltaUsd':g,'feeDeltaUsd':f,'externalFlowUsd':0}for i,(c,g,f)in enumerate([(50000,0,0),(gross,gross,0),(-fees,0,fees)])]
   subs=r['output']['results']['Subscriptions'];subs.update(observedBusinessAuthorities=3*len(trades),expectedWorkflows=len(trades),expectedOrders=len(trades),expectedPositions=len(trades))
  d['scope']['revision']='';d['scope']['revision']=sha(encoded(d));data_raw=encoded(d);self.run['dataPath'].write_bytes(data_raw)
  descriptor={'path':str(self.run['dataPath']),'bytes':len(data_raw),'sha256':sha(data_raw),'revision':d['scope']['revision']};r['output']['completion']['resultsArchive']=descriptor;r['output']['results']['Results']={'availability':'Ready','artifact':copy.deepcopy(descriptor)}
  self.run['reportPath'].write_bytes(encoded(r));self.baseline_path.write_bytes(encoded(self.baseline))
 def compare(self):return C.compare(self.baseline_path,self.run['reportPath'],self.run['dataPath'],sha(self.baseline_path.read_bytes()))

class ResearchDayTests(unittest.TestCase):
 def setUp(self):
  self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup);self.f=Fixture(Path(self.temp.name))
 def test_hand_math_gate_pass_does_not_hide_gross_cost_or_exit_differences(self):
  r=self.f.compare();self.assertTrue(r['EvidenceValid']);self.assertTrue(r['InitialNetGate']['Passed']);self.assertEqual('20.094',r['InitialNetGate']['AbsoluteToleranceUsd']);self.assertEqual('558.96',r['Actual']['ClosedEquityDrawdownUsd']);self.assertEqual(3,r['Matching']['MatchedPairs']);self.assertFalse(r['FinalAcceptanceQualified']);self.assertFalse(r['ExecutionModels']['PriceNormalizationApplied']);self.assertEqual(Decimal('-75'),Decimal(r['CostBridge']['ActualMinusResearchGrossUsd']));self.assertEqual('75',r['CostBridge']['ResearchSeparateSlippageNotChargedToActualBboUsd']);self.assertTrue(r['ManualReviewReadiness']['AttentionRequired'])
 def test_dc_anchor_truncates_only_research_sub100ns_and_preserves_raw(self):
  r=self.f.compare();pair=r['TradeByTrade'][0];self.assertEqual(pair['Research']['DcRawNanoseconds']//100,pair['Actual']['DcAnchorTicks']);self.assertEqual(89,pair['Research']['DcRawNanoseconds']%100)
 def test_100ns_dc_difference_remains_unmatched_not_nearest(self):
  self.f.run['data']['trades'][0]['executionContext']['dcAtUtc']='2026-11-04T14:31:00.1234568Z';self.f.seal();r=self.f.compare();self.assertTrue(r['InitialNetGate']['Passed']);self.assertEqual(2,r['Matching']['MatchedPairs']);self.assertEqual(2,r['Matching']['UnmatchedTrades']);self.assertFalse(r['ManualReviewReadiness']['ExactAnchorMatchingComplete']);self.assertTrue(r['EvidenceReadyForReview']);self.assertFalse(r['ManualReviewReady'])
 def test_missing_actual_dc_anchor_remains_explicitly_unmatched(self):
  c=self.f.run['data']['trades'][0]['executionContext'];c.pop('dcAtUtc');c['atDc']={'availability':'Unavailable','unavailableReason':'Absent originalDCreceipt'};self.f.seal();r=self.f.compare();self.assertTrue(any(x['Reason']=='MissingDcAnchor'for x in r['Unmatched']))
 def test_nonunique_research_anchors_do_not_force_one_pair(self):
  self.f.baseline['ExpectedTrades'][1]['DCNs']=self.f.baseline['ExpectedTrades'][0]['DCNs'];self.f.seal();r=self.f.compare();self.assertEqual(1,r['Matching']['MatchedPairs']);self.assertTrue(any(x['Reason']=='NonuniqueAnchor'for x in r['Unmatched']))
 def test_policy_difference_visible_even_when_total_net_equal(self):
  self.f.run['data']['trades'][0]['policy']=POLICIES[1];self.f.run['report']['requiredClosedPolicies']=[POLICIES[0]];self.f.seal();r=self.f.compare();self.assertTrue(r['InitialNetGate']['Passed']);self.assertFalse(r['IntegerCountGates']['Policy/'+POLICIES[1]]['Passed']);self.assertEqual(2,r['Matching']['UnmatchedTrades'])
 def test_nonunique_actual_anchors_remain_unmatched(self):
  self.f.run['data']['trades'][1]['executionContext']['dcAtUtc']=self.f.run['data']['trades'][0]['executionContext']['dcAtUtc'];self.f.seal();r=self.f.compare();self.assertEqual(1,r['Matching']['MatchedPairs']);self.assertTrue(any(x['Side']=='Actual'and x['Reason']=='NonuniqueAnchor'for x in r['Unmatched']))
 def test_complete_evidence_outside_user_net_band_is_not_manual_review_ready(self):
  trade=self.f.run['data']['trades'][0];trade['closingFills'][0]['price']+=Decimal('1');context=trade['executionContext'];context.update(exitPrice='108.25',grossUsd='412.5',netUsd='408.02');self.f.seal();r=self.f.compare()
  self.assertTrue(r['EvidenceReadyForReview']);self.assertFalse(r['InitialNetGate']['Passed']);self.assertTrue(r['ManualReviewReadiness']['ExactAnchorMatchingComplete']);self.assertFalse(r['ManualReviewReady']);self.assertEqual(3,len(r['TradeByTrade']));self.assertFalse(r['FinalAcceptanceQualified'])
 def test_decimal_gate_inclusive_boundaries_zero_and_direction_crossing(self):
  expected={'NetPnlUsd':'-200.94','Trades':3,'WinsNetOfCosts':1,'LossesNetOfCosts':2,'Breakevens':0,'PolicyTradeCounts':{POLICIES[0]:3}}
  actual=copy.deepcopy(expected)
  for value,want in [('-221.034',True),('-180.846',True),('-221.0340001',False),('-180.8459999',False)]:
   actual['NetPnlUsd']=value;gate,_=C.numeric_gates(expected,actual);self.assertEqual(want,gate['Passed'])
  actual['NetPnlUsd']='1';gate,_=C.numeric_gates(expected,actual);self.assertTrue(gate['DirectionCrossing']);self.assertFalse(gate['Passed'])
  expected['NetPnlUsd']='0';gate,_=C.numeric_gates(expected,actual);self.assertFalse(gate['Applicable']);self.assertIsNone(gate['Passed'])
 def test_small_integer_counts_require_exact_and_zero_not_one(self):
  for expected,actual,want in [(3,3,True),(3,2,False),(3,4,False),(1,2,False),(0,1,False),(0,0,True),(10,9,True),(10,11,True),(10,12,False)]:self.assertEqual(want,C.count_gate(expected,actual)['Passed'])
 def test_frozen_baseline_hash_and_source_preset_bytes_tamper_rejected(self):
  with self.assertRaises(ValueError):C.compare(self.f.baseline_path,self.f.run['reportPath'],self.f.run['dataPath'],'0'*64)
  self.f.source.write_bytes(self.f.source.read_bytes()+b' ')
  with self.assertRaises(ValueError):self.f.compare()
 def test_unjoined_stopped_failure_pending_required_and_foreign_scope_rejected(self):
  original=copy.deepcopy(self.f.run)
  mutations=[lambda x:x['report'].update(workerJoined=False),lambda x:x['report'].update(result='Failed'),lambda x:x['report']['output']['completion'].update(outcome='Stopped'),lambda x:x['report']['output']['results']['RequiredProjections'].update(unpublishedOutbox=1),lambda x:x['data']['scope'].update(runId=F.uid(999))]
  for mutate in mutations:
   self.f.run=copy.deepcopy(original);mutate(self.f.run);self.f.seal()
   with self.subTest(mutate=mutate),self.assertRaises((ValueError,KeyError)):self.f.compare()
 def test_foreign_fill_authority_duplicate_external_and_context_pnl_rejected(self):
  original=copy.deepcopy(self.f.run)
  for mutate in [lambda x:x['report']['output']['results']['Financial']['strategyTrades'][0]['openingFills'][0].update(executionFillId=F.uid(98765)),lambda x:x['data']['trades'][1]['openingFills'][0].update(externalExecutionId=x['data']['trades'][0]['openingFills'][0]['externalExecutionId']),lambda x:x['data']['trades'][0]['executionContext'].update(netUsd='999')]:
   self.f.run=copy.deepcopy(original);mutate(self.f.run);self.f.seal(sync=False)
   with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.f.compare()
 def test_extra_contract_quantity_or_nonoverlap_exposure_rejected(self):
  original=copy.deepcopy(self.f.run)
  for mutate in [lambda t:t.update(cashMultiplier=25),lambda t:t['openingFills'][0].update(signedQuantity=2),lambda t:t['closingFills'][0].update(filledAtUtc='2026-11-04T15:00:00Z')]:
   self.f.run=copy.deepcopy(original);mutate(self.f.run['data']['trades'][0]);self.f.seal()
   with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.f.compare()
 def test_wrong_dates_capital_or_incomplete_source_interval_rejected(self):
  original=copy.deepcopy(self.f.run)
  mutations=[lambda x:x['report']['input'].update(startDate='2026-11-03'),lambda x:x['report']['output']['effectiveInput'].update(initialCapitalUsd=60000),lambda x:x['data']['sessions'][0].update(startUtc='2026-11-03T23:06:00Z')]
  for mutate in mutations:
   self.f.run=copy.deepcopy(original);mutate(self.f.run);self.f.seal()
   with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.f.compare()
 def test_source_journal_or_qualified_results_tamper_rejected(self):
  self.f.run['data']['journals'][0]['cashDeltaUsd']=1;self.f.seal(sync=False)
  with self.assertRaises(ValueError):self.f.compare()
 def test_one_fees_side_tamper_not_normalized_to_reference(self):
  self.f.run['data']['trades'][0]['closingFills'][0]['commissionUsd']=Decimal('2.25');self.f.seal()
  with self.assertRaises(ValueError):self.f.compare()

 def test_future_dc_signal_and_foreign_session_context_rejected(self):
  original=copy.deepcopy(self.f.run)
  for mutate in [lambda c:c.update(dcAtUtc='2026-11-04T14:32:01Z'),lambda c:c.update(signalAtUtc='2026-11-04T14:32:01Z'),lambda c:c['evidence'].update(sessionId='00000000000000000000000000000001/2026-11-03/ES20261218/RawTrades.v1')]:
   self.f.run=copy.deepcopy(original);mutate(self.f.run['data']['trades'][0]['executionContext']);self.f.seal()
   with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.f.compare()
 def test_current_stage_and_nonempty_failure_cannot_hide_behind_old_terminal(self):
  original=copy.deepcopy(self.f.run)
  for mutate in [lambda o:o['run'].update(stage='Failed'),lambda o:o.update(failure={'code':'unknown'}),lambda o:o['results']['Financial'].update(marginHeldUsd=1)]:
   self.f.run=copy.deepcopy(original);mutate(self.f.run['report']['output']);self.f.seal()
   with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.f.compare()
 def test_preset_bytes_and_raw_results_descriptor_tamper_rejected(self):
  self.f.preset.write_bytes(self.f.preset.read_bytes()+b' ')
  with self.assertRaises(ValueError):self.f.compare()
  self.f=Fixture(Path(self.temp.name));self.f.run['dataPath'].write_bytes(self.f.run['dataPath'].read_bytes()+b' ')
  with self.assertRaises(ValueError):self.f.compare()
 def test_boolean_capital_counts_and_preset_numeric_alias_are_rejected(self):
  self.f.run['report']['output']['results']['Financial']['capitalAudit']['capitalJournalCount']=True;self.f.seal(sync=False)
  with self.assertRaises(ValueError):self.f.compare()
  self.assertFalse(C.same_settings({'maximumcontracts':1},{'maximumcontracts':True}))
  self.assertTrue(C.same_settings({'value':1},{'value':Decimal('1.0')}))
 def test_typed_external_execution_identity_cannot_be_boolean(self):
  self.f.run['data']['trades'][0]['openingFills'][0]['externalExecutionId']=True;self.f.seal()
  with self.assertRaises(ValueError):self.f.compare()
 def test_cli_rejects_retuned_hash_and_preserves_existing_output(self):
  import sys
  from unittest.mock import patch
  output=self.f.root/'review.json';arguments=['tool','--baseline',str(self.f.baseline_path),'--backend-report',str(self.f.run['reportPath']),'--results-data',str(self.f.run['dataPath']),'--report',str(output),'--expected-baseline-sha256',sha(self.f.baseline_path.read_bytes())]
  with patch.object(sys,'argv',arguments),self.assertRaisesRegex(ValueError,'pinned'):C.main()
  self.assertFalse(output.exists());output.write_text('original')
  with patch.object(sys,'argv',arguments),self.assertRaisesRegex(ValueError,'CreateNew'):C.main()
  self.assertEqual('original',output.read_text())
if __name__=='__main__':unittest.main(verbosity=2)
