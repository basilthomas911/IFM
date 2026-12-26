"""Independent test harness for the separate 12-worker controller; never launches research."""
import importlib.util,sys,unittest
from pathlib import Path
from unittest.mock import patch

def load(name,file):
 spec=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file));module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module);return module
controller=load('controller12','Run-ResearchCorpus12.py')
existing=load('controller_contract_tests12','test_research_corpus_controller.py')
existing.c=controller
class WorkerBoundTests(unittest.TestCase):
 class BoundPassed(Exception):pass
 def invoke(self,n):
  with patch.object(sys,'argv',['Run-ResearchCorpus12.py','--config','unread-config.json','--output','unwritten-output','--workers',str(n)]),patch.object(controller,'read',side_effect=self.BoundPassed),patch.object(controller.subprocess,'Popen',side_effect=AssertionError('No process may start')):controller.main()
 def test_twelve_passes_worker_bound_and_reaches_config_validation(self):
  with self.assertRaises(self.BoundPassed):self.invoke(12)
 def test_thirteen_rejected_before_config_or_process(self):
  with self.assertRaises(AssertionError):self.invoke(13)
if __name__=='__main__':
 suite=unittest.TestSuite([unittest.defaultTestLoader.loadTestsFromModule(existing),unittest.defaultTestLoader.loadTestsFromTestCase(WorkerBoundTests)])
 result=unittest.TextTestRunner(verbosity=2).run(suite);sys.exit(0 if result.wasSuccessful() else 1)
