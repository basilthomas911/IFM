"""Qualify afternoon profit/loss from hash-checked original single-actor evidence. Read-only."""
import argparse,base64,datetime as dt,hashlib,importlib.util,json
from decimal import Decimal
from pathlib import Path

def load(name,file):
    s=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file));m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
P=load('common','Verify-MorningBullProfitQualification.py');H=load('history','Verify-MorningBullHistoryReuse.py')
V=load('pressure','Verify-QualifiedPressure.py')
PROFILES={
 'AfternoonBullFadeProfit.SingleActor.v1':('6010.25','6005','260.5',True,True),
 'AfternoonBullFadeLoss.SingleActor.v1':('6010.25','6020.25','-502',True,False),
 'AfternoonBearExtensionProfit.SingleActor.v1':('5969.75','5962.25','373',False,True),
 'AfternoonBearExtensionLoss.SingleActor.v1':('5969.75','5984.75','-752',False,False)}

def qualify(report,proof,ledger,entry,case):
    qualified=case.endswith('.v2');profile=case[:-1]+'1' if qualified else case
    P.require(profile in PROFILES and report['output']['effectivesettings']['qualificationcase']==case==entry['case'],'Exact afternoon case required.')
    opening_price,closing_price,net,bull,profit=PROFILES[profile]
    result=P.qualify_case(report,proof,ledger,case)
    P.require(Decimal(result['OpeningPrice'])==Decimal(opening_price) and Decimal(result['ClosingPrice'])==Decimal(closing_price)
        and Decimal(result['NetPnlUsd'])==Decimal(net),'Frozen afternoon economics differ.')
    for owner in ['subscriptions','requiredprojections']:
        P.require(report['output']['results'][owner]['reconciled'] is True,'Reconciliation incomplete: '+owner)
    order=next(x for x in proof['broker']['orders'] if not x['request']['isclosing'])
    accepted=next(x for x in proof['sources'] if x['transition']==2 and x['intentid']==order['request']['operationid'])
    reserved=next(x for x in proof['sources'] if x['transition']==1 and x.get('proposal') and x['proposal']['intentid']==accepted['intentid'])
    P.require(entry['eventid']==accepted['eventid'] and entry['intentid']==accepted['intentid']
        and entry['proposaleventid']==reserved['eventid']<accepted['eventid'],'Original reserved/accepted source binding differs.')
    raw=base64.b64decode(reserved['proposal']['riskcalculationinput'],validate=True)
    P.require(hashlib.sha256(raw).hexdigest()==entry['riskcalculationinputsha256'],'Original risk input differs.')
    d=entry['frozenentryevidence']['decision'];ema=d['dcindicators'];trail=10 if bull else 15
    P.require(d['policy']==report['output']['results']['financial']['strategytrades'][0]['policy'] and d['accepted']
        and d['tradedirection']==-1 and d['wavedirection']==(1 if bull else -1) and d['threshold']==trail
        and d['traildistance']==trail and d['signalordinal']>d['dcordinal'] and d['signalns']>d['dcns'], 'Researched afternoon geometry differs.')
    P.require(ema['barendns']<=d['dcns'] and ema['publishedns']<=d['dcns'],'DC indicators must be causal.')
    if bull:
        P.require(ema['ema20']>ema['ema50']>ema['ema200'] and d['signaltarget']==(d['dcprice']+d['signalprice'])/2,'Bull fade EMA/target differs.')
    else:
        P.require(ema['ema20']<ema['ema50']<ema['ema200'] and d['signaltarget'] is None,'Bear extension EMA/target differs.')
    signal=next(x for x in proof['exitframes'] if x['ordinal']==d['signalordinal'])
    P.require(signal['eventns']==d['signalns'] and signal['price']==d['signalprice']
        and signal['bullextension' if bull else 'bearextension'] is True
        and signal['bulldirection' if bull else 'beardirection']==(1 if bull else -1),'Actual native extension at entry required.')
    P.require(entry['policy']['pertraderiskfraction']==Decimal('.05') and entry['requirements']['losscharge']==trail*50+27
        and entry['requirements']['marginrequirement']==25000,'Explicit funding/risk admission differs.')
    fills=[x for x in proof['broker']['observations'] if x['kind']==2]
    for side,minute in [(-1,33),(1,34)]:
        at=dt.datetime.fromisoformat(next(x for x in fills if x['signedquantity']==side)['occurredatutc'])
        start=dt.datetime(2026,11,4,18,minute,tzinfo=dt.timezone.utc)
        P.require(start<=at<start+dt.timedelta(seconds=2),'Actual fill must occur in the declared afternoon replay before EOF.')
    result.update(InitialCapitalUsd=50000,CapitalPerContractUsd=50000,MarginPerContractUsd=25000,PerTradeRiskFraction='0.05',
        OriginalRiskInputVerified=True,NativeEntryExtensionVerified=True,CausalDcEmaVerified=True,
        TrailDistance=trail,PlannedLossChargeUsd=trail*50+27,PressureDecisionReason=d['reason'],PressureQualified=d['pressure']['qualified'])
    if qualified:result.update(V.verify(d,proof['exitframes']))
    return result

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['report','originals','output']:p.add_argument('--'+name,required=True,type=Path)
    p.add_argument('--case',required=True,choices=[*PROFILES,*[name.replace('.v1','.v2')for name in PROFILES]]);a=p.parse_args()
    manifest=P.read(a.originals/'original-artifacts-proof.json')
    P.require(manifest['allcopiesbyteidentical'] and manifest['originaldriverresult']=='Passed','Successful complete original collection required.')
    original=lambda name:H.read_original(a.originals,manifest,name)
    driver=next(x for x in manifest['files'] if Path(x['copy']).name=='standard-driver-report.json')
    P.require(hashlib.sha256(a.report.read_bytes()).hexdigest()==driver['sha256'],'Driver report differs from original.')
    result=qualify(P.read(a.report),original('single-actor-original-evidence.json'),original('emulator-ledger.json'),original('afternoon-entry-original.json'),a.case)
    if a.case.endswith('.v2'):
        fixture=a.originals/'immutable/prepared-history-fixture.json'
        copied=next(x for x in manifest['files']if Path(x['copy']).resolve()==fixture.resolve())
        P.require(hashlib.sha256(fixture.read_bytes()).hexdigest()==copied['sha256'],'Collected original prepared history changed.')
        result.update(V.verify_history_context(original('afternoon-entry-original.json')['frozenentryevidence']['decision'],P.read(fixture)))
    P.require(result['RunId']==manifest['runid'],'Collected run differs.')
    a.output.write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8');print(json.dumps(result))

if __name__=='__main__':main()
