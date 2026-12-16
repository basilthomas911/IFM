"""Read-only Morning Bear profitable lifecycle and actual accepted entry qualification."""
import argparse
import base64
import datetime as dt
import hashlib
import importlib.util
import json
from decimal import Decimal
from pathlib import Path

def load(name,file):
    s=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file))
    m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
P=load('profit','Verify-MorningBullProfitQualification.py')
H=load('history','Verify-MorningBullHistoryReuse.py')
CASE='MorningBearProfit.SingleActor.v1'

def qualify(report,proof,ledger,entry):
    return qualify_named(report,proof,ledger,entry,CASE)

def qualify_named(report,proof,ledger,entry,case):
    settings=report['output']['effectivesettings']
    P.require(case in [CASE,'MorningBearLoss.SingleActor.v1'] and settings['qualificationcase']==case,'Exact Morning Bear case required.')
    loss=case=='MorningBearLoss.SingleActor.v1'
    result=P.qualify_case(report,proof,ledger,case)
    P.require(Decimal(result['OpeningPrice'])==Decimal('5992.5') and Decimal(result['ClosingPrice'])==Decimal('6032.5' if loss else '5984.5')
        and Decimal(result['NetPnlUsd'])==(-2002 if loss else 398) and Decimal(result['FinalCashUsd'])==(47998 if loss else 50398),'Frozen Morning Bear prices/economics differ.')
    for name in ['subscriptions','requiredprojections']:
        P.require(report['output']['results'][name]['reconciled'] is True,'Owner reconciliation incomplete: '+name)
    opening_order=next(x for x in proof['broker']['orders'] if not x['request']['isclosing'])
    source=next(x for x in proof['sources'] if x['transition']==2 and x['intentid']==opening_order['request']['operationid'])
    P.require(entry['eventid']==source['eventid'] and entry['intentid']==source['intentid'],'Original entry source differs.')
    reserved=next(x for x in proof['sources'] if x['transition']==1 and x.get('proposal') and x['proposal']['intentid']==source['intentid'])
    P.require(entry['proposaleventid']==reserved['eventid']<source['eventid'],'Original reserved/accepted ordering differs.')
    encoded=base64.b64decode(reserved['proposal']['riskcalculationinput'],validate=True)
    P.require(hashlib.sha256(encoded).hexdigest()==entry['riskcalculationinputsha256'],'Actual risk input hash differs.')
    decision=entry['frozenentryevidence']['decision'];dc=decision['dcindicators'];bear=decision['morningbear'];signal=bear['signalindicators']
    P.require(decision['policy']=='ES.Daily.MorningBear.ATR10.Drawdown2000.v1' and decision['accepted']
        and decision['tradedirection']==-1 and decision['threshold']==15 and decision['entryfraction']==Decimal('.5')
        and decision['traildistance']==40,'Frozen researched entry geometry differs.')
    P.require(dc['ema20']<dc['ema50']<dc['ema200'] and signal['atr14']>=10
        and signal['barendns']<=decision['signalns'] and signal['publishedns']<=decision['signalns'],
        'Causal signal ATR and bearish DC EMA stack required.')
    P.require(bear['policy']['minimumsignalatr']==10 and bear['policy']['trailingdrawdownusd']==2000,'Researched policy changed.')
    P.require(entry['policy']['pertraderiskfraction']==Decimal('.05') and entry['requirements']['losscharge']==2027
        and entry['requirements']['marginrequirement']==25000,'Revised risk/funding admission differs.')
    fills=[x for x in proof['broker']['observations'] if x['kind']==2]
    for side,minute in [(-1,33),(1,34)]:
        at=dt.datetime.fromisoformat(next(x for x in fills if x['signedquantity']==side)['occurredatutc'])
        start=dt.datetime(2026,11,4,14,minute,tzinfo=dt.timezone.utc)
        P.require(start<=at<start+dt.timedelta(seconds=2),'Fill must occur during the declared replay, before EOF.')
    result.update(ActualEntryAtr14=str(signal['atr14']),BearishDcEmaStack=True,OriginalRiskInputVerified=True,
        InitialCapitalUsd=50000,MarginPerContractUsd=25000,CapitalPerContractUsd=50000,PerTradeRiskFraction='0.05',PlannedLossChargeUsd=2027)
    return result

def main(qualifier=qualify):
    a=argparse.ArgumentParser(description=__doc__);a.add_argument('--report',required=True,type=Path)
    a.add_argument('--originals',required=True,type=Path);a.add_argument('--output',required=True,type=Path);args=a.parse_args()
    manifest=P.read(args.originals/'original-artifacts-proof.json')
    P.require(manifest['allcopiesbyteidentical'] and manifest['originaldriverresult']=='Passed','Complete successful originals required.')
    original=lambda name:H.read_original(args.originals,manifest,name)
    driver=next(x for x in manifest['files'] if Path(x['copy']).name=='standard-driver-report.json')
    P.require(hashlib.sha256(args.report.read_bytes()).hexdigest()==driver['sha256'],'Report differs from collected original.')
    result=qualifier(P.read(args.report),original('single-actor-original-evidence.json'),original('emulator-ledger.json'),original('morning-bear-entry-original.json'))
    P.require(result['RunId']==manifest['runid'],'Run scope differs.')
    args.output.write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result))

if __name__=='__main__':main()
