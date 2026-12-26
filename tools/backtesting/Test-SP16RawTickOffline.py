import copy,importlib.util,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location('v',Path(__file__).with_name('Review-SP16RawTickOffline.py'));m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
def fixture():
 p=dict(Schema='IFM.SP16.NormalizedTick.PostgresReadback.v1',Database='private',Principal='restricted',RunId='run1',Generation=1,Events=2,QuoteCells=1,RetainedBytes=4064,ActualSourceStateSha256='a'*64,FinancialMutationProof='NotAssessed.BySourceWriter')
 return dict(Schema='IFM.SP16.RawTickOwnedResult.v1',Retirement=dict(RunId='run1',Generation=1),Qualification=dict(SqlQualification=dict(AcceptedSqlComponentOnly=True,DuplicateWasIdempotent=True,ChangedTradeColumnRejected=True,ConflictingOriginalEventRejected=True,NativeSourceProof='NotAssessed.NoNativeInvocation',FinancialMutationProof='NotAssessed.RequiresIndependentBeforeAfterFinancialObservation',Positive=p,Restored=copy.deepcopy(p)),IndependentFinancialAbsence=dict(Schema='IFM.SP16.FreshPrivateNoFinancialMutation.v1',FreshBeforeTableCount=0,AfterOnlyDeclaredSourceTables=True,HasFinancialTables=False,ActualTables=['public.harness_native_quote_cells','public.harness_native_tick_events'])))
class Tests(unittest.TestCase):
 def verify(self,x):m.validate_raw_result(x,lambda ok,name:self.assertTrue(ok,name))
 def test_exact_typed_actual_shape(self):self.verify(fixture())
 def test_changed_restore(self):x=fixture();x['Qualification']['SqlQualification']['Restored']['ActualSourceStateSha256']='b'*64;self.assertRaises(AssertionError,self.verify,x)
 def test_foreign_financial_table(self):x=fixture();x['Qualification']['IndependentFinancialAbsence']['ActualTables'].append('public.order_fills');self.assertRaises(AssertionError,self.verify,x)
 def test_nonfresh(self):x=fixture();x['Qualification']['IndependentFinancialAbsence']['FreshBeforeTableCount']=1;self.assertRaises(AssertionError,self.verify,x)
 def test_wrong_attempt(self):x=fixture();x['Retirement']['RunId']='run2';self.assertRaises(AssertionError,self.verify,x)
 def test_missing_negative_evidence(self):x=fixture();x['Qualification']['SqlQualification']['ChangedTradeColumnRejected']=False;self.assertRaises(AssertionError,self.verify,x)
 def test_self_certified_finance(self):x=fixture();x['Qualification']['SqlQualification']['Positive']['FinancialMutationProof']='Proven';self.assertRaises(AssertionError,self.verify,x)
class StopTests(unittest.TestCase):
 def fixture(self):
  controller=dict(ProcessId=100,StartedUtcTicks=1000,Image='owned.exe',ImageSha256='a'*64)
  return dict(Schema='IFM.RootStoppedObservation.v2',ControllerProcessId=100,Controller=controller,ControllerAbsent=True,PostgresPortAbsent=True,PostgresPort=15432,OriginalClusterStarted=False),dict(Controller=copy.deepcopy(controller))
 def verify(self,f,i):m.validate_stop(f,i,lambda ok,name:self.assertTrue(ok,name))
 def test_actual_v2_shape(self):f,i=self.fixture();self.verify(f,i)
 def test_same_pid_foreign_process_identity_rejected(self):f,i=self.fixture();f['Controller']['StartedUtcTicks']+=1;self.assertRaises(AssertionError,self.verify,f,i)
 def test_absent_wrong_port_not_enough(self):f,i=self.fixture();f['PostgresPort']=5432;self.assertRaises(AssertionError,self.verify,f,i)
if __name__=='__main__':unittest.main()
