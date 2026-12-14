"""Render measured results without mixing calculation, queues and execution delays."""
import json,pathlib,hashlib,datetime,platform
from zoneinfo import ZoneInfo
ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.test-results/es-four-strategy-bursts-20261212'
v=json.loads((OUT/'verification.json').read_text())
a=json.loads((OUT/'actor-summary.json').read_text())
first=json.loads((OUT/'actor-results-first.json').read_text())
def sha(path):
    h=hashlib.sha256()
    with open(path,'rb') as f:
        for b in iter(lambda:f.read(1024*1024),b''):h.update(b)
    return h.hexdigest()
files=[ROOT/'.test-results/iti-atr-scaled-transfer-v1/plans.json',ROOT/'global.json',
    ROOT/'research/EsDailyBurst/Runner/Program.cs',ROOT/'research/EsDailyBurst/Runner/Burst.cs',
    ROOT/'research/EsDailyBurst/Runner/Archive.cs',OUT/'actor-source.json',
    pathlib.Path('D:/CodexBuilds/IFM-es-daily-four-20261211/bin/TomasAI.IFM.Domain.Trade.IntegratedTests/release/TomasAI.IFM.Domain.Trade.dll'),
    pathlib.Path('D:/CodexBuilds/IFM-es-daily-burst-20261212/TomasAI.IFM.Domain.Trade.dll')]
context={'Created':datetime.datetime.now(datetime.timezone.utc).isoformat(),'Platform':platform.platform(),
    'Processor':'AMD Ryzen Threadripper 1950X, 16 cores / 32 logical processors',
    'Build':'Release, .NET 11.0.1 / SDK 11.0.101','Hashes':{str(f):sha(f) for f in files}}
assert context['Hashes'][str(files[-1])]==context['Hashes'][str(files[-2])]
(OUT/'provenance.json').write_text(json.dumps(context,indent=2))
core=v['Combined']['Calculation-RecordedCadence'];wal=v['Combined']['WalAndCalculation-RecordedCadence']
unpaced=v['Combined']['Calculation-Unpaced'];wu=v['Combined']['WalAndCalculation-Unpaced']
def row(name,d,scale=1,unit='µs'):
    return f"| {name} | {d['P50']/scale:,.2f} {unit} | {d['P95']/scale:,.2f} {unit} | {d['P99']/scale:,.2f} {unit} | {d['Max']/scale:,.2f} {unit} |"
lines=['# Four C# ES/Daily strategy burst measurements — 12 December 2026','',
'**The strategy calculations kept up with the tested bursts; the actual durable intake/actor/database path preserved every tick but accumulated a material backlog.** This is a measurement report, not a production latency guarantee. No live orders, paid data or backtesting controllers were used.','',
'## Scope and integrity','',
f"- Scanned 499 daily raw source plans across December 2024–November 2026. Selected six yearly/session peak windows and four genuine active-policy windows: {v['DistinctSourceTicks']:,} distinct source ticks, {v['Runs']} measured modes/runs, {v['MeasuredDeliveries']:,} measured deliveries.",
'- Peak second: **1,732 recorded trades**, 27 March 2025 at **09:54:16 Eastern**. Morning, early-afternoon and late-afternoon yearly peaks are listed below.',
'- All ten checkpoints were eligible, trading-enabled (not capture-only) and had the fourth strategy enabled. Each checkpoint retained all preceding local source inputs, warmup and frozen prior-session calibration/history. Timed frames read already-completed indicator cohorts; indicator construction is outside service timing.',
'- Actual production C# code emitted the correct accepted MorningBull, MorningBear ATR10/$2,000, AfternoonBullFade and AfternoonBearExtension policy IDs in the four signal windows.',
'- **Zero missing, duplicate-delivered or reordered ticks** in every measured mode. Repeated original exchange timestamps were retained. All final backlogs drained to zero. Byte-exact WAL recovery reproduced the same final state hash for all durable runs.',
'- The actual intake/actor/database burst was repeated in fresh isolated infrastructure. Every committed frame was checked by exact stream and batch command identity against source ID, ordinal, nanosecond timestamp, price and size. Both runs processed all 1,732 ticks in order.','',
'## Per-tick latency — separate measured boundaries','',
'| Boundary | Median | 95th percentile | 99th percentile | Maximum |','| --- | ---: | ---: | ---: | ---: |',
row('Production calculation service',core['ServiceUs']),
row('Calculation queue wait',core['QueueUs'],1000,'ms'),
row('Calculation capture → completion',core['CaptureToDoneUs'],1000,'ms'),
row('WAL durable completion observed',wal['DurableWaitUs'],1000,'ms'),
row('WAL + calculation capture → completion',wal['CaptureToDoneUs'],1000,'ms'),
row('Actual intake → committed actor state observed',a['DistributionsMs']['IntakeToCommittedMs'],1,'ms'),
row('Actual intended arrival → committed state observed',a['DistributionsMs']['DueToCommittedMs'],1,'ms'),'',
'Calculation service includes both original-asymmetric native clocks, all four policy evaluations where eligible, actual position-monitor calculations when a position exists, and the offline compatibility execution bookkeeping. It excludes SQL, NATS, portfolio risk and order submission. WAL mode adds the unmodified production journal/fsync worker, but is **not** the full actor/database path.',
'',
'The actual actor fixture retains recorded relative price movements, sizes, row order and arrival offsets but translates price/clock/contract into an isolated published four-policy owner with synthetic reference prerequisites. It is a load test, not historical P&L. It offers up to 64 records per batch without waiting for preceding business commits. The upstream feed/native-ITI owner is outside this boundary. Commit timings and actor backlog include authoritative read/poll observation delay, so are conservative observed values.',
'',
'The recorded-cadence producer uses a dedicated busy-pacing thread. Producer scheduling lag is recorded separately. Scheduling/queue spikes and measured GC pauses are retained without assigning the entire spike to one cause. This workstation run also overlapped a short integration rebuild during part of the second measurement pass. The core calculation tail and the queue tail are distinct; neither is a guarantee that every tick completes in microseconds.','',
'## Backlog and drain','',
'| Boundary / mode | Highest observed outstanding ticks | Final outstanding | Longest drain after final submission |',
'| --- | ---: | ---: | ---: |',
f"| Calculation, recorded cadence | {core['MaxBacklog']:,} | 0 | {core['MaxDrainMs']:.3f} ms |",
f"| WAL + calculation, recorded cadence | {wal['MaxBacklog']:,} | 0 | {wal['MaxDrainMs']:.3f} ms |",
f"| Actual intake/actor/database, first run | {max(x['Pending'] for x in first['Backlog']):,} | 0 | {first['DrainMs']/1000:.3f} s |",
f"| Actual intake/actor/database, repeated run | {a['MaxObservedBacklog']:,} | {a['FinalObservedBacklog']} | {a['DrainMs']/1000:.3f} s |",'',
f"The 1,732-trade source second completed in **{first['WallMs']/1000:.3f} seconds** in the first actual actor run and **{a['WallMs']/1000:.3f} seconds** in the repeat. Thus it was buffered and drained without loss; this path did not remain caught up throughout the worst burst. It is not evidence that a continuously repeated peak rate is sustainable.",
'',
f"In the separate unpaced calculation stress tests, aggregate observed throughput was **{unpaced['ObservedTicksPerWallSecond']:,.0f} ticks/second**; adding the input WAL gave **{wu['ObservedTicksPerWallSecond']:,.0f} ticks/second**. These are short-window rates, including producer/queue work, not guaranteed sustained production rates. Unpaced tests deliberately enqueue as fast as possible, so their transient backlogs are not market-cadence backlogs.",
'',
'## Selected windows','',
'| Sample | Date | Start Eastern | Ticks | Peak one-second trades |',
'| --- | --- | --- | ---: | ---: |']
for s in json.loads((OUT/'selection.json').read_text()):
    t=datetime.datetime.fromtimestamp(s['StartNs']/1e9,ZoneInfo('America/New_York')).strftime('%H:%M:%S.%f')
    r=next(x for x in v['RunsDetail'] if x['Label']==s['Label'] and x['Mode']=='Calculation-Unpaced')
    lines.append(f"| {s['Label']} | {s['Date']} | {t} | {r['Frames']:,} | {s.get('PeakTrades') or 'signal-centred'} |")
lines+=['','## Order-to-fill latency is separate','',
'No IBKR submission-to-fill latency was measured here. The earlier **5.66–10.46 seconds** was triggering input → durably accepted emulator opening order, from a previous test run; it was **not** order-to-fill latency and has not been relabelled or added to these per-tick measurements. The separate P&L delay study used estimated execution-delay scenarios. Actual broker fill latency remains unmeasured.',
'','## Evidence and reproduction','',
'- `research/EsDailyBurst/README.md`: protocol, boundaries and commands.',
'- `.test-results/es-four-strategy-bursts-20261212/verification.json`: all 40 measured runs and independent checks.',
'- Per-sample mode `results.json`: every tick’s service, queue, journal, scheduling and completion observations.',
'- `actor-results-first.json`, `actor-results.json`, `actor-summary.json`: actual actor runs and per-tick observations.',
'- `actor-burst.trx`, `actor-burst-final.trx`: isolated integration test results.',
'- `provenance.json`: runtime/build context and source/assembly hashes. The calculation runner and actor test loaded identical production Domain.Trade assembly bytes.',
'',
'Only research harnesses and opt-in integration-test instrumentation were added for this task. Production strategy rules, durability and ordering checks were unchanged.']
(ROOT/'research/EsDailyBurst/Results-2026-12-12.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
print(json.dumps({'Core':core,'Wal':wal,'Actor':a},indent=2))
