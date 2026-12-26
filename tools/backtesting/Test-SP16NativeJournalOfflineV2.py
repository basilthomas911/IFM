import unittest,importlib.util,copy
from pathlib import Path
s=importlib.util.spec_from_file_location('source_v2',Path(__file__).with_name('Review-SP16NativeJournalOfflineV2.py'));m=importlib.util.module_from_spec(s);s.loader.exec_module(m);ROOT=Path(__file__).resolve().parents[2]
class DistinctSourceRevisionsTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  actual=m.load(next((ROOT/'.artifacts/w04/private/components/sp16-source-journal-0f0b47097f3646808caf3f568bd37056').rglob('actual-source-journal.json')));a=actual['ActualSource'];cls.op=dict(ActualSource=dict(NativeEpoch=a['NativeEpoch'],ActualCommittedSource=a['ActualCommittedSource'],ActualOriginalCommands=[dict(OriginalCommandId=c['OriginalCommandId'],OriginalEventNs=c['OriginalEventNs'])for c in a['ActualOriginalCommands']]),After=dict(Events=actual['After']['Events']));cls.typed=m.load(ROOT/'.artifacts/sp16/native-journal-offline-verifier-v2-data-attempt2/decoded-original-source-events-logical-order.json')
 def test_actual_typed_1707_domain_3413_stream_and_final_body_conserve_commands(self):m.validate_session_revisions(self.op,self.typed)
 def test_old_conflation_and_each_independent_missing_corrupt_dimension_reject(self):
  cases=[lambda o,t:o['ActualSource']['ActualCommittedSource'].__setitem__('CommittedRevision',3413),lambda o,t:t['Rows'].pop(1),lambda o,t:t['Rows'].append(copy.deepcopy(t['Rows'][-2])),lambda o,t:t['Rows'].__setitem__(slice(1,3),list(reversed(t['Rows'][1:3]))),lambda o,t:t['Rows'][1].__setitem__('Kind','Frame'),lambda o,t:t['Rows'][-2].__setitem__('DomainRevision',1708),lambda o,t:t['Rows'][2].__setitem__('SessionRevision',1),lambda o,t:t['Rows'][2].__setitem__('PreviousOrdinal',1),lambda o,t:t['Rows'][-2].__setitem__('NativeOperationsPruned',1193),lambda o,t:t['Rows'][-2].__setitem__('OrderedOperationsSha256','a'*64),lambda o,t:t['Rows'][4].__setitem__('Id',t['Rows'][0]['Id']),lambda o,t:t['FinalSnapshot']['Definition'].__setitem__('Revision',1708),lambda o,t:t['FinalSnapshot']['Definition']['Operations'][0].__setitem__('NativeSource',True),lambda o,t:t['FinalSnapshot']['Definition']['NativeCursor'].__setitem__('Epoch','foreign'),lambda o,t:t['Rows'][-2].__setitem__('TradeDecisions',1),lambda o,t:t['FinalSnapshot']['Definition']['Decisions'].append(dict(Accepted=True)),lambda o,t:t['Rows'][2]['Frames'][0].__setitem__('OriginalNativeObservationId','foreign'),lambda o,t:t['FinalSnapshot'].__setitem__('PayloadSha256','a'*64),lambda o,t:t['Rows'][1]['Session'].__setitem__('ScopeId','foreign'),lambda o,t:t['Rows'][1].__setitem__('EventVersion',99),lambda o,t:t['Rows'][2]['Frames'][0].__setitem__('SourceUnqualified',True),lambda o,t:t['Rows'][0].__setitem__('CommandId','11111111-1111-1111-1111-111111111111'),lambda o,t:t['Rows'][2]['Frames'].append(copy.deepcopy(t['Rows'][2]['Frames'][0])),lambda o,t:t['Rows'][1].__setitem__('SourceEpoch','foreign'),lambda o,t:t['FinalSnapshot']['Definition'].__setitem__('NativeFactCalibrationReceiptSha256','a'*64),lambda o,t:o['After']['Events'][0].__setitem__('EventType','Financial.Fill'),lambda o,t:o['ActualSource']['ActualCommittedSource'].__setitem__('SourceFrames',3413)]
  for index,mutate in enumerate(cases):
   with self.subTest(corruption=index):
    o=copy.deepcopy(self.op);t=copy.deepcopy(self.typed);mutate(o,t)
    with self.assertRaises((ValueError,KeyError)):m.validate_session_revisions(o,t)
class ExactLaneSerializerPairTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  s=importlib.util.spec_from_file_location('owned_v2',Path(__file__).with_name('Review-SP16NativeJournalOwnedOfflineV2.py'));cls.owned=importlib.util.module_from_spec(s);s.loader.exec_module(cls.owned)
 def fixture(self):
  a=dict(ActualSource=dict(MarketBootstrap=dict(ActualReadCut=dict(Values=[dict(Contract=dict(Lane=1,ContractId='ES20261218'))]))),OriginalNs=1793803079000000000);b=copy.deepcopy(a);b['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'][0]['Contract']['Lane']='FuturesGlbx';return a,b
 def test_actual_selected_numeric_and_string_enum_representations_are_equal_without_mutation(self):
  a,b=self.fixture();self.owned.compare_controller_operation(a,b,m.require);self.assertEqual(1,a['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'][0]['Contract']['Lane'])
 def test_no_other_lane_or_outside_field_can_be_normalized(self):
  for value in [2,True,'FuturesGlbx',None]:
   a,b=self.fixture();a['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'][0]['Contract']['Lane']=value
   with self.subTest(lane=value),self.assertRaises(ValueError):self.owned.compare_controller_operation(a,b,m.require)
  a,b=self.fixture();a['OriginalNs']+=1
  with self.assertRaises(ValueError):self.owned.compare_controller_operation(a,b,m.require)
  a,b=self.fixture();b['ActualSource']['MarketBootstrap']['ActualReadCut']['Values'][0]['Contract']['Lane']='FuturesXcbf'
  with self.assertRaises(ValueError):self.owned.compare_controller_operation(a,b,m.require)

if __name__=='__main__':unittest.main()
