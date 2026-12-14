"""One-time local conversion of archived research inputs into the supported C# file contract.

No wave outcomes/cutoffs are imported. Only original prices/sizes, calendar/coverage
metadata and genuine warmup bars are consumed. No provider access or paid data.
Requires NumPy; optional --python-packages points at an already installed local copy.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
import time


def digest(path):
    h = hashlib.sha256()
    with Path(path).open('rb') as f:
        for block in iter(lambda: f.read(4 << 20), b''):
            h.update(block)
    return h.hexdigest()


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--plans', type=Path, required=True)
    p.add_argument('--coverage-directory', type=Path, required=True)
    p.add_argument('--volume-inputs', type=Path, required=True)
    p.add_argument('--start-date', required=True)
    p.add_argument('--end-date', required=True)
    p.add_argument('--calibration-start-date', required=True)
    p.add_argument('--mode', choices=['Ticks', 'Bars'], required=True)
    p.add_argument('--output-directory', type=Path, required=True)
    p.add_argument('--python-packages', type=Path)
    p.add_argument('--reuse-prepared-directory', type=Path)
    p.add_argument('--market-calendar', type=Path, help='Explicit frozen CME session calendar; no inference from missing prices')
    a = p.parse_args()
    if a.python_packages:
        sys.path.insert(0, str(a.python_packages.resolve()))
    import numpy as np
    if not a.calibration_start_date < a.start_date <= a.end_date:
        raise ValueError('Explicit ordered calibration/scored dates required')
    out = a.output_directory.resolve()
    out.mkdir(exist_ok=False, parents=True)
    started = time.perf_counter()
    plans = read(a.plans)
    volumes = {r['Contract']: r for r in read(a.volume_inputs)}
    verified_volumes = set()
    first_raw = min(min(r['Calendar']) for r in plans if r['Mode'] == 'Ticks')
    first_raw_plan = min((r for r in plans if r['Mode'] == 'Ticks'), key=lambda r: min(r['Calendar']))
    reuse = {}
    if a.reuse_prepared_directory:
        reuse = {r['plan']: r for r in read(a.reuse_prepared_directory / 'preparation-receipt.json')['files']}
    selected = []
    for row in plans:
        lo, hi = min(row['Calendar']), max(row['Calendar'])
        use = row['Mode'] == a.mode or a.mode == 'Ticks' and row['Mode'] == 'Bars' and lo < first_raw
        if use and hi >= a.calibration_start_date and lo <= a.end_date:
            selected.append(row)
    selected.sort(key=lambda r: min(r['Calendar']))
    if not selected:
        raise ValueError('No local sources cover requested range')
    files, receipts = [], []
    raw_dtype = np.dtype([('ns', '<i8'), ('price', '<i4')])
    canonical_dtype = np.dtype([('ns', '<i8'), ('price', '<i4'), ('volume', '<u4')])
    for row in selected:
        source = Path(row['Output'])
        if not source.is_file():
            raise ValueError('Missing local source: ' + str(source))
        coverage = read(a.coverage_directory / (row['Key'] + '.json'))
        metadata = {s['Date']: s for s in coverage['Sessions']}
        calendar = {d: early for d, early in row['Calendar'].items()
                    if not (a.mode == 'Ticks' and row['Mode'] == 'Bars') or d < first_raw}
        sessions = [{'date': d, 'eligible': metadata[d]['Eligible'], 'earlyClose': early, 'expectedRows': metadata[d]['Rows']} for d, early in calendar.items()]
        raw = row['Mode'] == 'Ticks'
        output = source
        if raw and row['Key'] in reuse:
            old = reuse[row['Key']]
            output = Path(old['preparedPath'])
            if digest(source) != old['sourceSha256'] or digest(output) != old['preparedSha256']:
                raise ValueError('Cannot reuse changed prepared/original bytes')
        elif raw:
            original = np.memmap(source, dtype=raw_dtype, mode='r')
            output = out / (row['Key'] + '.trades16.bin')
            converted = np.memmap(output, dtype=canonical_dtype, mode='w+', shape=(len(original),))
            converted['ns'] = original['ns']; converted['price'] = original['price']
            if row.get('Csv'):
                import pandas as pd
                offset = 0
                for chunk in pd.read_csv(row['Csv'], usecols=['event_ns', 'price', 'size'], chunksize=1_000_000):
                    end = offset + len(chunk)
                    if end > len(original) or not np.array_equal(chunk.event_ns.to_numpy(), original['ns'][offset:end]):
                        raise ValueError('Original CSV nanoseconds do not match prepared prices')
                    quarters = chunk.price.to_numpy() * 4
                    if not np.array_equal(quarters, np.rint(quarters)) or not np.array_equal(quarters.astype('<i4'), original['price'][offset:end]):
                        raise ValueError('Original CSV prices do not match prepared prices')
                    if (chunk['size'] <= 0).any() or (chunk['size'] > np.iinfo(np.uint32).max).any():
                        raise ValueError('Size outside canonical range')
                    converted['volume'][offset:end] = chunk['size'].to_numpy(dtype='<u4')
                    offset = end
                if offset != len(original):
                    raise ValueError('CSV row count differs')
            else:
                volume = volumes[row['Contract']]
                if volume['Path'] not in verified_volumes:
                    if digest(volume['Path']) != volume['Sha256']:
                        raise ValueError('Volume archive hash differs')
                    verified_volumes.add(volume['Path'])
                sizes = np.memmap(volume['Path'], dtype=canonical_dtype, mode='r')
                offset = int(np.searchsorted(sizes['ns'], row['SessionStartNs']))
                view = sizes[offset:offset + len(original)]
                if len(view) != len(original) or not np.array_equal(view['ns'], original['ns']) or not np.array_equal(view['price'], original['price']):
                    raise ValueError('Original volume/time/price alignment differs')
                if (view['volume'] == 0).any():
                    raise ValueError('Zero trade volume')
                converted['volume'] = view['volume']
                del view, sizes
            converted.flush(); del converted, original
        elif a.mode == 'Ticks' and max(row['Calendar']) >= first_raw:
            boundary = first_raw_plan.get('SessionStartNs')
            if boundary is None:
                raise ValueError('Explicit first raw session boundary required for bar/tick handoff')
            bars_dtype = np.dtype([('ns', '<i8'), ('open', '<i4'), ('high', '<i4'), ('low', '<i4'), ('close', '<i4'), ('volume', '<u8')])
            original = np.memmap(source, dtype=bars_dtype, mode='r')
            count = int(np.searchsorted(original['ns'], boundary))
            output = out / (row['Key'] + '.bars32-before-raw.bin')
            with output.open('xb') as stream:
                original[:count].tofile(stream)
            del original
        warmup = {d: {'path': str(Path(path).resolve()), 'sha256': digest(path)} for d, path in (row.get('Warmup') or {}).items()}
        files.append({'path': str(output.resolve()), 'sha256': digest(output), 'contract': row['Contract'],
                      'format': 'EsTrades16.v1' if raw else 'EsSecondBars32.v1', 'sessions': sessions, 'warmup': warmup})
        receipts.append({'plan': row['Key'], 'sourcePath': str(source.resolve()), 'sourceSha256': digest(source),
                         'preparedPath': str(output.resolve()), 'preparedSha256': files[-1]['sha256'], 'outcomesImported': False})
        print(row['Key'], flush=True)
    config = {'version': 1, 'startDate': a.start_date, 'endDateInclusive': a.end_date,
              'calibrationStartDate': a.calibration_start_date, 'initialCapitalUsd': 50000, 'contracts': 1,
              'slippageTicksPerSide': 1, 'slippageTreatment': 'SeparateCost', 'commissionPerSideUsd': 2.25,
              'commissionSchedule': [{'fromDate': '2026-07-01', 'perSideUsd': 2.24}], 'files': files,
              'sourceLineage': 'RawWithInitialBarCalibration.v1' if a.mode == 'Ticks' else 'CompletedSecondBars.v1',
              'expectedSessions': sorted([s for f in files for s in f['sessions']], key=lambda s: s['date'])}
    if a.market_calendar:
        config['marketCalendar'] = {'path': str(a.market_calendar.resolve()), 'sha256': digest(a.market_calendar)}
    (out / 'configuration.json').write_text(json.dumps(config, indent=2), encoding='utf-8')
    (out / 'preparation-receipt.json').write_text(json.dumps({'version': 1, 'paidData': False, 'liveOrders': False,
              'sourcePlansSha256': digest(a.plans), 'preparerSha256': digest(__file__), 'outcomesImported': False, 'files': receipts,
        'wallSeconds': time.perf_counter() - started}, indent=2), encoding='utf-8')
    print(json.dumps({'configuration': str(out / 'configuration.json'), 'files': len(files), 'wallSeconds': time.perf_counter() - started}))


if __name__ == '__main__':
    main()
