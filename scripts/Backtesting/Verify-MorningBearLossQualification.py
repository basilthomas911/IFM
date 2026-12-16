"""Morning Bear loss qualification including the original cash-drawdown source frame."""
import importlib.util
from decimal import Decimal
from pathlib import Path
s=importlib.util.spec_from_file_location('bear',Path(__file__).with_name('Verify-MorningBearProfitQualification.py'));M=importlib.util.module_from_spec(s);s.loader.exec_module(M)
CASE='MorningBearLoss.SingleActor.v1'

def qualify(report,proof,ledger,entry):
    result=M.qualify_named(report,proof,ledger,entry,CASE)
    fills=[x for x in proof['broker']['observations'] if x['kind']==2]
    opening=next(x for x in fills if x['signedquantity']==-1);closing=next(x for x in fills if x['signedquantity']==1)
    import datetime as dt
    def ns(at):
        value=dt.datetime.fromisoformat(at);return int(value.timestamp())*1_000_000_000+value.microsecond*1000
    peak=Decimal(0);trigger=None;first=ns(opening['occurredatutc']);last=ns(closing['occurredatutc'])
    for frame in proof['exitframes']:
        if not first<frame['eventns']<=last:continue
        marked=(opening['price']-frame['price'])*50-1;peak=max(peak,marked)
        M.P.require(not frame['bearextension'] or frame['beardirection']!=-1,'No earlier profitable native extension is allowed in the frozen loss branch.')
        if peak-marked>=2000:trigger=frame;break
    M.P.require(trigger is not None and trigger['price']==Decimal('6032.5') and peak==0,'Original cash-drawdown crossing with zero prior positive peak required.')
    result.update(CashDrawdownSourceVerified=True,MaximumDrawdownUsd=2000,OpeningCommissionUsd=1,PeakMarkedPnlUsd='0',TriggerPrice=str(trigger['price']))
    return result

if __name__=='__main__':M.main(qualify)
