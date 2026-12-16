"""Author one labelled synthetic Morning Bear profit case; file-only, with reused history."""
import argparse
import datetime as dt
import importlib.util
import json
import struct
from pathlib import Path

def module(name,file):
    spec=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file))
    result=importlib.util.module_from_spec(spec);spec.loader.exec_module(result);return result
B=module('fixtures','Build-ControlledEsDailyFixtures.py')
L=module('loss_prepare','Prepare-MorningBullLossQualification.py')
CASE='MorningBearProfit.SingleActor.v1'

def prepare(base_case,output):
    L.require(not output.exists(),'New immutable case directory required.')
    original=json.loads(base_case.read_text(encoding='utf-8-sig'))
    L.verify(original['Source']);L.verify(original['Preset'])
    base=json.loads(Path(original['Source']['Path']).read_bytes())
    preset=json.loads(Path(original['Preset']['Path']).read_bytes())
    L.require(preset.get('PreparedHistoryFixture') and preset['IntradayFuturesMarginPerContractUsd']==25000,
        'Pinned prepared history and 25000-dollar broker margin required.')
    L.verify_dependencies(base);L.verify_dependencies(preset)
    output.mkdir(parents=True)
    generated=B.author(base,output,'morning-bear')
    source=json.loads(Path(generated['Dataset']['Path']).read_bytes())
    raw,rows=L.records(source['MarketArchives'][0]['Path'])
    # Explicit quote-only executable probes, separate from the triggering trade.
    probes={B.ns(dt.datetime(2026,11,4,14,33,tzinfo=B.UTC)):1,
            B.ns(dt.datetime(2026,11,4,14,34,tzinfo=B.UTC)):0}
    result=[]
    for row in rows:
        result.append(row)
        if L.event_ns(row) in probes:
            probe=bytearray(row);event=L.event_ns(row)+20_000_000
            struct.pack_into('<Q',probe,8,event);struct.pack_into('<Q',probe,32,event+1000)
            struct.pack_into('<qI',probe,16,0,0);probe[28]=ord('M');probe[29]=ord('N')
            shift=probes[L.event_ns(row)]*B.TICK
            for level in range(10):
                offset=48+level*32;bid,ask=struct.unpack_from('<qq',probe,offset)
                struct.pack_into('<qq',probe,offset,bid+shift,ask+shift)
            result.append(bytes(probe))
    for sequence,row in enumerate(result,1):
        row=bytearray(row);struct.pack_into('<I',row,44,sequence);result[sequence-1]=bytes(row)
    archive=output/'SYNTHETIC-morning-bear-profit.mbp-10.dbn'
    archive.write_bytes(raw[:128]+b''.join(result))
    source['MarketArchives'][0].update(L.reference(archive))
    source_path=output/'SYNTHETIC-morning-bear-profit-source.json'
    source_path.write_text(json.dumps(source,indent=2)+'\n',encoding='utf-8')
    preset['QualificationCase']=CASE
    # User-authorized rule: $25k margin x2 capital per contract, one contract only.
    # 5% of $50k = $2500, above the unchanged $2027 stop/fees/execution charge.
    preset['StopRiskPolicy']['PerTradeRiskFraction']=0.05
    preset['FinancialRecipe']['Limits']['MaximumRiskPerTradeUsd']=2500
    # Match FinancialCanonicalHash: compact JSON with recursively sorted properties.
    import hashlib
    preset['FinancialRecipeSha256']=hashlib.sha256(json.dumps(preset['FinancialRecipe'],sort_keys=True,separators=(',',':'),ensure_ascii=True).encode()).hexdigest().upper()
    preset_path=output/'single-actor-morning-bear-profit-preset.json'
    preset_path.write_text(json.dumps(preset,indent=2)+'\n',encoding='utf-8')
    sr,pr=L.reference(source_path),L.reference(preset_path)
    inputs=[dict(Choice=dict(Name='SYNTHETIC Morning Bear profit — single actor, 50000 capital per contract',
        SourceManifestSha256=sr['Sha256'],StrategyPresetSha256=pr['Sha256'],FirstDate=source['ValueDate'],LastDate=source['ValueDate']),
        SourceManifestPath=sr['Path'],StrategyPresetPath=pr['Path'])]
    (output/'inputs.json').write_text(json.dumps(inputs,indent=2)+'\n',encoding='utf-8')
    receipt=dict(Version=1,QualificationCase=CASE,EvidenceKind='SyntheticControlled',Source=sr,Preset=pr,
        Inputs=L.reference(output/'inputs.json'),OriginalCase=L.reference(base_case),PreparedHistoryFixture=preset['PreparedHistoryFixture'],
        StartDate=source['ValueDate'],EndDateInclusive=source['ValueDate'],InitialCapitalUsd=50000,
        EconomicSettingsChanged=True,StrategyRulesChanged=False,WarmupChanged=True,OrdersCreated=False,DatabaseWrites=False,
        FundingRule=dict(MarginPerContractUsd=25000,CapitalMultiplier=2,MinimumCapitalPerContractUsd=50000,MaximumContracts=1,
            PerTradeRiskFraction=0.05,MaximumRiskPerTradeUsd=2500,PlannedLossChargeUsd=2027),
        Expected=dict(OpeningPrice='5992.5',ClosingPrice='5984.5',GrossPnlUsd='400',CommissionsUsd='2',NetPnlUsd='398',FinalCashUsd='50398',ExitReason='PLAN.ES_DAILY.NATIVE_EXTENSION'))
    (output/'prepared-case.json').write_text(json.dumps(receipt,indent=2)+'\n',encoding='utf-8');return receipt

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--base-case',required=True,type=Path);p.add_argument('--output',required=True,type=Path)
    a=p.parse_args();print(json.dumps(prepare(a.base_case,a.output),indent=2))
