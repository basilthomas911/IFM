"""Pin existing ES archives for explicit actor bootstrap. No network or trading operations."""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import datetime as dt
import hashlib
import json

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / '.test-results/es-daily-three-strategy-implementation/bootstrap'
BASE = Path('E:/IFM/.artifacts/daily-iti-long-entry-full-year-2025-2026/inputs')
NOV = Path('E:/IFM/.artifacts/es-iti-nov2026-shifted-study/inputs')
RECENT = OUT / 'recent'
PLANS = {row['Date']: row for row in json.loads((ROOT / '.test-results/iti-atr-scaled-transfer-v1/plans.json').read_text())
         if row.get('Mode') == 'Ticks' and 'Date' in row}

def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()

def entry(day):
    folder = (RECENT if day.month == 12 else NOV if day.month == 11 else BASE) / str(day)
    proof_path = folder / 'historical-source-proof.json'
    proof = json.loads(proof_path.read_text())
    raw, seed = folder / 'trades-all.csv', folder / 'warmup-bars.csv'
    raw_hash, seed_hash = digest(raw), digest(seed)
    assert proof['rows'] == proof['preserved_rows']
    assert raw_hash == proof['canonical_sha256'], (day, 'canonical original-trade hash')
    assert seed_hash == proof['warmup_sha256'], (day, 'warmup hash')
    if not proof.get('original_timestamps_preserved'):
        assert PLANS[str(day)]['TickSha256'] == raw_hash, (day, 'legacy provenance requires independent pinned original CSV hash')
    contract = proof.get('contract') or PLANS[str(day)]['Contract']
    with raw.open() as stream:
        header, first = stream.readline().strip().split(','), stream.readline().strip().split(',')
    instrument = int(first[header.index('instrument')])
    assert 'event_ns' in header and 'receive_ns' in header and 'sequence' in header
    assert contract.startswith('ES') and instrument == proof.get('instrument', instrument)
    return dict(Key=str(day), Date=str(day), Contract=contract, InstrumentId=instrument,
                FlattenMinute=765 if PLANS.get(str(day), {}).get('Calendar', {}).get(str(day), False) else 955,
                TradesPath=str(raw.resolve()), TradesSha256=raw_hash, WarmupPath=str(seed.resolve()), WarmupSha256=seed_hash,
                OriginalRows=proof['rows'], OriginalArchiveSha256=proof['archive_sha256'],
                OriginalArchiveSha256s=proof.get('archive_sha256s', [proof['archive_sha256']]),
                SourceFormat=proof.get('source_format', 'VerifiedLocalOriginalTradeCsv.v1'),
                OriginalProofPath=str(proof_path.resolve()), OriginalProofSha256=digest(proof_path),
                Eligible=True, EligibilityReason='VerifiedLocalOriginalTradesAndWarmup',
                Qualification='Eligibility is independently checked by C# replay; not conditioned on trades or outcomes.')

def main():
    dates = []
    day = dt.date(2026, 6, 1)
    while day < dt.date(2026, 12, 5):
        if day.weekday() < 5:
            dates.append(day)
        day += dt.timedelta(days=1)
    OUT.mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(max_workers=4) as pool:
        entries = list(pool.map(entry, dates))
    manifest = dict(Version='ES.Daily.LocalArchiveManifest.v1', HistoricalOnly=True, NetworkAccess=False,
                    GuardCalibrationStart='2026-06-01', GuardCalibrationEndExclusive='2026-12-01',
                    Entries=entries)
    path = OUT / 'archive-manifest.json'
    path.write_text(json.dumps(manifest, indent=2), encoding='utf-8')
    result = dict(ManifestPath=str(path.resolve()), ManifestSha256=digest(path), Sessions=len(entries),
                  OriginalRows=sum(row['OriginalRows'] for row in entries), NoPaidData=True, NoLiveOrders=True)
    (OUT / 'archive-manifest-receipt.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(json.dumps(result, indent=2))

if __name__ == '__main__':
    main()
