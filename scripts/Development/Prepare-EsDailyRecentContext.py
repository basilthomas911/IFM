"""Extract Dec1–4 trade tape from already verified local MBP-10 archives; no network access."""
from pathlib import Path
import collections
import csv
import datetime as dt
import hashlib
import json
import struct

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / '.test-results/es-daily-three-strategy-implementation/bootstrap/recent'
SOURCE = Path('E:/IFM/.artifacts/es-orderflow-mbp10-20261102-20261205')
NOV30 = Path('E:/IFM/.artifacts/es-iti-nov2026-shifted-study/inputs/2026-11-30')
SECOND = 1_000_000_000
FORMAT = struct.Struct('<qqiIIIcBH')

def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()

def iso(ns):
    return dt.datetime.fromtimestamp(ns//SECOND,dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%S')+f'.{ns%SECOND:09d}Z'

def ns(text):
    date=dt.datetime.fromisoformat(text.replace('Z','+00:00'))
    return int(date.timestamp())*SECOND+int((text.split('.')[1].rstrip('Z')+'000000000')[:9]) if '.' in text else int(date.timestamp())*SECOND

def bars(rows):
    bucket=None; current=None
    for at,price in rows:
        key=at//(300*SECOND)*(300*SECOND)
        if bucket!=key:
            if current is not None:
                yield [iso(bucket),iso(bucket+300*SECOND),str(current[0]),str(current[1]),str(current[2]),str(current[3]),iso(current[4]),iso(current[5])]
            bucket=key;current=[price,price,price,price,at,at]
        else:
            current[1]=max(current[1],price);current[2]=min(current[2],price);current[3]=price;current[5]=at
    if current is not None:
        yield [iso(bucket),iso(bucket+300*SECOND),str(current[0]),str(current[1]),str(current[2]),str(current[3]),iso(current[4]),iso(current[5])]

def main():
    OUT.mkdir(parents=True,exist_ok=True)
    with (NOV30/'warmup-bars.csv').open() as stream:
        reader=csv.reader(stream);header=next(reader);warm=collections.deque(reader,maxlen=2000)
    with (NOV30/'trades-all.csv').open() as stream:
        reader=csv.DictReader(stream)
        warm.extend(bars((int(row['event_ns']),float(row['price'])) for row in reader))
    verified={}
    for day_number in range(1,5):
        day=dt.date(2026,12,day_number);previous=day-dt.timedelta(days=1)
        lo=int(dt.datetime.combine(previous,dt.time(23),dt.timezone.utc).timestamp())*SECOND
        hi=int(dt.datetime.combine(day,dt.time(22),dt.timezone.utc).timestamp())*SECOND
        rows=[];archives=[]
        for source_day in [previous,day]:
            metadata=json.loads((SOURCE/f'{source_day}.verified.json').read_text())
            assert metadata['Status']=='Passed'
            path=Path(metadata['TradePath'])
            if source_day not in verified:
                assert digest(path)==metadata['TradeSha256']
                assert digest(Path(metadata['ArchivePath']))==metadata['ArchiveSha256']
                verified[source_day]=True
            archives.append(metadata['ArchiveSha256'])
            with path.open('rb') as stream:
                while block:=stream.read(FORMAT.size*100_000):
                    for row in FORMAT.iter_unpack(block):
                        if lo<=row[0]<hi:rows.append(row)
        rows.sort(key=lambda row:(row[0],row[4],row[1]))
        assert rows and {row[5] for row in rows}=={10252}
        folder=OUT/str(day);folder.mkdir(exist_ok=True)
        raw,seed=folder/'trades-all.csv',folder/'warmup-bars.csv'
        with seed.open('w',newline='') as stream:
            writer=csv.writer(stream);writer.writerow(header);writer.writerows(warm)
        with raw.open('w',newline='') as stream:
            writer=csv.writer(stream);writer.writerow(['event_ns','receive_ns','sequence','price','size','instrument','publisher','flags','action'])
            writer.writerows([row[0],row[1],row[4],row[2]/4,row[3],row[5],1,row[7],84] for row in rows)
        proof=dict(contract='ES20261218',instrument=10252,rows=len(rows),preserved_rows=len(rows),original_timestamps_preserved=True,
                   identical_rows_preserved=True,canonical_sha256=digest(raw),warmup_sha256=digest(seed),warmup_bars=len(warm),
                   archive_sha256=archives[0],archive_sha256s=archives,download_cost_usd=0,
                   source_format='VerifiedLocalMbp10OriginalTradeTape.v1',warmup_source='Verified Nov30 seed and subsequent original trades; no imputation')
        (folder/'historical-source-proof.json').write_text(json.dumps(proof,indent=2))
        warm.extend(bars((row[0],row[2]/4) for row in rows))
        print(str(day),'original trades',len(rows),'warmup bars',len(warm))

if __name__=='__main__':main()
