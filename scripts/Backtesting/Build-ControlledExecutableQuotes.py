"""Add explicitly SYNTHETIC executable BBO probes, preserving every original row.

Offline execution mechanics only: no catalog, order, provider or database access.
"""
import argparse
import hashlib
import importlib.util
import json
import struct
from pathlib import Path

spec = importlib.util.spec_from_file_location('comparison', Path(__file__).with_name('Build-QuoteProjectionComparisonFixture.py'))
common = importlib.util.module_from_spec(spec)
spec.loader.exec_module(common)

# Original trade knots, never new trades or changes to indicator inputs.
LEGS = {
    'morning-bull': [('entry', '14:33:00'), ('exit', '14:34:00')],
    'bull-fade': [('entry', '18:30:00'), ('exit', '18:31:00')],
    'bear-extension': [('entry', '18:30:00'), ('exit', '18:31:00'), ('exit-coverage', '18:32:00')],
}

def author(source_root, output):
    if output.exists():
        raise FileExistsError('New evidence directory required; originals are immutable')
    entries = json.loads((source_root / 'CONTROLLED-NOT-HISTORICAL.json').read_bytes())
    if {e['Scenario'] for e in entries} != set(LEGS):
        raise ValueError('All three explicitly synthetic v5 scenarios required')
    output.mkdir(parents=True)
    results = []
    for entry in entries:
        if entry.get('MarketSynthetic') is not True or entry.get('PolicyRetuned') is not False:
            raise ValueError('Explicit synthetic unchanged-policy provenance required')
        dataset_path = Path(entry['Dataset']['Path'])
        if common.ref(dataset_path) != entry['Dataset']:
            raise ValueError('Original dataset identity differs')
        dataset = json.loads(dataset_path.read_bytes())
        archive, = dataset['MarketArchives']
        original_path = Path(archive['Path'])
        if common.ref(original_path) != {k: archive[k] for k in ('Path','Bytes','Sha256')}:
            raise ValueError('Original archive identity differs')
        header, rows = common.records(original_path.read_bytes())
        knots = {common.nanos(common.instant(dataset['ValueDate']+'T'+time+'+00:00')): role
                 for role, time in LEGS[entry['Scenario']]}
        added, combined, probes = [], [], []
        for row in rows:
            combined.append(row)
            event = struct.unpack_from('<Q', row, 8)[0]
            if event not in knots:
                continue
            if not common.trade(row):
                raise ValueError('Expected unchanged original trade at declared knot')
            original_bid, original_ask = struct.unpack_from('<qq', row, 48)
            for milliseconds, ticks, direction in ((20,-1,'down-one-tick'), (40,1,'up-one-tick')):
                quote = bytearray(row)
                quote_event = event + milliseconds * 1_000_000
                struct.pack_into('<Q', quote, 8, quote_event)
                struct.pack_into('<qI', quote, 16, 0, 0)
                quote[28], quote[29] = ord('M'), ord('N')
                struct.pack_into('<Q', quote, 32, quote_event+1000)
                # Provider sequence intentionally repeats the preceding trade:
                # no original bytes are renumbered. Replay frame IDs are unique.
                for level in range(10):
                    bid, ask = struct.unpack_from('<qq', row, 48+level*32)
                    struct.pack_into('<qq', quote, 48+level*32, bid+ticks*250_000_000, ask+ticks*250_000_000)
                added.append(bytes(quote)); combined.append(bytes(quote))
                probes.append({'Role':knots[event], 'KnotEventNs':event, 'EventNs':quote_event,
                    'ReceiveNs':quote_event+1000, 'Direction':direction,
                    'Bid':(original_bid+ticks*250_000_000)/1e9,
                    'Ask':(original_ask+ticks*250_000_000)/1e9,
                    'OriginalBid':original_bid/1e9, 'OriginalAsk':original_ask/1e9})
        if len(added) != len(knots)*2:
            raise ValueError('Missing declared entry/exit knot')
        if any(common.receive(a)>=common.receive(b) for a,b in zip(combined,combined[1:])):
            raise ValueError('Strict original/quote chronology violated')
        original_trades = b''.join(r for r in rows if common.trade(r))
        assert original_trades == b''.join(r for r in combined if common.trade(r))
        root=output/entry['Scenario']; root.mkdir()
        market=root/'SYNTHETIC-executable-quotes.mbp-10.dbn'
        common.save(market,header+b''.join(combined))
        derived=json.loads(json.dumps(dataset)); derived['MarketArchives']=[archive|common.ref(market)]
        manifest=root/'SYNTHETIC-controlled-es-dataset-v1.json'
        common.save(manifest,(json.dumps(derived,indent=2)+'\n').encode())
        receipt=entry|{'Version':2,'Dataset':common.ref(manifest),'Market':common.ref(market),
            'MarketRecords':len(combined),'OriginalDataset':common.ref(dataset_path),
            'OriginalMarket':common.ref(original_path),'OriginalRecords':len(rows),
            'OriginalTradeRecords':sum(map(common.trade,rows)),
            'OriginalTradeBytesSha256':hashlib.sha256(original_trades).hexdigest(),
            'AddedQuoteOnlyRecords':len(added),'QuoteProbes':probes,
            'OriginalAllRowsPreserved':True,'AllNonMarketDatasetValuesUnchanged':True,
            'QuoteProbePurpose':'SYNTHETIC passive-limit execution coverage, not historical prices or fabricated fills',
            'NativeParityQualified':False,'EmulatorQualified':False,'CatalogChanged':False,'Activated':False}
        common.save(root/'fixture-provenance-v1.json',(json.dumps(receipt,indent=2)+'\n').encode())
        results.append(receipt)
    common.save(output/'CONTROLLED-NOT-HISTORICAL.json',(json.dumps(results,indent=2)+'\n').encode())
    return results

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source-root',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()
    print(json.dumps([{'Scenario':e['Scenario'],'Dataset':e['Dataset'],'AddedQuoteOnlyRecords':e['AddedQuoteOnlyRecords']} for e in author(args.source_root,args.output)],indent=2))
