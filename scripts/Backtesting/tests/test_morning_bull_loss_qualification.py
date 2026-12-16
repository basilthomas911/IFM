import copy,importlib.util,unittest
from decimal import Decimal
from pathlib import Path

D=Path(__file__).resolve().parents[1]
def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
M=load('loss',D/'Verify-MorningBullLossQualification.py')
F=load('profit_tests',Path(__file__).with_name('test_morning_bull_profit_qualification.py'))

def fixture():
    r,p,l=F.fixture();r['output']['effectivesettings']={'qualificationcase':M.CASE}
    f=r['output']['results']['financial'];f.update(grosspnlusd=-500,netpnlusd=-502,ledgercashusd=49498,emulatorcashusd=49498)
    r['output']['results'].update(subscriptions={'reconciled':True},requiredprojections={'reconciled':True})
    p['exitreason']='PLAN.ES_DAILY.TRAILING_STOP';p['broker']['account']['cashbalance']=l['cash']=49498
    fills=[x for x in p['broker']['observations'] if x['kind']==2]
    fills[0]['occurredatutc']='2026-11-04T14:33:00.020001Z'
    fills[1].update(price=Decimal('5992.25'),occurredatutc='2026-11-04T14:34:00.040001Z')
    return r,p,l

class Tests(unittest.TestCase):
    def test_complete_losing_trailing_stop_passes(self):
        result=M.qualify(*fixture());self.assertTrue(result['Passed']);self.assertEqual('-502.00',result['NetPnlUsd'])
    def test_loss_cannot_be_counted_as_profit(self):
        with self.assertRaises(ValueError):M.P.qualify(*fixture())
    def test_wrong_exit_scope_price_time_or_reconciliation_fails(self):
        faults=[(0,['output','effectivesettings','qualificationcase'],'MorningBullProfit.SingleActor.v1'),
            (0,['workerjoined'],False),(0,['output','results','subscriptions','reconciled'],False),
            (0,['output','results','requiredprojections','reconciled'],False),
            (1,['exitreason'],'PLAN.ES_DAILY.SESSION_FLATTEN'),(1,['exitreason'],'ENTRY.PROTECTION.LATE_FILL'),
            (1,['exitreason'],None),(1,['retired'],False),(1,['sources'],[]),(2,['cash'],50000)]
        for index,path,value in faults:
            with self.subTest(path=path,value=value):
                data=fixture();target=data[index]
                for key in path[:-1]:target=target[key]
                target[path[-1]]=value
                with self.assertRaises(ValueError):M.qualify(*data)
        for at in ['2026-11-04T14:35:00Z','2026-11-04T14:32:00Z']:
            data=fixture();data[1]['broker']['observations'][1]['occurredatutc']=at
            with self.assertRaises(ValueError):M.qualify(*data)
    def test_another_negative_outcome_does_not_replace_the_frozen_case(self):
        r,p,l=fixture();p['broker']['observations'][1]['price']=Decimal('5992.00')
        r['output']['results']['financial'].update(grosspnlusd=Decimal('-512.50'),netpnlusd=Decimal('-514.50'),ledgercashusd=Decimal('49485.50'),emulatorcashusd=Decimal('49485.50'))
        l['cash']=p['broker']['account']['cashbalance']=Decimal('49485.50')
        with self.assertRaises(ValueError):M.qualify(r,p,l)

if __name__=='__main__':unittest.main()
