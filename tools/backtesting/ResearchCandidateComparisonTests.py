import importlib.util,json,tempfile,struct,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location('candidate_compare',Path(__file__).with_name('Compare-ResearchCandidates.py'));c=importlib.util.module_from_spec(spec);spec.loader.exec_module(c);p=c.p
class CandidateTests(unittest.TestCase):
 def setup_case(self,root):
  def save(n,v):f=root/n;f.write_text(json.dumps(v));return p.pin(f)
  def f(v):return dict(status='Present',value=v)
  def n(v):return f(dict(numericType='Int64',exactText=str(v)))
  def b(v):return f(dict(numericType='Float64',bitsHex=struct.pack('>d',v).hex()))
  candidate=dict(Mode='Ticks',Date='2026-11-03',Policy='ES.Daily.MorningBull.GuardedEntry.v1',DCRow=1,SignalRow=2,Pressure=dict(Qualified=True,Activity=1.25,Efficiency=.2,GapVolumeShare=0,CoverageSeconds=1800,MaximumSourceNs=100,HistoryQualified=True,FailureSeverity=.8),Accepted=True,Reason='BaselinePressureCompatible')
  legacy=save('candidate.json',dict(Plan='Ticks-Test',Mode='Ticks',Status='Passed',Candidates=[candidate]))
  raw=root/'raw.bin';raw.write_bytes(struct.pack('<qi',100,24000)+struct.pack('<qi',200,24001));rawpin=p.pin(raw)
  dc=f(dict(sourceOrdinal=n(1),eventNs=n(100),price=f(dict(numericType='Decimal',exactText='6000'))))
  pressure=f(dict(qualification=f('Qualified'),activity=b(1.25),efficiency=b(.2),gapVolumeShare=b(0),baselineUsableSeconds=n(1800),maximumSourceNs=n(100)))
  payload=f(dict(wave=f(dict(dc=dc)),pressure=pressure,history=f(dict(qualified=f(dict(value=True)),failureSeverity=b(.8)))))
  snapshot=dict(identity=dict(strategyCode='MorningBull',namespace='Research',evaluationScopeId='scope'),snapshotHash='a'*64,observationCut=f(dict(sourceEpoch=f('epoch'),sourceOrdinal=n(2),signalCreatedNs=n(200))),instrumentSession=f(dict(contract=f('ES20261218'),valueDate=f('2026-11-03'))),morningBull=payload)
  outcome=dict(type='Map',value=dict(keep=dict(type='Boolean',value=True),reason=dict(type='String',value='BaselinePressureCompatible')))
  selection=dict(snapshotHash='a'*64,operator='TradeSelection',reasonCode='ES_DAILY.SELECTED',candidateAssessment=dict(checks=[dict(ruleCode='TS.PRESSURE_OUTCOME',actual=outcome)]))
  workflow=root/'workflow.ndjson';workflow.write_text(json.dumps(dict(actual=dict(snapshots=[snapshot],decisions=[selection])))+'\n')
  state=save('source-state.json',dict(SourceEpoch='epoch',EvaluationScope='scope',SnapshotNamespace='Research'))
  archive=save('archive.json',dict(ArchiveFiles=[dict(Sha256=legacy['sha256'],Bytes=legacy['bytes']),dict(Sha256=rawpin['sha256'],Bytes=rawpin['bytes'])]))
  m=dict(Contract='ResearchCandidateComparisonInput.v1',ArchiveManifest=archive,LegacyCandidatePartition=legacy,ActualWorkflow=p.pin(workflow),ActualSourceState=state,RawSource=rawpin,PlanKey='Ticks-Test',SessionDate='2026-11-03',FuturesContract='ES20261218');input=root/'input.json';input.write_text(json.dumps(m));return input,m,snapshot,selection
 def test_exact_fields_use_actual_recorded_outcome(self):
  with tempfile.TemporaryDirectory() as d:
   r=Path(d);input,m,s,a=self.setup_case(r);report=c.compare(input,r/'report.json');self.assertEqual('ExactMatch',report['ObservableCandidateFieldsParity']);self.assertEqual('NotQualifiedForScope',report['FullPipelineLegacyParity']);self.assertFalse(report['StrategyRulesRecomputed'])
 def changed(self,kind):
  with tempfile.TemporaryDirectory() as d:
   r=Path(d);input,m,s,a=self.setup_case(r)
   if kind=='reason':a['candidateAssessment']['checks'][0]['actual']['value']['reason']['value']='DifferentActualReason'
   if kind=='accepted':a['candidateAssessment']['checks'][0]['actual']['value']['keep']['value']=False
   if kind=='missing':a['candidateAssessment']['checks']=[]
   if kind=='pressure':s['morningBull']['value']['pressure']['value']['activity']['value']['bitsHex']=struct.pack('>d',1.26).hex()
   if kind=='ordinal':s['observationCut']['value']['sourceOrdinal']['value']['exactText']='1'
   if kind=='history':s['morningBull']['value']['history']['value']['qualified']['value']['value']=False
   w=r/'workflow.ndjson';w.write_text(json.dumps(dict(actual=dict(snapshots=[s],decisions=[a])))+'\n');m['ActualWorkflow']=p.pin(w);input.write_text(json.dumps(m));return c.compare(input,r/'report.json')
 def test_reason_difference_not_recomputed_or_normalized(self):self.assertEqual('UnexplainedMismatch',self.changed('reason')['ObservableCandidateFieldsParity'])
 def test_accepted_difference_not_hidden_by_other_fields(self):self.assertEqual('UnexplainedMismatch',self.changed('accepted')['ObservableCandidateFieldsParity'])
 def test_missing_recorded_reason_stays_unqualified(self):self.assertEqual('NotQualifiedForScope',self.changed('missing')['ObservableCandidateFieldsParity'])
 def test_pressure_numeric_difference_no_tolerance(self):self.assertEqual('UnexplainedMismatch',self.changed('pressure')['ObservableCandidateFieldsParity'])
 def test_separate_history_qualification_compared(self):self.assertEqual('UnexplainedMismatch',self.changed('history')['ObservableCandidateFieldsParity'])
 def test_no_nearest_ordinal_fallback(self):self.assertEqual('NotQualifiedForScope',self.changed('ordinal')['ObservableCandidateFieldsParity'])
 def test_gzip_workflow_preserves_exact_candidate_comparison(self):
  import gzip
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);f,m,s,a=self.setup_case(root);source=p.readpin(m['ActualWorkflow']);compressed=root/'workflow.ndjson.gz';compressed.write_bytes(gzip.compress(source.read_bytes()));m['ActualWorkflow']=p.pin(compressed);f.write_text(json.dumps(m));self.assertEqual('ExactMatch',c.compare(f,root/'result.json')['ObservableCandidateFieldsParity'])
if __name__=='__main__':unittest.main()
