"""Controlled verifier-input regressions only. Starts no IFM owner, broker, database or lifecycle."""
import copy
import importlib.util
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('oracle',Path(__file__).with_name('Verify-AuthoredHarnessLifecycle.py'))
oracle=importlib.util.module_from_spec(spec);spec.loader.exec_module(oracle)

class OracleInputTests(unittest.TestCase):
    def setUp(self):
        self.case=dict(id='Any display label',funding=dict(initialcapitalusd=50000),lifecycle=dict(strategypolicy='Authored.policy',exitreason='Authored.exit',signedquantity=1,pnlsign='Profit'),workflowassignments=[dict(portfolioid=101,fundid=701)])
        self.intent=dict(strategypolicy='Authored.policy',exitreason='Authored.exit',openingquantity=1,closingquantity=-1,pointvalueusd=50,commissionpercontractsideusd=1,contract='ES20261218',accountalias='Owned')
        orders=[dict(filled=True,cancelled=False,filledunits=1,request=dict(isclosing=closing,operationid=operation)) for closing,operation in [(False,'open'),(True,'close')]]
        self.ledger=dict(accountalias='Owned',cash=50048,orders=copy.deepcopy(orders),positions=[])
        self.proof=dict(retired=True,exitreason='Authored.exit',session=dict(scopeid='scope'),grant=dict(portfolioid=101,fundid=701,exactcontract='ES20261218',accountalias='Owned',committedeventid=1),
            broker=dict(ownerepoch=1,accountalias='Owned',account=dict(complete=True,positions=[],cashbalance=50048),orders=orders,
                observations=[dict(kind=2,signedquantity=1,price=6000,occurredatutc='2026-11-04T14:30:00Z'),dict(kind=2,signedquantity=-1,price=6001,occurredatutc='2026-11-04T14:31:00Z'),dict(kind=3,commission=1),dict(kind=3,commission=1)]),
            sources=[dict(transition=2,eventid=2,intentid='open'),dict(transition=2,eventid=3,intentid='close')])
        financial=dict(reconciled=True,establishedtrades=1,closedtrades=1,openpositions=0,heldcapacityrows=0,workingcapacityrows=0,positioncapacityrows=0,strategytrades=[dict(policy='Authored.policy')],grosspnlusd=50,commissionsusd=2,netpnlusd=48,ledgercashusd=50048,emulatorcashusd=50048)
        self.report=dict(result='Passed',workerjoined=True,evidencekind='SyntheticControlled',liveorders=False,paiddata=False,accepted=dict(runid='scope'),output=dict(results=dict(financial=financial)))
        self.recovery=dict(runid='scope',accountalias='Owned',originalworkerjoined=True,recoveryworkerjoined=True,originalprocessid=100,recoveryprocessid=200,duplicatefinancialposts=0,recoveredorders=copy.deepcopy(orders),recoveredledger=copy.deepcopy(self.ledger),recoveredaccount=copy.deepcopy(self.proof['broker']['account']))
    def test_policy_and_outcome_come_from_data_not_display_label(self):
        self.assertTrue(oracle.qualify(self.case,self.intent,self.report,self.proof,self.ledger)['Passed'])
        self.case['id']='Completely different name'
        self.assertTrue(oracle.qualify(self.case,self.intent,self.report,self.proof,self.ledger)['Passed'])
    def test_wrong_pnl_sign_is_rejected(self):
        self.case['lifecycle']['pnlsign']='Loss'
        with self.assertRaises(ValueError):oracle.qualify(self.case,self.intent,self.report,self.proof,self.ledger)
    def test_financial_fee_mismatch_is_rejected(self):
        self.report['output']['results']['financial']['commissionsusd']=1
        with self.assertRaises(ValueError):oracle.qualify(self.case,self.intent,self.report,self.proof,self.ledger)
    def test_separate_joined_recovery_input_passes(self):
        oracle.qualify_recovery(self.report,self.proof,self.ledger,self.recovery)
    def test_same_process_recovery_cannot_pass(self):
        self.recovery['recoveryprocessid']=100
        with self.assertRaises(ValueError):oracle.qualify_recovery(self.report,self.proof,self.ledger,self.recovery)
    def test_duplicate_posting_during_recovery_is_rejected(self):
        self.recovery['duplicatefinancialposts']=1
        with self.assertRaises(ValueError):oracle.qualify_recovery(self.report,self.proof,self.ledger,self.recovery)
    def test_recovered_cash_mismatch_is_rejected(self):
        self.recovery['recoveredledger']['cash']+=1
        with self.assertRaises(ValueError):oracle.qualify_recovery(self.report,self.proof,self.ledger,self.recovery)

if __name__=='__main__':unittest.main()
