"""Read-only Morning Bull losing trailing-stop lifecycle qualification, using collected original evidence."""
import datetime as dt
import importlib.util
from decimal import Decimal
from pathlib import Path

spec=importlib.util.spec_from_file_location('profit',Path(__file__).with_name('Verify-MorningBullProfitQualification.py'))
P=importlib.util.module_from_spec(spec);spec.loader.exec_module(P)
CASE='MorningBullLoss.SingleActor.v1'

def qualify(report,proof,ledger):
    P.require(report['output']['effectivesettings']['qualificationcase']==CASE,'Loss preset identity required.')
    result=P.qualify_case(report,proof,ledger,CASE)
    P.require(Decimal(result['OpeningPrice'])==Decimal('6002.25') and Decimal(result['ClosingPrice'])==Decimal('5992.25'),
        'Frozen loss-case fill prices differ.')
    P.require(Decimal(result['GrossPnlUsd'])==-500 and Decimal(result['NetPnlUsd'])==-502 and Decimal(result['FinalCashUsd'])==49498,
        'Expected 500-dollar gross loss plus two dollars of fees required.')
    for name in ['subscriptions','requiredprojections']:
        P.require(report['output']['results'][name]['reconciled'] is True,'Every owner must reconcile: '+name)
    fills=[x for x in proof['broker']['observations'] if x['kind']==2]
    opening=dt.datetime.fromisoformat(next(x for x in fills if x['signedquantity']==1)['occurredatutc'])
    closing=dt.datetime.fromisoformat(next(x for x in fills if x['signedquantity']==-1)['occurredatutc'])
    utc=dt.timezone.utc
    P.require(dt.datetime(2026,11,4,14,33,tzinfo=utc)<=opening<dt.datetime(2026,11,4,14,33,1,tzinfo=utc),
        'Opening must precede the synthetic loss branch.')
    P.require(dt.datetime(2026,11,4,14,34,tzinfo=utc)<=closing<dt.datetime(2026,11,4,14,34,2,tzinfo=utc),
        'Trailing-stop fill must occur during replay, before EOF.')
    return result

if __name__=='__main__':P.main(qualify)
