"""Freeze four synthetic afternoon full-lifecycle cases with reused prepared history. File-only."""
import argparse,copy,datetime as dt,hashlib,importlib.util,json,struct
from pathlib import Path

def load(name,file):
    s=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file));m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
B=load('fixtures','Build-ControlledEsDailyFixtures.py');L=load('references','Prepare-MorningBullLossQualification.py')
CASES={
 'AfternoonBullFadeProfit.SingleActor.v1':('afternoon-bull-fade-profit','6010.25','6005','260.50','10'),
 'AfternoonBullFadeLoss.SingleActor.v1':('afternoon-bull-fade-loss','6010.25','6020.25','-502','10'),
 'AfternoonBearExtensionProfit.SingleActor.v1':('afternoon-bear-extension-profit','5969.75','5962.25','373','15'),
 'AfternoonBearExtensionLoss.SingleActor.v1':('afternoon-bear-extension-loss','5969.75','5984.75','-752','15')}

def prepare(base_case,output,qualified_pressure=False):
    from decimal import Decimal
    L.require(not output.exists(),'New immutable case directory required.')
    original=json.loads(base_case.read_text(encoding='utf-8-sig'));L.verify(original['Source']);L.verify(original['Preset'])
    base=json.loads(Path(original['Source']['Path']).read_bytes());preset=json.loads(Path(original['Preset']['Path']).read_bytes())
    L.require(preset.get('PreparedHistoryFixture') and preset['IntradayFuturesMarginPerContractUsd']==25000
        and preset['StopRiskPolicy']['PerTradeRiskFraction']==.05 and preset['FinancialRecipe']['Limits']['MaximumRiskPerTradeUsd']==2500
        and preset['FinancialRecipe']['Limits']['MaximumContracts']==1,'Passed 50000-dollar single-contract funding recipe required.')
    L.verify_dependencies(base);L.verify_dependencies(preset);output.mkdir(parents=True)
    receipts=[];inputs=[]
    for case,(kind,opening,closing,net,trail) in CASES.items():
        if qualified_pressure:case=case.replace('.v1','.v2')
        directory=output/kind;directory.mkdir()
        generated=B.author(base,directory,kind,pressure_history=qualified_pressure);source=json.loads(Path(generated['Dataset']['Path']).read_bytes())
        raw,rows=L.records(source['MarketArchives'][0]['Path']);result=[]
        probes={B.ns(dt.datetime(2026,11,4,18,33,tzinfo=B.UTC)):1,B.ns(dt.datetime(2026,11,4,18,34,tzinfo=B.UTC)):0}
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
        receive=[struct.unpack_from('<Q',row,32)[0] for row in result]
        L.require(all(a<b for a,b in zip(receive,receive[1:])),'Strict receive chronology required.')
        archive=directory/('SYNTHETIC-'+kind+'.mbp-10.dbn');archive.write_bytes(raw[:128]+b''.join(result))
        source['MarketArchives'][0].update(L.reference(archive))
        source_path=directory/'source.json';source_path.write_text(json.dumps(source,indent=2)+'\n',encoding='utf-8')
        settings=copy.deepcopy(preset);settings['QualificationCase']=case
        preset_path=directory/'preset.json';preset_path.write_text(json.dumps(settings,indent=2)+'\n',encoding='utf-8')
        sr,pr=L.reference(source_path),L.reference(preset_path)
        inputs.append(dict(Choice=dict(Name='SYNTHETIC '+kind+' — full single actor lifecycle',SourceManifestSha256=sr['Sha256'],
            StrategyPresetSha256=pr['Sha256'],FirstDate=source['ValueDate'],LastDate=source['ValueDate']),SourceManifestPath=sr['Path'],StrategyPresetPath=pr['Path']))
        receipt=dict(Version=1,QualificationCase=case,EvidenceKind='SyntheticControlled',Source=sr,Preset=pr,
            OriginalCase=L.reference(base_case),PreparedHistoryFixture=settings['PreparedHistoryFixture'],InitialCapitalUsd=50000,
            StartDate=source['ValueDate'],EndDateInclusive=source['ValueDate'],StrategyRulesChanged=False,OrdersCreated=False,DatabaseWrites=False,
            RequiresQualifiedPressure=qualified_pressure,RequiredBaselineCoverageSeconds=1800 if qualified_pressure else None,
            FundingRule=dict(MarginPerContractUsd=25000,MinimumCapitalPerContractUsd=50000,MaximumContracts=1,PerTradeRiskFraction=.05,MaximumRiskPerTradeUsd=2500),
            Expected=dict(OpeningPrice=opening,ClosingPrice=closing,NetPnlUsd=net,FinalCashUsd=str(Decimal(50000)+Decimal(net)),
                TrailDistance=trail,ExitReason='PLAN.ES_DAILY.PRICE_TARGET' if 'Profit.' in case else 'PLAN.ES_DAILY.TRAILING_STOP'))
        (directory/'prepared-case.json').write_text(json.dumps(receipt,indent=2)+'\n',encoding='utf-8');receipts.append(receipt)
    (output/'inputs.json').write_text(json.dumps(inputs,indent=2)+'\n',encoding='utf-8')
    (output/'prepared-cases.json').write_text(json.dumps(receipts,indent=2)+'\n',encoding='utf-8');return receipts

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--base-case',required=True,type=Path);p.add_argument('--output',required=True,type=Path)
    p.add_argument('--qualified-pressure',action='store_true')
    a=p.parse_args();print(json.dumps(prepare(a.base_case,a.output,a.qualified_pressure),indent=2))
