"""Freeze a Morning Bear cash-drawdown loss from the passed profit prefix. File-only."""
import argparse,datetime as dt,importlib.util,json,struct
from pathlib import Path

def load(name,file):
    s=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file));m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
L=load('refs','Prepare-MorningBullLossQualification.py');B=load('fixtures','Build-ControlledEsDailyFixtures.py')
CASE='MorningBearLoss.SingleActor.v1'

def prepare(profit_case,output):
    L.require(not output.exists(),'A new immutable case directory is required.')
    original=json.loads(profit_case.read_text(encoding='utf-8-sig'));L.verify(original['Source']);L.verify(original['Preset'])
    market=json.loads(Path(original['Source']['Path']).read_bytes());preset=json.loads(Path(original['Preset']['Path']).read_bytes())
    L.require(preset['QualificationCase']=='MorningBearProfit.SingleActor.v1' and preset.get('PreparedHistoryFixture'),'Passed prepared-history Morning Bear recipe required.')
    L.verify_dependencies(market);L.verify_dependencies(preset)
    raw,rows=L.records(market['MarketArchives'][0]['Path']);branch=B.ns(dt.datetime(2026,11,4,14,33,1,tzinfo=B.UTC));stop=branch+59*B.SCALE
    result=[]
    for row in rows:
        event=L.event_ns(row)
        if event<branch:result.append(row);continue
        at=dt.datetime.fromtimestamp(event/B.SCALE,B.UTC)
        price=5992.5+(.25 if int((event-branch)/B.SCALE)//15%2 else 0) if event<stop else 6032.5
        sequence=struct.unpack_from('<I',row,44)[0];changed=bytearray(B.mbp(at,price,sequence))
        if row[28]!=ord('T'):
            struct.pack_into('<qI',changed,16,0,0);changed[28]=ord('M');changed[29]=ord('N')
        result.append(bytes(changed))
    prefix=[r for r in rows if L.event_ns(r)<branch];preserved=[r for r in result if L.event_ns(r)<branch]
    L.require(prefix==preserved and prefix,'Original entry and actual fill probe must remain byte-identical.')
    receive=[struct.unpack_from('<Q',r,32)[0]for r in result]
    L.require(all(a<b for a,b in zip(receive,receive[1:])),'Strict original chronology required.')
    output.mkdir(parents=True);archive=output/'SYNTHETIC-morning-bear-loss.mbp-10.dbn';archive.write_bytes(raw[:128]+b''.join(result))
    market['MarketArchives'][0].update(L.reference(archive));source=output/'source.json';source.write_text(json.dumps(market,indent=2)+'\n')
    preset['QualificationCase']=CASE;settings=output/'preset.json';settings.write_text(json.dumps(preset,indent=2)+'\n')
    sr,pr=L.reference(source),L.reference(settings)
    inputs=[dict(Choice=dict(Name='SYNTHETIC Morning Bear drawdown loss — full single actor',SourceManifestSha256=sr['Sha256'],StrategyPresetSha256=pr['Sha256'],FirstDate=market['ValueDate'],LastDate=market['ValueDate']),SourceManifestPath=sr['Path'],StrategyPresetPath=pr['Path'])]
    (output/'inputs.json').write_text(json.dumps(inputs,indent=2)+'\n')
    import hashlib
    receipt=dict(Version=1,QualificationCase=CASE,EvidenceKind='SyntheticControlled',Source=sr,Preset=pr,Inputs=L.reference(output/'inputs.json'),
        OriginalProfitCase=L.reference(profit_case),PreparedHistoryFixture=preset['PreparedHistoryFixture'],InitialCapitalUsd=50000,
        StartDate=market['ValueDate'],EndDateInclusive=market['ValueDate'],StrategyRulesChanged=False,EconomicSettingsChanged=False,WarmupChanged=False,
        OrdersCreated=False,DatabaseWrites=False,Branch=dict(BranchUtc='2026-11-04T14:33:01Z',PrefixByteIdentical=True,PrefixRows=len(prefix),PrefixSha256=hashlib.sha256(b''.join(prefix)).hexdigest()),
        Expected=dict(OpeningPrice='5992.5',ClosingPrice='6032.5',GrossPnlUsd='-2000',CommissionsUsd='2',NetPnlUsd='-2002',FinalCashUsd='47998',ExitReason='PLAN.ES_DAILY.TRAILING_DRAWDOWN'))
    (output/'prepared-case.json').write_text(json.dumps(receipt,indent=2)+'\n');return receipt

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--profit-case',required=True,type=Path);p.add_argument('--output',required=True,type=Path)
    a=p.parse_args();print(json.dumps(prepare(a.profit_case,a.output),indent=2))
