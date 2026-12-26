import pathlib,importlib.util,copy,unittest
s=importlib.util.spec_from_file_location('p',pathlib.Path(__file__).with_name('Prepare-ResearchTradeComparison.py'));p=importlib.util.module_from_spec(s);s.loader.exec_module(p)
class ReasonVocabularyTests(unittest.TestCase):
 def fixture(self):return p.load(pathlib.Path(__file__).resolve().parents[2]/'.artifacts/research-parity/legacy-reason-vocabulary-v2/reason-vocabulary.json')
 def test_five_source_pinned_aliases_include_cash_highwater_only(self):
  v=self.fixture();self.assertEqual(5,len(v['Pairs']));p.validate_reason_vocabulary(v);self.assertEqual('Drawdown',v['Pairs']['PLAN.ES_DAILY.TRAILING_DRAWDOWN'])
 def test_unknown_ambiguous_wrong_budget_or_tampered_source_reject(self):
  for mode in ['unknown','ambiguous','budget','source']:
   with self.subTest(mode=mode):
    v=self.fixture()
    if mode=='unknown':v['Pairs']['UNPROVEN.EXIT']='Drawdown'
    elif mode=='ambiguous':v['Pairs']['PLAN.ES_DAILY.TRAILING_DRAWDOWN']='Stop'
    elif mode=='budget':v['CashDrawdownBinding']['OriginalBudgetCents']=100000
    else:v['CashDrawdownBinding']['Current']['sha256']='0'*64
    with self.assertRaises(ValueError):p.validate_reason_vocabulary(v)
if __name__=='__main__':unittest.main()
