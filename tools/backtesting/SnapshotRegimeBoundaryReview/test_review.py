import unittest,copy
import review
class BoundaryReviewTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.case=review.read(review.SOURCE/'matrix12/AfternoonBullFade.OutsideWindow/case.json')
  cls.old=review.read(review.PRICING/'matrix12/AfternoonBullFade.OutsideWindow/expected.json')
  cls.new=review.read(review.SUPPLEMENT/'AfternoonBullFade.OutsideWindow.expected.json')
 def test_exact_authored_two_leaf_revision(self):self.assertEqual('Down',review.verify_revision(self.case,self.old,self.new)['RequiredWave'])
 def test_unchanged_wrong_old_tuple_is_rejected(self):
  with self.assertRaisesRegex(ValueError,'two exact'):review.verify_revision(self.case,self.old,self.old)
 def test_changed_execution_status_is_rejected(self):
  new=copy.deepcopy(self.new);new['groups'][0]['targets'][3]['operators'][0]['executionStatus']='Failed'
  with self.assertRaises(ValueError):review.verify_revision(self.case,self.old,new)
 def test_different_downstream_stage_is_rejected(self):
  new=copy.deepcopy(self.new);new['groups'][0]['targets'][3]['operators'][4]['decision']='RiskApproved'
  with self.assertRaises(ValueError):review.verify_revision(self.case,self.old,new)
 def test_added_trade_request_is_rejected(self):
  new=copy.deepcopy(self.new);new['prepared'].append({'brokerLimit':5985})
  with self.assertRaises(ValueError):review.verify_revision(self.case,self.old,new)
 def test_changed_group_claim_is_rejected(self):
  new=copy.deepcopy(self.new);new['groups'][0]['unexpectedClaim']='Consumed'
  with self.assertRaises(ValueError):review.verify_revision(self.case,self.old,new)
 def test_changed_original_signal_is_not_accepted_as_same_boundary(self):
  case=copy.deepcopy(self.case);s=next(x for x in case['snapshots']if x['identity']['strategyCode']=='AfternoonBearExtension');s['observationCut']['value']['signalCreatedNs']['value']['exactText']='1793822399999999999'
  with self.assertRaisesRegex(ValueError,'boundary'):review.verify_revision(case,self.old,self.new)
 def test_changed_wave_cannot_fit_the_expected_direction_rejection(self):
  case=copy.deepcopy(self.case);s=next(x for x in case['snapshots']if x['identity']['strategyCode']=='AfternoonBearExtension');s['afternoonBearExtension']['value']['wave']['value']['direction']['value']='Down'
  with self.assertRaisesRegex(ValueError,'upward wave'):review.verify_revision(case,self.old,self.new)
 def test_second_window_end_is_excluded_before_direction(self):
  case=copy.deepcopy(self.case);s=next(x for x in case['snapshots']if x['identity']['strategyCode']=='AfternoonBearExtension');s['observationCut']['value']['signalCreatedNs']['value']['exactText']='1793825100000000000'
  self.assertEqual(('NotApplicable','RD.OUTSIDE_ENTRY_WINDOW'),review.derive(s))
 def test_complete_independent_static_matrix_audit(self):
  report=review.run();self.assertEqual(100,report['IndependentRegimeRowsAudited']);self.assertEqual(499,report['OtherMatrixOperatorTuplesUnchanged'])
if __name__=='__main__':unittest.main(verbosity=2)
