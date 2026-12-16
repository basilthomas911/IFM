import copy,hashlib,importlib.util,json,struct,unittest
from decimal import Decimal
from pathlib import Path

D=Path(__file__).resolve().parents[1]
def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
M=load('afternoon',D/'Verify-AfternoonQualification.py')
F=load('bear_tests',Path(__file__).with_name('test_morning_bear_profit_qualification.py'))
B=load('fixtures',D/'Build-ControlledEsDailyFixtures.py')
R=load('reuse',D/'Verify-QualificationHistoryReuse.py')

def fixture(case):
    r,p,l,e=F.fixture();opening,closing,net,bull,profit=M.PROFILES[case];trail=10 if bull else 15
    r['output']['effectivesettings']['qualificationcase']=case;e['case']=case
    policy='ES.Daily.AfternoonBull.ExtensionFade.v1' if bull else 'ES.Daily.AfternoonBear.ExtensionShort.v1'
    financial=r['output']['results']['financial'];cash=50000+Decimal(net)
    financial.update(grosspnlusd=Decimal(net)+2,netpnlusd=Decimal(net),ledgercashusd=cash,emulatorcashusd=cash)
    financial['strategytrades'][0]['policy']=policy;p['broker']['account']['cashbalance']=l['cash']=cash
    p['exitreason']='PLAN.ES_DAILY.PRICE_TARGET' if profit else 'PLAN.ES_DAILY.TRAILING_STOP'
    fills=p['broker']['observations'];fills[0].update(price=Decimal(opening),occurredatutc='2026-11-04T18:33:00.020001Z')
    fills[1].update(price=Decimal(closing),occurredatutc='2026-11-04T18:34:00.020001Z')
    e['requirements']['losscharge']=trail*50+27;d=e['frozenentryevidence']['decision']
    d.update(policy=policy,wavedirection=1 if bull else -1,threshold=trail,traildistance=trail,
        signalordinal=480,dcordinal=420,signalns=100,dcns=90,dcprice=Decimal('6000') if bull else Decimal('5985'),
        signalprice=Decimal(opening),reason='BaselineFallbackUnqualifiedPV',pressure=dict(qualified=False))
    d['dcindicators'].update(ema20=6000 if bull else 5990,ema50=5990 if bull else 6000,ema200=5980 if bull else 6010,barendns=80,publishedns=85)
    d['signaltarget']=(d['dcprice']+d['signalprice'])/2 if bull else None
    p['exitframes']=[dict(ordinal=480,eventns=100,price=Decimal(opening),bullextension=bull,bearextension=not bull,bulldirection=1,beardirection=-1)]
    return [r,p,l,e,case]

class Tests(unittest.TestCase):
    def test_reuse_proof_rejects_copied_financial_or_history_ownership(self):
        def evidence(identity):
            return dict(manifest=dict(runid=identity),database='db-'+identity,role='role-'+identity,
                history=dict(prepared=dict(key='key',fixturesha256='fixture',featuressha256='features',expectedsessions=133),
                    importedfeaturessha256='imported',guardvaluessha256='guards',guards=[],
                    freshcompletioneventids=['completion-'+identity],freshcalibrationids=['calibration-'+identity]),
                proof=dict(grant=dict(grantid='grant-'+identity,ownergeneration='owner-'+identity),broker=dict(orders=[dict(request=dict(operationid='order-'+identity))])),
                report=dict(output=dict(effectivesettings=dict(qualificationcase=identity,policy='unchanged'))))
        a=evidence('a');b=evidence('b');self.assertTrue(R.compare(a,b)['Passed'])
        for fault in ['database','role','grantid','ownergeneration','freshcompletioneventids','freshcalibrationids','feature','order','policy']:
            with self.subTest(fault=fault):
                bad=copy.deepcopy(b)
                if fault in ['database','role']:bad[fault]=a[fault]
                if fault in ['grantid','ownergeneration']:bad['proof']['grant'][fault]=a['proof']['grant'][fault]
                if fault in ['freshcompletioneventids','freshcalibrationids']:bad['history'][fault]=a['history'][fault]
                if fault=='feature':bad['history']['prepared']['featuressha256']='changed'
                if fault=='order':bad['proof']['broker']['orders']=a['proof']['broker']['orders']
                if fault=='policy':bad['report']['output']['effectivesettings']['policy']='changed'
                with self.assertRaises(ValueError):R.compare(a,bad)
    def test_all_four_complete_cases_pass(self):
        for case in M.PROFILES:
            with self.subTest(case=case):self.assertTrue(M.qualify(*fixture(case))['Passed'])
    def test_false_native_evidence_and_financial_results_fail(self):
        for case in M.PROFILES:
            for fault in ['extension','source','risk','ema','cash','owner','exit','side','time']:
                with self.subTest(case=case,fault=fault):
                    data=fixture(case);r,p,l,e,_=data
                    if fault=='extension':p['exitframes'][0].update(bullextension=False,bearextension=False)
                    if fault=='source':e['riskcalculationinputsha256']='0'*64
                    if fault=='risk':e['requirements']['losscharge']=0
                    if fault=='ema':e['frozenentryevidence']['decision']['dcindicators']['ema20']=5990
                    if fault=='ema' and 'BearExtension' in case:e['frozenentryevidence']['decision']['dcindicators']['ema20']=6020
                    if fault=='cash':l['cash']=50000
                    if fault=='owner':r['output']['results']['requiredprojections']['reconciled']=False
                    if fault=='exit':p['exitreason']='PLAN.ES_DAILY.SESSION_FLATTEN'
                    if fault=='side':p['broker']['observations'][0]['signedquantity']=1
                    if fault=='time':p['broker']['observations'][1]['occurredatutc']='2026-11-04T18:35:00Z'
                    with self.assertRaises(ValueError):M.qualify(*data)
    def test_profit_and_loss_have_identical_prefix_through_opening_probe(self):
        import datetime as dt
        day=dt.date(2026,11,4);start=dt.datetime(2026,11,4,18,25,tzinfo=B.UTC);end=start+dt.timedelta(minutes=10)
        for strategy in ['bull-fade','bear-extension']:
            paths=[list(B.business_prices(day,start,end,'afternoon-'+strategy+'-'+outcome))for outcome in ['profit','loss']]
            prefixes=[[x for x in path if x[0]<start+dt.timedelta(minutes=9)]for path in paths]
            self.assertEqual(prefixes[0],prefixes[1]);self.assertNotEqual(paths[0],paths[1])

if __name__=='__main__':unittest.main()
