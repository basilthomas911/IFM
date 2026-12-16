import base64,copy,hashlib,importlib.util,unittest
from decimal import Decimal
from pathlib import Path

def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
D=Path(__file__).resolve().parents[1]
M=load('bear',D/'Verify-MorningBearProfitQualification.py')
F=load('bull_test',Path(__file__).with_name('test_morning_bull_profit_qualification.py'))

def fixture():
    r,p,l=F.fixture();r['output']['effectivesettings']={'qualificationcase':M.CASE}
    r['output']['results'].update(subscriptions={'reconciled':True},requiredprojections={'reconciled':True})
    r['output']['results']['financial']['strategytrades'][0]['policy']='ES.Daily.MorningBear.ATR10.Drawdown2000.v1'
    fills=p['broker']['observations'];fills[0].update(signedquantity=-1,price=Decimal('5992.5'),occurredatutc='2026-11-04T14:33:00.020001Z')
    fills[1].update(signedquantity=1,price=Decimal('5984.5'),occurredatutc='2026-11-04T14:34:00.020001Z')
    p['sources'].append(dict(transition=1,eventid=1,proposal=dict(intentid='open',riskcalculationinput=base64.b64encode(b'original-risk').decode())))
    e=dict(eventid=2,intentid='open',proposaleventid=1,riskcalculationinputsha256=hashlib.sha256(b'original-risk').hexdigest(),
        policy=dict(pertraderiskfraction=Decimal('.05')),requirements=dict(losscharge=2027,marginrequirement=25000),
        frozenentryevidence=dict(decision=dict(policy='ES.Daily.MorningBear.ATR10.Drawdown2000.v1',accepted=True,tradedirection=-1,
            threshold=15,entryfraction=Decimal('.5'),traildistance=40,signalns=100,
            dcindicators=dict(ema20=5999,ema50=6001,ema200=6010),
            morningbear=dict(signalindicators=dict(atr14=12,barendns=90,publishedns=95),policy=dict(minimumsignalatr=10,trailingdrawdownusd=2000)))))
    return [r,p,l,e]

class Tests(unittest.TestCase):
    def test_complete_bear_profit_passes(self):self.assertTrue(M.qualify(*fixture())['Passed'])
    def test_wrong_signal_policy_risk_source_or_funding_fails(self):
        faults=[(['frozenentryevidence','decision','morningbear','signalindicators','atr14'],9.99),
            (['frozenentryevidence','decision','morningbear','signalindicators','publishedns'],101),
            (['frozenentryevidence','decision','dcindicators','ema20'],6002),
            (['frozenentryevidence','decision','traildistance'],15),(['policy','pertraderiskfraction'],Decimal('.02')),
            (['requirements','losscharge'],1000),(['requirements','marginrequirement'],50000),
            (['riskcalculationinputsha256'],'0'*64),(['eventid'],99)]
        for path,value in faults:
            with self.subTest(path=path):
                data=fixture();node=data[3]
                for key in path[:-1]:node=node[key]
                node[path[-1]]=value
                with self.assertRaises(ValueError):M.qualify(*data)
    def test_wrong_side_cash_and_owner_reconciliation_fail(self):
        for change in ['side','cash','owner']:
            data=fixture()
            if change=='side':data[1]['broker']['observations'][0]['signedquantity']=1
            if change=='cash':data[2]['cash']=150398
            if change=='owner':data[0]['output']['results']['subscriptions']['reconciled']=False
            with self.assertRaises(ValueError):M.qualify(*data)

if __name__=='__main__':unittest.main()
