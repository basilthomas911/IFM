"""Freeze a controlled Morning Bull trailing-stop loss from the passed profit prefix. File-only, no orders or database calls."""
import argparse
import copy
import datetime as dt
import hashlib
import json
import struct
from pathlib import Path

CASE='MorningBullLoss.SingleActor.v1'
UTC=dt.timezone.utc
BRANCH=dt.datetime(2026,11,4,14,33,1,tzinfo=UTC)
STOP=dt.datetime(2026,11,4,14,34,tzinfo=UTC)

def require(value,message):
    if not value:raise ValueError(message)

def reference(path):
    path=Path(path).resolve()
    with path.open('rb') as f:sha=hashlib.file_digest(f,'sha256').hexdigest()
    return dict(Path=str(path),Bytes=path.stat().st_size,Sha256=sha)

def verify(item):
    actual=reference(item['Path'])
    require(all(actual[k]==item[k] for k in ['Bytes','Sha256']),'Frozen dependency changed: '+str(item['Path']))

def verify_dependencies(value):
    if isinstance(value,list):
        for item in value:verify_dependencies(item)
    if not isinstance(value,dict):return
    if all(k in value for k in ['Path','Bytes','Sha256']):verify(value)
    if all(k in value for k in ['PreparedPath','PreparedLength','PreparedSha256']):
        verify(dict(Path=value['PreparedPath'],Bytes=value['PreparedLength'],Sha256=value['PreparedSha256']))
    for child in value.values():verify_dependencies(child)

def records(path):
    data=Path(path).read_bytes()
    require(data[:4]==b'DBN\x03' and len(data)>=128 and (len(data)-128)%368==0,'DBN v3 MBP-10 archive required.')
    return data,[data[i:i+368] for i in range(128,len(data),368)]

def event_ns(row):return struct.unpack_from('<Q',row,8)[0]

def check_branch(profit_path,loss_path):
    _,profit=records(profit_path);data,loss=records(loss_path)
    cut=int(BRANCH.timestamp())*1_000_000_000
    before=[r for r in profit if event_ns(r)<cut]
    preserved=[r for r in loss if event_ns(r)<cut]
    require(before and before==preserved,'Loss branch must preserve every original byte through the opening fill.')
    receive=[struct.unpack_from('<Q',r,32)[0] for r in loss]
    require(all(a<b for a,b in zip(receive,receive[1:])),'Strict original receive chronology required.')
    stop_ns=int(STOP.timestamp())*1_000_000_000
    trades=[r for r in loss if event_ns(r)>=cut and r[28]==ord('T')]
    require(trades and all(struct.unpack_from('<q',r,16)[0]<=6_002_500_000_000 for r in trades),
        'Post-entry loss branch must not reach the profit target.')
    require(any(event_ns(r)==stop_ns and struct.unpack_from('<q',r,16)[0]==5_992_250_000_000 for r in trades),
        'Frozen 5992.25 stop-test trade required at 09:34 Eastern.')
    return data,dict(BranchUtc=BRANCH.isoformat(),PreservedPrefixRows=len(before),
        PreservedPrefixSha256=hashlib.sha256(b''.join(before)).hexdigest(),PrefixByteIdentical=True)

def prepare(profit_case,loss_dataset,output):
    require(not output.exists(),'New immutable case directory required.')
    original=json.loads(Path(profit_case).read_text(encoding='utf-8-sig'))
    verify(original['Source']);verify(original['Preset'])
    market=json.loads(Path(original['Source']['Path']).read_bytes())
    preset=json.loads(Path(original['Preset']['Path']).read_bytes())
    loss=json.loads(Path(loss_dataset).read_bytes())
    require(preset.get('QualificationCase')=='MorningBullProfit.SingleActor.v1' and preset.get('PreparedHistoryFixture'),
        'Passed profit recipe with pinned prepared history required.')
    require(market['ValueDate']==loss['ValueDate']=='2026-11-04' and market['Contract']==loss['Contract']=='ES20261218',
        'Exact Morning Bull date and contract required.')
    require(len(market['MarketArchives'])==len(loss['MarketArchives'])==1,'One explicit controlled archive required.')
    verify_dependencies(market);verify_dependencies(preset);verify(loss['MarketArchives'][0])
    raw,branch=check_branch(market['MarketArchives'][0]['Path'],loss['MarketArchives'][0]['Path'])
    end=dt.datetime.fromisoformat(loss['BusinessExclusiveEndUtc'])
    require(STOP<end<=STOP+dt.timedelta(minutes=4),'Post-stop replay interval required.')
    fixture=json.loads(Path(preset['PreparedHistoryFixture']['Path']).read_bytes())
    require(fixture['ValueDate']==market['ValueDate'] and fixture['HistoricalManifestSha256']==preset['HistoricalManifest']['Sha256'],
        'Prepared history does not match the case.')
    output.mkdir(parents=True)
    archive=output/'SYNTHETIC-morning-bull-loss.mbp-10.dbn';archive.write_bytes(raw)
    derived=copy.deepcopy(market)
    derived['MarketArchives']=[{**loss['MarketArchives'][0],**reference(archive)}]
    derived['BusinessExclusiveEndUtc']=loss['BusinessExclusiveEndUtc']
    source=output/'SYNTHETIC-morning-bull-loss-source.json';source.write_text(json.dumps(derived,indent=2)+'\n')
    preset['QualificationCase']=CASE
    settings=output/'single-actor-morning-bull-loss-preset.json';settings.write_text(json.dumps(preset,indent=2)+'\n')
    sr,pr=reference(source),reference(settings)
    inputs=[dict(Choice=dict(Name='SYNTHETIC Morning Bull loss — native trailing stop, single actor',
        SourceManifestSha256=sr['Sha256'],StrategyPresetSha256=pr['Sha256'],FirstDate=market['ValueDate'],LastDate=market['ValueDate']),
        SourceManifestPath=sr['Path'],StrategyPresetPath=pr['Path'])]
    (output/'inputs.json').write_text(json.dumps(inputs,indent=2)+'\n')
    receipt=dict(Version=1,QualificationCase=CASE,EvidenceKind='SyntheticControlled',Source=sr,Preset=pr,
        Inputs=reference(output/'inputs.json'),OriginalProfitCase=reference(profit_case),OriginalStopDataset=reference(loss_dataset),
        OriginalStopArchive=loss['MarketArchives'][0],PreparedHistoryFixture=preset['PreparedHistoryFixture'],
        StartDate=market['ValueDate'],EndDateInclusive=market['ValueDate'],EconomicSettingsChanged=False,StrategyRulesChanged=False,
        WarmupChanged=False,OrdersCreated=False,DatabaseWrites=False,Branch=branch,
        Expected=dict(OpeningPrice='6002.25',ClosingPrice='5992.25',GrossPnlUsd='-500.00',CommissionsUsd='2.00',
            NetPnlUsd='-502.00',FinalCashUsd='49498.00',ExitReason='PLAN.ES_DAILY.TRAILING_STOP'))
    (output/'prepared-case.json').write_text(json.dumps(receipt,indent=2)+'\n');return receipt

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--profit-case',type=Path,required=True)
    p.add_argument('--loss-dataset',type=Path,required=True);p.add_argument('--output',type=Path,required=True)
    a=p.parse_args();print(json.dumps(prepare(a.profit_case,a.loss_dataset,a.output),indent=2))
