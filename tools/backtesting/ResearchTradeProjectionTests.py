import importlib.util,json,struct,tempfile,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location('projection',Path(__file__).with_name('Prepare-ResearchTradeComparison.py'));p=importlib.util.module_from_spec(spec);spec.loader.exec_module(p)
class ProjectionTests(unittest.TestCase):
 def setup_case(self,root):
  def save(n,v):f=root/n;f.write_text(json.dumps(v));return p.pin(f)
  raw=root/'raw.bin';raw.write_bytes(b''.join(struct.pack('<qi',ns,q) for ns,q in [(100,24000),(200,24001),(300,24004)]))
  t=dict(Date='2026-11-03',Contract='ES20261218',Branch='MorningBull',OfferID='legacy',Fraction=.25,DCRow=1,DCNs=100,SignalRow=1,SignalNs=100,EntryRow=2,EntryNs=200,EntryPrice=6000.25,ExitRow=3,ExitNs=300,ExitPrice=6001,Direction=1,Threshold=10,Distance=10,Target=6002,Reason='Stop',Gross=37.5,Costs=29.48,Net=8.02,Min=0,Max=8.02,LocalDrawdown=0)
  a=dict(t,StrategyCode='MorningBull',SignalDcRow=1,SourceEpoch='actual-epoch',SnapshotHash='a'*64,LockedThreshold=10,TrailDistance=10,EntryFraction=.25)
  m=dict(Contract='ResearchTradeProjectionInput.v1',ReferenceTrades=save('reference.json',dict(PlusMorningBear=[t])),ActualExecution=save('execution.json',dict(Trades=[a],FinancialActionsPerformed=False,ResearchSimulationOnly=True,TapeState='CompleteFlat',Tail=dict(Row=3))),ActualHealth=save('health.json',dict(attemptedGroups=1,snapshots=4,operatorDecisions=20,technicalStops=0,missingDecisions=0,financialEffectsObserved=False)),RawSource=p.pin(raw),OriginalAbsentEvidence=save('absence.json',dict(Snapshot='not retained',Operators='not retained',Instructions='not retained')),QualificationArtifact=save('qualification.json',dict(ExplicitResearchScope=True)),SessionDate='2026-11-03',FuturesContract='ES20261218',SourceEpoch='actual-epoch')
  members=[dict(Sha256=m[k]['sha256'],Bytes=m[k]['bytes']) for k in ['RawSource','ReferenceTrades','OriginalAbsentEvidence']]
  invocation=save('invocation.json',dict(Materialized=members))
  m['QualificationArtifact']=save('qualification.json',dict(Contract='FourStrategyLegacyResearchBaselineQualification.v1',CombinedTrades=428,OriginalInputsAndReferencesUnchanged=True,Invocation=invocation,CandidateTraceInventory=m['OriginalAbsentEvidence']))
  f=root/'input.json';f.write_text(json.dumps(m));return f,m,a
 def test_saved_one_based_and_physical_zero_based_mapping_exact(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);r=p.prepare(f,root/'out');self.assertTrue(r['CompleteSourceSession']);mapping=p.load(root/'out/ordinal-mappings.json')[0];self.assertEqual(1,mapping['legacySignalRow']);self.assertEqual(1,mapping['nativeSignalOrdinal']);proof=p.load(root/'out/source-mapping-proof.json');self.assertEqual(100,proof['checks'][0]['signalNs'])
 def wrong(self,field,value):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);a[field]=value;e=p.readpin(m['ActualExecution']);j=p.load(e);j['Trades']=[a];e.write_text(json.dumps(j));m['ActualExecution']=p.pin(e);f.write_text(json.dumps(m))
   with self.assertRaises(ValueError):p.prepare(f,root/'out')
 def test_time_mismatch_never_nearest_matches(self):self.wrong('SignalNs',101)
 def test_price_mismatch_never_tick_tolerates(self):self.wrong('EntryPrice',6000.5)
 def test_zero_based_saved_dc_is_rejected(self):self.wrong('SignalDcRow',0)
 def test_source_epoch_mismatch_is_rejected(self):self.wrong('SourceEpoch','other')
 def test_input_pin_tampering_is_rejected(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);Path(m['RawSource']['path']).write_bytes(b'bad')
   with self.assertRaises(ValueError):p.prepare(f,root/'out')
 def test_incomplete_session_cannot_qualify(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);e=p.readpin(m['ActualExecution']);j=p.load(e);j['Tail']['Row']=2;e.write_text(json.dumps(j));m['ActualExecution']=p.pin(e);f.write_text(json.dumps(m));r=p.prepare(f,root/'out');self.assertFalse(r['CompleteSourceSession']);self.assertFalse(p.load(root/'out/comparison-input.json')['qualification']['sourcesComplete'])
 def test_projection_roundtrips_through_actual_csharp_comparator(self):
  import subprocess
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);result=p.prepare(f,root/'out');manifest=result['ComparisonManifest'];report=root/'report.json'
   dll=Path(__file__).parent/'ResearchLifecycleComparison/bin/Debug/net11.0/ResearchLifecycleComparison.dll'
   run=subprocess.run(['dotnet',str(dll),manifest['path'],manifest['sha256'],str(report)],capture_output=True,text=True)
   self.assertEqual(0,run.returncode,run.stderr)
   actual=p.load(report)['result'];self.assertEqual('ExactMatch',actual['observableResearchParity']);self.assertEqual('NotQualifiedForScope',actual['fullPipelineLegacyParity'])
 def vocabulary_case(self,root,actual_reason='PLAN.ES_DAILY.TRAILING_STOP',pair='Stop'):
  f,m,a=self.setup_case(root);source=root/'original-code.cs';source.write_text('reason switch { "PLAN.ES_DAILY.TRAILING_STOP" => "Stop" };')
  vocabulary=root/'vocabulary.json';vocabulary.write_text(json.dumps(dict(Contract='ResearchLegacyReasonVocabulary.v1',Source=p.pin(source),Pairs={'PLAN.ES_DAILY.TRAILING_STOP':pair})));m['ReasonVocabulary']=p.pin(vocabulary)
  e=p.readpin(m['ActualExecution']);j=p.load(e);j['Trades'][0]['Reason']=actual_reason;e.write_text(json.dumps(j));m['ActualExecution']=p.pin(e);f.write_text(json.dumps(m));return f
 def test_original_versioned_reason_map_retains_both_raw_labels(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.vocabulary_case(root);p.prepare(f,root/'out');proof=p.load(root/'out/source-mapping-proof.json');self.assertEqual(['Stop','PLAN.ES_DAILY.TRAILING_STOP'],[r['raw'] for r in proof['rawExitReasons']]);self.assertEqual(['Stop','Stop'],[r['semantic'] for r in proof['rawExitReasons']]);self.assertIsNotNone(proof['reasonVocabulary'])
 def test_unknown_actual_reason_is_not_silently_normalized(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.vocabulary_case(root,'NEW_REASON')
   with self.assertRaisesRegex(ValueError,'not qualified'):p.prepare(f,root/'out')
 def test_pair_not_in_pinned_original_code_is_rejected(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.vocabulary_case(root,pair='PriceTarget')
   with self.assertRaisesRegex(ValueError,'absent from pinned'):p.prepare(f,root/'out')
 def test_entry_cap_and_native_exit_target_are_compared_by_explicit_pinned_roles(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);entry=root/'entry.cs';entry.write_text('target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0');exit=root/'exit.cs';exit.write_text('EsDailyPolicyIds.Morning => frame.BullExtension');roles=root/'roles.json';roles.write_text(json.dumps(dict(Contract='ResearchLegacyTargetRoles.v1',Sources=[p.pin(entry),p.pin(exit)])));m['TargetRoles']=p.pin(roles)
   e=p.readpin(m['ActualExecution']);j=p.load(e);j['Trades'][0].update(Target=None,LogicalEntryTarget=6002,BrokerFixedExitTarget=None);e.write_text(json.dumps(j));m['ActualExecution']=p.pin(e);f.write_text(json.dumps(m));p.prepare(f,root/'out');expected=p.load(root/'out/reference-traces.json')[0]['layers'][3]['fields'];actual=p.load(root/'out/actual-traces.json')[0]['layers'][3]['fields'];self.assertEqual(expected,actual);proof=p.load(root/'out/source-mapping-proof.json');self.assertEqual([6002,None],[r['originalTarget'] for r in proof['rawTargetRoles']]);self.assertEqual([6002,6002],[r['logicalEntryTarget'] for r in proof['rawTargetRoles']])
 def test_target_roles_cannot_fill_missing_actual_instruction(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,a=self.setup_case(root);entry=root/'entry.cs';entry.write_text('target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0');exit=root/'exit.cs';exit.write_text('EsDailyPolicyIds.Morning => frame.BullExtension');roles=root/'roles.json';roles.write_text(json.dumps(dict(Contract='ResearchLegacyTargetRoles.v1',Sources=[p.pin(entry),p.pin(exit)])));m['TargetRoles']=p.pin(roles);f.write_text(json.dumps(m))
   with self.assertRaisesRegex(ValueError,'LogicalEntryTarget'):p.prepare(f,root/'out')
 def cash_case(self,root,amount=2000,include_amount=True):
  f,m,a=self.setup_case(root);ref=p.readpin(m['ReferenceTrades']);j=p.load(ref);j['PlusMorningBear'][0].update(Branch='MorningBearATR10DD2000',StopVariant='DD2000',Distance=None,Target=5990);ref.write_text(json.dumps(j));old_ref=m['ReferenceTrades'];m['ReferenceTrades']=p.pin(ref)
  q=p.load(p.readpin(m['QualificationArtifact']));invocation=p.readpin(q['Invocation']);inventory=p.load(invocation);inventory['Materialized']=[dict(Sha256=m['ReferenceTrades']['sha256'],Bytes=m['ReferenceTrades']['bytes']) if x['Sha256']==old_ref['sha256'] else x for x in inventory['Materialized']];invocation.write_text(json.dumps(inventory));q['Invocation']=p.pin(invocation);qp=p.readpin(m['QualificationArtifact']);qp.write_text(json.dumps(q));m['QualificationArtifact']=p.pin(qp)
  e=p.readpin(m['ActualExecution']);j=p.load(e);j['Trades'][0].update(StrategyCode='MorningBear',CandidateId='actual-candidate',TrailDistance=40,Target=None,LogicalEntryTarget=None,BrokerFixedExitTarget=None);e.write_text(json.dumps(j));m['ActualExecution']=p.pin(e)
  entry=root/'entry.cs';entry.write_text('target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0');exit=root/'exit.cs';exit.write_text('EsDailyPolicyIds.Morning => frame.BullExtension');cash=root/'original-cash.py';cash.write_text('FrozenParameters=[2000];peaks-marks>=200000;Distance=None');roles=root/'roles.json';roles.write_text(json.dumps(dict(Contract='ResearchLegacyTargetRoles.v1',Sources=[p.pin(entry),p.pin(exit)],CashDrawdownPolicy=dict(Source=p.pin(cash),StopVariant='DD2000',Usd=2000))));m['TargetRoles']=p.pin(roles)
  instruction=dict(SnapshotHash='a'*64,CandidateId='actual-candidate',ProtectionKind='CashDrawdownNativeDown')
  if include_amount:instruction['DrawdownUsd']=amount
  workflow=root/'workflow.ndjson';workflow.write_text(json.dumps(dict(Prepared=[dict(Instruction=instruction,Risk=dict(BusinessDecision='RiskApproved'))]))+'\n');m['ActualWorkflow']=p.pin(workflow);f.write_text(json.dumps(m));return f
 def test_cash_dd_matches_actual_instruction_not_null_point_distance(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.cash_case(root);p.prepare(f,root/'out');left=p.load(root/'out/reference-traces.json')[0]['layers'][3]['fields'];right=p.load(root/'out/actual-traces.json')[0]['layers'][3]['fields'];self.assertEqual(left,right);self.assertNotIn('TrailDistance',left);self.assertEqual('2000',right['CashDrawdownUsd']['value']);proof=p.load(root/'out/source-mapping-proof.json');self.assertEqual(5990,proof['rawTargetRoles'][0]['originalTarget']);self.assertIsNone(proof['rawTargetRoles'][1]['originalTarget']);self.assertEqual('NotApplicableToCashDrawdown',proof['cashDrawdownProtectionRoles'][0]['originalPointDistanceState'])
 def test_cash_dd_mismatch_is_retained_for_comparator_rejection(self):
  import subprocess
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.cash_case(root,2001);prepared=p.prepare(f,root/'out');left=p.load(root/'out/reference-traces.json')[0]['layers'][3]['fields'];right=p.load(root/'out/actual-traces.json')[0]['layers'][3]['fields'];self.assertEqual('2000',left['CashDrawdownUsd']['value']);self.assertEqual('2001',right['CashDrawdownUsd']['value']);self.assertNotEqual(left,right)
   manifest=prepared['ComparisonManifest'];dll=Path(__file__).parent/'ResearchLifecycleComparison/bin/Debug/net11.0/ResearchLifecycleComparison.dll';report=root/'report.json';run=subprocess.run(['dotnet',str(dll),manifest['path'],manifest['sha256'],str(report)],capture_output=True,text=True);self.assertEqual(2,run.returncode,run.stderr);actual=p.load(report)['result'];self.assertEqual('UnexplainedMismatch',actual['observableResearchParity']);self.assertEqual('Trade.CashDrawdownUsd',actual['trades'][0]['firstObservableDivergence']['field'])
 def test_cash_dd_missing_actual_instruction_value_is_rejected(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.cash_case(root,include_amount=False)
   with self.assertRaisesRegex(ValueError,'DrawdownUsd'):p.prepare(f,root/'out')
 def test_gzip_cash_workflow_matches_plain_projection(self):
  import gzip
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f=self.cash_case(root);m=p.load(f);source=p.readpin(m['ActualWorkflow']);compressed=root/'workflow.ndjson.gz';compressed.write_bytes(gzip.compress(source.read_bytes()));m['ActualWorkflow']=p.pin(compressed);f.write_text(json.dumps(m));p.prepare(f,root/'out');self.assertEqual('2000',p.load(root/'out/actual-traces.json')[0]['layers'][3]['fields']['CashDrawdownUsd']['value'])
if __name__=='__main__':unittest.main()
