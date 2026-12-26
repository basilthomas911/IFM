import importlib.util,copy,unittest,pathlib
s=importlib.util.spec_from_file_location('d',pathlib.Path(__file__).with_name('ResearchRecordedDifferenceDisposition.py'));d=importlib.util.module_from_spec(s);s.loader.exec_module(d)
class NumericDispositionTests(unittest.TestCase):
 def fixture(self):
  base=pathlib.Path('D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1/audit-rolling-v1/2025-02-03')
  return d.p.load(base/'trade/comparison-report.json')['result'],d.p.load(base/'candidate-comparison.json')
 def known(self):return dict(Original='10.700829855321784',Current='10.700829855321782',UlpDistance=1)
 def test_actual_known_case_remains_failed_strict_and_verified_execution(self):
  p=pathlib.Path('D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1/audit-rolling-v1/2025-02-03/session-review.json')
  result=d.assess_report(p,d.ROOT/'.artifacts/research-parity/full499-numeric-difference-reporting-disposition-v1.json','93d0acece0e0a7ce79be575795a2a4ebbcb260b013676c27b115544cc2944421')
  self.assertFalse(result['OriginalPassed']);self.assertFalse(result['StrictEligibleFieldParity']);self.assertTrue(result['CurrentExecutionVerified']);self.assertTrue(result['ReviewContinues']);self.assertFalse(result['ToleranceApplied'])
 def test_other_field_value_identity_or_unavailable_never_approved(self):
  for mode in ['money','value','identity','unknown','candidate']:
   with self.subTest(mode=mode):
    t,c=self.fixture();trade=t['trades'][0]
    if mode=='money':trade['differences'].append(dict(layer='Trade',field='Trade.Net',verdict='UnexplainedMismatch',expected='1',actual='2'))
    elif mode=='value':next(x for x in trade['differences'] if x['field']=='Opportunity.LockedThreshold')['actual']='10.700829855321780'
    elif mode=='identity':trade['mappingDisposition']='UnmatchedActualOpportunity'
    elif mode=='unknown':trade['differences'].append(dict(layer='Trade',field='evidence',verdict='NotQualifiedForScope'))
    else:c['ObservableCandidateFieldsParity']='NotQualifiedForScope'
    self.assertEqual([],d.recorded_numeric_differences(t,c,self.known()))
 def test_category_keeps_new_named_pairs_strict_failed(self):
  path=pathlib.Path('D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1/audit-rolling-v4/2025-04-15/session-review.json')
  result=d.assess_report(path,d.ROOT/'.artifacts/research-parity/full499-numeric-difference-reporting-disposition-v2.json','9d1d53fcfc17471c7be86654464b71981b3ff15d058ae249da51bcd2108bee86')
  self.assertEqual(d.p.pin(path),result['OriginalReview']);self.assertFalse(result['StrictEligibleFieldParity']);self.assertTrue(result['CurrentExecutionVerified']);self.assertEqual(2,len(result['RecordedNumericDifferences']));self.assertTrue(result['ReviewContinues']);self.assertFalse(result['ToleranceApplied'])
 def test_category_not_a_wider_value_tolerance(self):
  t,c=self.fixture();known=dict(Field='Opportunity.LockedThreshold',UlpDistanceExactly=1)
  diff=next(x for x in t['trades'][0]['differences'] if x['field']=='Opportunity.LockedThreshold');diff['actual']='10.700829855321780'
  self.assertEqual([],d.recorded_numeric_differences(t,c,known))
if __name__=='__main__':unittest.main()
