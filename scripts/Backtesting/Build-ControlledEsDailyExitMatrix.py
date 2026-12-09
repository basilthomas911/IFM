"""Explicit synthetic branch fixtures. No orders, database, catalog or provider calls."""
import argparse
import datetime as dt
import hashlib
import importlib.util
import json
import struct
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('original', REPO/'scripts/Backtesting/Build-ControlledEsDailyFixtures.py')
original = importlib.util.module_from_spec(spec)
spec.loader.exec_module(original)
UTC = dt.timezone.utc
DAY = dt.date(2026, 11, 4)

def at(hour, minute, second=0):
    return dt.datetime.combine(DAY, dt.time(hour, minute, second), UTC)

def ref(path):
    return {'Path':str(path.resolve()),'Bytes':path.stat().st_size,
            'Sha256':hashlib.file_digest(path.open('rb'),'sha256').hexdigest()}

def rows(path):
    data=path.read_bytes()
    if data[:4] != b'DBN\x03' or (len(data)-128)%368: raise ValueError('Expected original DBN v3 MBP-10')
    return [data[i:i+368] for i in range(128,len(data),368)]

def instant(row):
    return dt.datetime.fromtimestamp(struct.unpack_from('<Q',row,8)[0]/1e9,UTC)

def shift(row, delta):
    result=bytearray(row)
    for offset in [8,32]: struct.pack_into('<Q',result,offset,struct.unpack_from('<Q',row,offset)[0]+delta)
    return bytes(result)

def quote_probes(row):
    result=[]
    event=struct.unpack_from('<Q',row,8)[0]
    for ms,ticks in [(20,-1),(40,1)]:
        value=bytearray(row)
        struct.pack_into('<Q',value,8,event+ms*1_000_000)
        struct.pack_into('<Q',value,32,event+ms*1_000_000+1000)
        struct.pack_into('<qI',value,16,0,0)
        value[28],value[29]=ord('M'),ord('N')
        for level in range(10):
            bid,ask=struct.unpack_from('<qq',row,48+level*32)
            struct.pack_into('<qq',value,48+level*32,bid+ticks*250_000_000,ask+ticks*250_000_000)
        result.append(bytes(value))
    return result

def author(source_root, output):
    if output.exists(): raise FileExistsError('New immutable evidence directory required')
    originals=json.loads((source_root/'CONTROLLED-NOT-HISTORICAL.json').read_bytes())
    if {e['Scenario'] for e in originals}!={'morning-bull','bull-fade','bear-extension'}: raise ValueError('Exact v6 families required')
    output.mkdir(parents=True)
    result=[]
    for entry in originals:
        if not entry['MarketSynthetic'] or entry['PolicyRetuned']: raise ValueError('Explicit synthetic unchanged policy required')
        manifest_path=Path(entry['Dataset']['Path'])
        if ref(manifest_path)!=entry['Dataset']: raise ValueError('Original manifest hash differs')
        dataset=json.loads(manifest_path.read_bytes()); archive,=dataset['MarketArchives']
        if ref(Path(archive['Path']))!={k:archive[k] for k in ['Path','Bytes','Sha256']}: raise ValueError('Original market hash differs')
        kind=entry['Scenario']; source_rows=rows(Path(archive['Path']))
        for late in ([False,True] if kind=='bear-extension' else [False]):
            for exit_kind in ['target','stop','flatten']:
                key=f'{kind}-'+('late-' if late else '')+exit_kind
                root=output/key;root.mkdir()
                entry_time=at(14,33) if kind=='morning-bull' else at(20 if late else 18,30)
                entry_price=6002.5 if kind=='morning-bull' else 6010.25 if kind=='bull-fade' else 5967
                # These are declared synthetic prices, not a calculated strategy stop.
                # Actual owning monitor preflight must independently confirm exit.
                stop_price=5992.25 if kind=='morning-bull' else 6020.25 if kind=='bull-fade' else 5982
                delta=7_200_000_000_000 if late else 0
                prefix=[]
                if late:
                    before=at(18,29)
                    prefix=[r for r in source_rows if instant(r)<before]
                    sequence=max(struct.unpack_from('<I',r,44)[0] for r in prefix)
                    cursor=before
                    while cursor<at(20,29):
                        sequence+=1
                        seconds=int((cursor-before).total_seconds())
                        prefix.append(original.mbp(cursor,6000-.25*((seconds//15+seconds//60)%2),sequence))
                        cursor+=dt.timedelta(seconds=1)
                    prefix += [shift(r,delta) for r in source_rows if instant(r)>=before]
                else: prefix=list(source_rows)
                if exit_kind=='target':
                    out_rows=prefix
                    exit_time=at(14,34) if kind=='morning-bull' else at(20 if late else 18,31)
                    end=dt.datetime.fromisoformat(dataset['BusinessExclusiveEndUtc'])+dt.timedelta(hours=2 if late else 0)
                    branch=None
                else:
                    branch=entry_time+dt.timedelta(seconds=1)
                    out_rows=[r for r in prefix if instant(r)<branch]
                    sequence=max(struct.unpack_from('<I',r,44)[0] for r in out_rows)
                    exit_time=entry_time+dt.timedelta(minutes=1) if exit_kind=='stop' else at(20,55)
                    end=exit_time+dt.timedelta(minutes=1)
                    cursor=branch
                    while cursor<end:
                        seconds=int((cursor-branch).total_seconds())
                        # Inward quiet variance prevents BB20 zero-width, without
                        # touching a new target or moving the favorable extreme.
                        inward=-1 if kind!='bear-extension' else 1
                        price=entry_price+inward*.25*((seconds//15+seconds//60)%2)
                        if cursor>=exit_time:
                            held=stop_price if exit_kind=='stop' else entry_price
                            price=held if cursor==exit_time else held+(-.25 if kind=='morning-bull' else .25)*((seconds//15+seconds//60)%2)
                        sequence+=1;row=original.mbp(cursor,price,sequence);out_rows.append(row)
                        if cursor==exit_time:out_rows.extend(quote_probes(row))
                        cursor+=dt.timedelta(seconds=1)
                receives=[struct.unpack_from('<Q',r,32)[0] for r in out_rows]
                if any(a>=b for a,b in zip(receives,receives[1:])):raise ValueError('Strict record chronology violated')
                # New rows after the branch can have their own provider sequence;
                # original preserved prefix bytes are never renumbered.
                market=root/'SYNTHETIC-v7-branch.mbp-10.dbn'
                original.save(market,original.metadata(2,original.ns(dt.datetime.fromisoformat(dataset['InitialHistoryStartUtc'])),original.ns(end))+b''.join(out_rows))
                derived=json.loads(json.dumps(dataset));derived['BusinessExclusiveEndUtc']=end.isoformat()
                derived['MarketArchives']=[archive|ref(market)|{'CoverageExclusiveEndUtc':end.isoformat()}]
                path=root/'SYNTHETIC-controlled-es-dataset-v1.json';original.save(path,(json.dumps(derived,indent=2)+'\n').encode())
                preserved=[r for r in source_rows if instant(r)<(at(18,29) if late else branch)] if late or branch else source_rows
                result.append({'Version':1,'Scenario':key,'BaseKind':kind,'Late':late,'Exit':exit_kind,'Scope':'SYNTHETIC_CONTROLLED_EXECUTION_MECHANICS_NOT_HISTORICAL_OR_PROFITABILITY','MarketSynthetic':True,'PolicyRetuned':False,'CapitalUsd':50000,'OriginalDataset':entry['Dataset'],'Dataset':ref(path),'Market':ref(market),'MarketRecords':len(out_rows),'OriginalWarmup':entry['Warmup'],'PreservedPrefixRows':len(preserved),'PreservedPrefixSha256':hashlib.sha256(b''.join(preserved)).hexdigest(),'LateStructuralShiftSeconds':7200 if late else 0,'BranchUtc':branch.isoformat() if branch else None,'DeclaredEntryUtc':entry_time.isoformat(),'DeclaredEntryTradePrice':str(entry_price),'DeclaredExitUtc':exit_time.isoformat(),'DeclaredStopTestPrice':str(stop_price) if exit_kind=='stop' else None,'ExpectedExitReason':'PLAN.ES_DAILY.TRAILING_STOP' if exit_kind=='stop' else 'PLAN.ES_DAILY.SESSION_FLATTEN' if exit_kind=='flatten' else 'PLAN.ES_DAILY.NATIVE_EXTENSION' if kind=='morning-bull' else 'PLAN.ES_DAILY.PRICE_TARGET','FlattenTimeBasis':'2026-11-04 normal ES session 15:55 Eastern =20:55UTC; must be verified against actual owning calendar in preflight','NativeQualified':False,'StrategyKernelQualified':False,'ActorRoundtripQualified':False,'CatalogChanged':False,'Activated':False,'PaidData':False,'LiveOrders':False})
                original.save(root/'fixture-provenance-v1.json',(json.dumps(result[-1],indent=2)+'\n').encode())
    original.save(output/'CONTROLLED-NOT-HISTORICAL.json',(json.dumps(result,indent=2)+'\n').encode())
    return result

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--source-root',type=Path,required=True);parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();print(json.dumps([{'Scenario':r['Scenario'],'Dataset':r['Dataset']} for r in author(args.source_root,args.output)],indent=2))
