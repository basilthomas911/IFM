"""Acquire zero-cost original ES trades and prepare pinned, offline actor-import evidence.

This operator tool never writes databases, sends orders, changes parameter sets or starts replay.
Warmup OHLC bars are built from the same genuine trade tape, preserving original timestamps.
"""
import argparse
import csv
import datetime as dt
from decimal import Decimal
import hashlib
import json
from pathlib import Path
import shutil
import sys
from zoneinfo import ZoneInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Databento'))
from import_es_october_backtest import request

EASTERN = ZoneInfo('America/New_York')
SECOND = 1_000_000_000
FIVE_MINUTES = 300 * SECOND


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def save(path, value):
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')


def zero_cost(fields):
    with request('metadata.get_cost', fields) as response:
        cost = Decimal(response.read().decode())
    if cost != 0:
        raise RuntimeError(f'Refusing market data cost USD {cost}; only exactly zero is authorized')
    return str(cost)


def utc_ns(day, hour):
    return int(dt.datetime.combine(day, dt.time(hour), EASTERN).timestamp()) * SECOND


def stamp(ns):
    return dt.datetime.fromtimestamp(ns // SECOND, dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%S') + f'.{ns % SECOND:09d}Z'


def canonical(row):
    if row['action'] != 'T':
        raise ValueError('Non-trade in requested trade tape')
    return (int(row['ts_event']), int(row['ts_recv']), Decimal(row['price']),
            int(row['size']), int(row['instrument_id']), row['action'], int(row['sequence']))


def bars(trades):
    result = []
    for ns, received, price, size, instrument, action, sequence in trades:
        start = ns // FIVE_MINUTES * FIVE_MINUTES
        if not result or result[-1][0] != start:
            result.append([start, start + FIVE_MINUTES, price, price, price, price, ns, ns])
        else:
            bar = result[-1]
            bar[3] = max(bar[3], price)
            bar[4] = min(bar[4], price)
            bar[5] = price
            bar[7] = ns
    return result


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--first', required=True, type=dt.date.fromisoformat)
    p.add_argument('--last', required=True, type=dt.date.fromisoformat)
    p.add_argument('--symbol', required=True)
    p.add_argument('--contract', required=True)
    p.add_argument('--output', required=True, type=Path)
    a = p.parse_args()
    if a.first > a.last or (a.last - a.first).days > 14 or not a.symbol.startswith('ES') or not a.contract.startswith('ES'):
        raise ValueError('Requires a bounded ES recovery range')
    now = dt.datetime.now(dt.timezone.utc)
    if utc_ns(a.last, 17) >= int(now.timestamp()) * SECOND:
        raise ValueError('Only completed historical sessions may be imported')
    root = a.output.resolve()
    root.mkdir(parents=True, exist_ok=True)
    # Four extra calendar days cover the preceding full Thursday/Friday when first is Monday.
    fields = dict(dataset='GLBX.MDP3', symbols=a.symbol, stype_in='raw_symbol', schema='trades',
                  start=stamp(utc_ns(a.first - dt.timedelta(days=4), 18)), end=stamp(utc_ns(a.last, 17)))
    preflight = dict(Request=fields, CostUsd=zero_cost(fields), CheckedAtUtc=now.isoformat())
    save(root / 'zero-cost-preflight.json', preflight)
    archive = root / 'original-trades.csv'
    receipt = root / 'original-trades-receipt.json'
    if not archive.exists():
        with request('metadata.get_record_count', fields) as response:
            expected = int(json.load(response))
        download = dict(fields, encoding='csv', compression='none', pretty_ts='false', pretty_px='true', map_symbols='true')
        # Recheck immediately before the one acquisition. Never retry a priced request.
        zero_cost(fields)
        temporary = archive.with_suffix('.partial')
        with request('timeseries.get_range', download, post=True) as response, temporary.open('wb') as target:
            shutil.copyfileobj(response, target, 1024 * 1024)
        rows = 0
        with temporary.open(newline='', encoding='utf-8') as stream:
            for row in csv.DictReader(stream):
                trade = canonical(row)
                if not int(dt.datetime.fromisoformat(fields['start'].replace('Z', '+00:00')).timestamp()) * SECOND <= trade[0] < utc_ns(a.last, 17):
                    raise ValueError('Trade outside requested range')
                rows += 1
        if rows != expected or not rows:
            raise ValueError(f'Original tape row count {rows} differs from provider count {expected}')
        temporary.rename(archive)
        save(receipt, dict(Request=fields, Rows=rows, Sha256=digest(archive), CostUsd='0', OriginalTimestampsPreserved=True))
    proof = json.loads(receipt.read_text())
    if proof['Request'] != fields or digest(archive) != proof['Sha256']:
        raise ValueError('Existing original archive identity or hash differs')
    sessions = {}
    with archive.open(newline='', encoding='utf-8') as stream:
        for row in csv.DictReader(stream):
            trade = canonical(row)
            local = dt.datetime.fromtimestamp(trade[0] // SECOND, EASTERN)
            day = local.date() + dt.timedelta(days=1) if local.hour >= 18 else local.date()
            sessions.setdefault(day, []).append(trade)
    all_bars = []
    entries = []
    for day, trades in sorted(sessions.items()):
        # Stable market timestamp ordering retains every record, including same-time prints.
        trades.sort(key=lambda row: (row[0], row[1], row[6]))
        if a.first <= day <= a.last:
            folder = root / str(day)
            folder.mkdir(exist_ok=True)
            seed = [b for b in all_bars if b[1] <= utc_ns(day - dt.timedelta(days=1), 18)][-1000:]
            if len(seed) < 200:
                raise ValueError(f'Insufficient genuine warmup bars for {day}: {len(seed)}')
            instruments = {row[4] for row in trades}
            if len(instruments) != 1 or any(not utc_ns(day - dt.timedelta(days=1), 18) <= row[0] < utc_ns(day, 17) for row in trades):
                raise ValueError('Mixed instrument or out-of-session evidence')
            raw = folder / 'trades-all.csv'
            warmup = folder / 'warmup-bars.csv'
            with raw.open('w', newline='') as stream:
                writer = csv.writer(stream)
                writer.writerow(['event_ns', 'receive_ns', 'price', 'size', 'instrument', 'action', 'sequence'])
                writer.writerows(trades)
            with warmup.open('w', newline='') as stream:
                writer = csv.writer(stream)
                writer.writerow(['intervalstart','intervalend','openprice','highprice','lowprice','closeprice','firstmarketevent','lastmarketevent'])
                writer.writerows([[stamp(b[0]), stamp(b[1]), *b[2:6], stamp(b[6]), stamp(b[7])] for b in seed])
            evidence = folder / 'historical-source-proof.json'
            save(evidence, dict(contract=a.contract, instrument=next(iter(instruments)), rows=len(trades), preserved_rows=len(trades),
                canonical_sha256=digest(raw), warmup_sha256=digest(warmup), archive_sha256=proof['Sha256'],
                original_timestamps_preserved=True, source_format='VerifiedOriginalProviderTradeTape.v1',
                warmup_source='Five-minute bars aggregated from preceding original trades; actual first/last trade timestamps',
                cost_usd='0', original_receipt=str(receipt)))
            entries.append(dict(Key=str(day), Date=str(day), Contract=a.contract, InstrumentId=next(iter(instruments)), FlattenMinute=955,
                TradesPath=str(raw), TradesSha256=digest(raw), WarmupPath=str(warmup), WarmupSha256=digest(warmup),
                OriginalRows=len(trades), OriginalArchiveSha256s=[proof['Sha256']], OriginalProofSha256=digest(evidence),
                SourceFormat='VerifiedOriginalProviderTradeTape.v1', Eligible=True, EligibilityReason='VerifiedLocalOriginalTradesAndWarmup'))
            print(f'PREPARED {day} rows={len(trades)} genuine_warmup_bars={len(seed)}', flush=True)
        all_bars.extend(bars(trades))
    expected_days = {a.first + dt.timedelta(days=i) for i in range((a.last-a.first).days+1) if (a.first+dt.timedelta(days=i)).weekday() < 5}
    if {dt.date.fromisoformat(e['Date']) for e in entries} != expected_days:
        raise ValueError('Missing requested session; never fabricate an empty-day completion')
    manifest = root / 'archive-manifest.json'
    save(manifest, dict(Version='ES.Daily.LocalArchiveManifest.v1', HistoricalOnly=True, NetworkAccess=False, Entries=entries))
    print(json.dumps(dict(ManifestPath=str(manifest), ManifestSha256=digest(manifest), Sessions=len(entries), CostUsd='0')))


if __name__ == '__main__':
    main()
