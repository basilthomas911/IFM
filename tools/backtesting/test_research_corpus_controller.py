import importlib.util,json,tempfile,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location('controller',Path(__file__).with_name('Run-ResearchCorpus.py'))
c=importlib.util.module_from_spec(spec);spec.loader.exec_module(c)
class ControllerContractTests(unittest.TestCase):
 def setUp(self):
  self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup);self.root=Path(self.temp.name);self.date='2024-12-04';self.case=self.root/(self.date+'-ES20241220');self.case.mkdir()
  self.summary=dict(input=dict(valueDate=self.date,contract='ES20241220'),tapeState='CompleteFlat',groups=1,workflowTraceBytes=100,health=dict(technicalStops=0,missingDecisions=0,financialEffectsObserved=False))
  self.save(self.root/'result.json',dict(healthy=True,completed=True,sessions=[self.summary],financialActionsPerformed=False,developmentStarted=False,ownedProfileQualified=False))
  self.save(self.case/'entry-dispatch-final.json',dict(joined=True,maximumInFlightEntryBatches=1,status=dict(ownedBatches=0,declaredBytes=0,rejected=0,expired=0,failed=0,completed=1)))
  self.save(self.case/'execution.json',dict(completeFlat=True,hasOpenPosition=False,hasPendingEntry=False))
  (self.case/'workflow.ndjson.gz').write_bytes(b'qualified-storage-fixture')
  self.fmt=dict(Contract='ResearchTrace.LosslessGzipUtf8Ndjson.v1',FooterSealed=True,UncompressedBytes=100,CompressedBytes=25)
  self.fmt['CompressedBytes']=(self.case/'workflow.ndjson.gz').stat().st_size;self.save(self.case/'trace-format.json',self.fmt)
 def save(self,p,x):p.write_text(json.dumps(x))
 def test_complete_flat_qualified_trace_accepted(self):self.assertEqual(c.validate_result(self.root,self.date)['groups'],1)
 def test_unsealed_partial_trace_rejected(self):
  self.fmt['FooterSealed']=False;self.fmt['PartialTrace']=True;self.save(self.case/'trace-format.json',self.fmt)
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date)
 def test_wrong_uncompressed_count_rejected(self):
  self.fmt['UncompressedBytes']=99;self.save(self.case/'trace-format.json',self.fmt)
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date)
 def test_mutated_gzip_length_rejected(self):
  (self.case/'workflow.ndjson.gz').write_bytes(b'changed')
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date)
 def test_nonflat_or_open_tail_rejected(self):
  self.save(self.case/'execution.json',dict(completeFlat=False,hasOpenPosition=True,hasPendingEntry=False))
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date)
 def test_unexpected_loaded_module_rejected(self):
  pins=[dict(path=str(self.root/f'{i}.json'),sha256=str(i)) for i in range(4)]
  self.save(self.root/'run-bindings.json',dict(zip(('manifest','baseModel','creationSupplement','authenticDefinitions'),pins))|dict(modules=[dict(path='foreign.dll',sha256='bad')]))
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date,dict(inputs=pins),[])
 def test_completed_artifact_hash_detects_changes(self):
  p=self.root/'original';p.write_bytes(b'original');pin=c.pin(p);self.assertTrue(c.valid_pin(pin));p.write_bytes(b'mutated');self.assertFalse(c.valid_pin(pin))
 def readiness_case(self):
  profile=dict(path=str(self.root/'profile.json'),sha256='11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a',bytes=1)
  raw='b'*64;self.summary['input']['scope']=dict(tradesSha256=raw);self.summary['health']['technicalStops']=1
  record=dict(decisionId='actual-evidence-fixture',rawSourceSha256=raw,rawDecisionSha256='a'*64,snapshotHash='c'*64,absentEmaSeeds=['EMA200'],capturedValid=True,capturedWarm=False,barEndNs=100,publishedNs=1000000100,knowledgeCutNs=1000000200)
  q=dict(contract='ResearchColdSourceReadinessQualification.v1',profile=profile,rawTechnicalStops=1,expectedSourceUnavailableRecords=1,unexpectedTechnicalStops=0,missingDecisions=0,financialEffectsObserved=False,executionQualified=True,records=[record]);self.summary['sourceReadiness']=q
  self.save(self.root/'result.json',dict(healthy=False,completed=True,executionQualified=True,readinessProfile=profile,sessions=[self.summary],financialActionsPerformed=False,developmentStarted=False,ownedProfileQualified=False))
  self.save(self.case/'source-readiness-qualification.json',q)
  pins=[dict(path=str(self.root/f'{i}.json'),sha256=str(i)) for i in range(4)]
  self.save(self.root/'run-bindings.json',dict(zip(('manifest','baseModel','creationSupplement','authenticDefinitions'),pins))|dict(sourceReadinessProfile=profile,modules=[]))
  return dict(inputs=pins,sourceReadinessProfile=profile),q
 def save_readiness(self,q):
  self.save(self.case/'source-readiness-qualification.json',q);r=c.read(self.root/'result.json');r['sessions'][0]['sourceReadiness']=q;self.save(self.root/'result.json',r)
 def test_qualified_cold_source_does_not_fake_raw_healthy(self):
  config,q=self.readiness_case();self.assertEqual(c.validate_result(self.root,self.date,config,[])['health']['technicalStops'],1)
 def test_warm_true_proof_not_allowed(self):
  config,q=self.readiness_case();q['records'][0]['capturedWarm']=True;self.save_readiness(q)
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date,config,[])
 def test_unexplained_technical_counter_not_allowed(self):
  config,q=self.readiness_case();q['unexpectedTechnicalStops']=1;self.save_readiness(q)
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date,config,[])
 def test_missing_proof_cannot_clear_raw_counter(self):
  config,q=self.readiness_case();q['records']=[];q['expectedSourceUnavailableRecords']=0;self.save_readiness(q)
  with self.assertRaises(AssertionError):c.validate_result(self.root,self.date,config,[])
if __name__=='__main__':unittest.main()
