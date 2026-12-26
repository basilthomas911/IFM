import copy, unittest
from decimal import Decimal as D
import review

class ReviewTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        row=review.read(review.SUPPLEMENT/'matrix12/expected-index.json')['expected'][3]
        old=review.read(review.SOURCE/'matrix12/expected-index.json')['expected'][3]
        cls.new=review.read(row['expectedPath']);cls.old=review.read(old['expectedPath'])
        cls.case=review.read(review.SOURCE/'matrix12/MorningBear.StatefulOneShot/case.json')

    def test_short_signed_floor_is_not_positive_floor(self):
        result,stages=review.price(D('5992.25'),D('5992.50'),D('.25'),D('.5'),-1)
        self.assertEqual(D('5992.50'),result)
        self.assertEqual([D('-5992.25'),D('-5992.50'),D('-5992.375'),D('-5992.3125'),D('-5992.50'),D('-5992.50')],stages)

    def test_long_preserves_existing_price(self):
        self.assertEqual(D('6002.25'),review.price(D('6002.25'),D('6002.50'),D('.25'),D('.5'),1)[0])

    def test_correct_authored_case_is_accepted(self):
        self.assertEqual(['/prepared/0/brokerLimit'],review.verify_expected(self.case,self.old,self.new)[0])

    def test_old_short_price_rejected(self):
        with self.assertRaisesRegex(ValueError,'derived broker'):
            review.verify_expected(self.case,self.old,self.old)

    def test_stage_outcome_corruption_rejected(self):
        new=copy.deepcopy(self.new);new['groups'][0]['targets'][0]['operators'][0]['decision']='RiskApproved'
        with self.assertRaisesRegex(ValueError,'unlisted'):review.verify_expected(self.case,self.old,new)

    def test_consumption_corruption_rejected(self):
        new=copy.deepcopy(self.new);new['groups'][0]['groupId']='foreign'
        with self.assertRaisesRegex(ValueError,'unlisted'):review.verify_expected(self.case,self.old,new)

    def test_prepared_direction_corruption_rejected(self):
        new=copy.deepcopy(self.new);new['prepared'][0]['direction']=1
        with self.assertRaisesRegex(ValueError,'unlisted'):review.verify_expected(self.case,self.old,new)

    def test_case_raw_pin_reference_corruption_rejected(self):
        new=copy.deepcopy(self.new);new['caseSha256']='0'*64
        with self.assertRaisesRegex(ValueError,'case reference'):review.verify_expected(self.case,self.old,new)

    def test_additional_prepared_request_rejected(self):
        new=copy.deepcopy(self.new);new['prepared'].append(copy.deepcopy(new['prepared'][0]))
        with self.assertRaisesRegex(ValueError,'prepared roster'):review.verify_expected(self.case,self.old,new)

    def test_source_bias_corruption_rejected(self):
        case=copy.deepcopy(self.case)
        p=self.old['prepared'][0]
        s=next(s for s in case['snapshots'] if s['identity']['groupId']==p['groupId'] and s['identity']['strategyCode']==p['target'])
        s['catalog']['value']['permittedOrderBias']['value']='Bullish'
        with self.assertRaisesRegex(ValueError,'catalog direction'):review.verify_expected(case,self.old,self.new)

    def test_unknown_rounding_policy_rejected(self):
        case=copy.deepcopy(self.case);p=self.old['prepared'][0]
        s=next(s for s in case['snapshots'] if s['identity']['groupId']==p['groupId'] and s['identity']['strategyCode']==p['target'])
        s['configuration']['value']['roundingPolicy']['value']='Nearest.v1'
        with self.assertRaisesRegex(ValueError,'rounding policy'):review.verify_expected(case,self.old,self.new)

    def test_full_pinned_matrix_review(self):
        result=review.run();self.assertEqual(500,result['MatrixOperatorTuplesUnchanged'])
        self.assertEqual(5,len(result['ChangedExpectedLeaves']))

if __name__=='__main__':unittest.main(verbosity=2)
