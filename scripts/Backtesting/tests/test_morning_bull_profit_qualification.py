import copy
import importlib.util
from decimal import Decimal
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('morning',Path(__file__).resolve().parents[1]/'Verify-MorningBullProfitQualification.py')
M=importlib.util.module_from_spec(spec);spec.loader.exec_module(M)

def fixture():
    financial=dict(reconciled=True,establishedtrades=1,closedtrades=1,openpositions=0,heldcapacityrows=0,
                   workingcapacityrows=0,positioncapacityrows=0,strategytrades=[dict(policy=M.POLICY)],
                   grosspnlusd=400,commissionsusd=2,netpnlusd=398,ledgercashusd=50398,emulatorcashusd=50398)
    report=dict(result='Passed',workerjoined=True,evidencekind='SyntheticControlled',liveorders=False,paiddata=False,
                accepted=dict(runid='run'),output=dict(results=dict(financial=financial)))
    account='IFM-BACKTEST-ESDAILY-QUALIFICATION'
    orders=[dict(filled=True,cancelled=False,filledunits=1,request=dict(isclosing=close,operationid=name)) for close,name in [(False,'open'),(True,'close')]]
    fills=[dict(kind=2,signedquantity=q,price=Decimal(price),occurredatutc=at) for q,price,at in [(1,'6002.25','09:33'),(-1,'6010.25','09:34')]]
    proof=dict(retired=True,exitreason=M.EXIT,grant=dict(portfolioid=101,fundid=701,exactcontract='ES20261218',committedeventid=1,accountalias=account),
               session=dict(scopeid='run'),broker=dict(ownerepoch=1,accountalias=account,account=dict(complete=True,positions=[],cashbalance=50398),
               orders=orders,observations=fills+[dict(kind=3,commission=1),dict(kind=3,commission=1)]),
               sources=[dict(transition=2,eventid=i,intentid=name) for i,name in [(2,'open'),(3,'close')]])
    ledger=dict(accountalias=account,orders=copy.deepcopy(orders),positions=[],cash=50398)
    return [report,proof,ledger]

class Tests(unittest.TestCase):
    def test_normal_profitable_round_trip(self):
        result=M.qualify(*fixture());self.assertTrue(result['Passed']);self.assertEqual('398.00',result['NetPnlUsd'])

    def test_protection_flatten_and_missing_exit_cannot_pass_as_happy_profit(self):
        for reason in ['ENTRY.PROTECTION.LATE_FILL','PLAN.ES_DAILY.SESSION_FLATTEN',None]:
            with self.subTest(reason=reason):
                data=fixture();data[1]['exitreason']=reason
                with self.assertRaises(ValueError):M.qualify(*data)

    def test_incomplete_or_foreign_originals_cannot_pass(self):
        faults=[(0,['result'],'Failed'),(0,['workerjoined'],False),(0,['liveorders'],True),
                (0,['output','results','financial','netpnlusd'],-1),
                (0,['output','results','financial','heldcapacityrows'],1),
                (0,['output','results','financial','strategytrades'],[dict(policy='other')]),
                (1,['retired'],False),(1,['session','scopeid'],'foreign'),
                (1,['broker','account','complete'],False),(1,['broker','orders'],[]),
                (1,['sources'],[]),(2,['cash'],50397),(2,['positions'],[dict(contract='ES')])]
        for index,path,value in faults:
            with self.subTest(path=path):
                data=fixture();node=data[index]
                for key in path[:-1]:node=node[key]
                node[path[-1]]=value
                with self.assertRaises(ValueError):M.qualify(*data)

if __name__=='__main__':unittest.main()
