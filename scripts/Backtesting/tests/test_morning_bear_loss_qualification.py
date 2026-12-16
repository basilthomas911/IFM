import datetime as dt,importlib.util,unittest
from decimal import Decimal
from pathlib import Path
D=Path(__file__).resolve().parents[1]
def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
M=load('loss',D/'Verify-MorningBearLossQualification.py')
F=load('profit_tests',Path(__file__).with_name('test_morning_bear_profit_qualification.py'))

def fixture():
    r,p,l,e=F.fixture();r['output']['effectivesettings']['qualificationcase']=M.CASE
    financial=r['output']['results']['financial'];financial.update(grosspnlusd=-2000,netpnlusd=-2002,ledgercashusd=47998,emulatorcashusd=47998)
    p['exitreason']='PLAN.ES_DAILY.TRAILING_DRAWDOWN';p['broker']['account']['cashbalance']=l['cash']=47998
    p['broker']['observations'][1]['price']=Decimal('6032.5')
    def ns(minute,second):return int(dt.datetime(2026,11,4,14,minute,second,tzinfo=dt.timezone.utc).timestamp())*1_000_000_000
    p['exitframes']=[dict(eventns=ns(33,1),price=Decimal('5992.75'),bearextension=False,beardirection=-1),
        dict(eventns=ns(34,0),price=Decimal('6032.5'),bearextension=False,beardirection=1)]
    return r,p,l,e

class Tests(unittest.TestCase):
    def test_complete_actual_drawdown_loss_passes(self):
        result=M.qualify(*fixture());self.assertTrue(result['Passed']);self.assertTrue(result['CashDrawdownSourceVerified'])
        self.assertEqual('-2002.0',result['NetPnlUsd'])
    def test_missing_crossing_prior_profit_or_native_extension_cannot_replace_frozen_loss(self):
        for fault in ['missing','prior-profit','extension','wrong-exit','cash','crossing']:
            with self.subTest(fault=fault):
                r,p,l,e=fixture()
                if fault=='missing':p['exitframes']=[]
                if fault=='prior-profit':p['exitframes'][0]['price']=Decimal('5991.5')
                if fault=='extension':p['exitframes'][0]['bearextension']=True
                if fault=='wrong-exit':p['exitreason']='PLAN.ES_DAILY.TRAILING_STOP'
                if fault=='cash':l['cash']=48000
                if fault=='crossing':p['exitframes'][-1]['price']=Decimal('6032.25')
                with self.assertRaises(ValueError):M.qualify(r,p,l,e)

if __name__=='__main__':unittest.main()
