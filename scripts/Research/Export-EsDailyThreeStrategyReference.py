"""Freeze the three-family reference before any C# port; never purchases data or trades."""
from pathlib import Path
import collections, hashlib, json, sys

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / '.test-results/iti-atr-scaled-transfer-v1'
OUTPUT = ROOT / '.test-results/es-daily-three-strategy-implementation/reference'
sys.path.insert(0, str(ROOT / '.test-results/iti-dynamic-entry-geometry-v1'))
from common import stats
sys.path.insert(0, str(ROOT / '.test-results/iti-recovery-portfolio-v1/hypotheses'))
from eligibility import decide

def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8'))

def save(name, value):
    (OUTPUT / (name + '.json')).write_text(json.dumps(value, indent=2, allow_nan=False), encoding='utf-8')

def arbitrate(offers):
    groups = collections.defaultdict(list)
    for offer in offers:
        groups[offer['Date'], offer['SignalRow']].append(offer)
    accepted, audit = [], []
    day, busy = None, -1
    for (date, row), group in sorted(groups.items()):
        if date != day:
            day, busy = date, -1
        reason = 'Busy' if row < busy else 'Conflict' if len(group) > 1 else None
        if reason:
            audit.extend(dict(Date=date, OfferID=o['OfferID'], Reason=reason) for o in group)
            continue
        offer = group[0]
        if offer['Trade']:
            accepted.append(dict(offer['Trade'], OfferID=offer['OfferID'], Branch=offer['Branch'], Clock=offer['Clock']))
            busy = offer['Trade']['ExitRow']
        else:
            busy = row + 1
            audit.append(dict(Date=date, OfferID=offer['OfferID'], Reason='NoFill'))
    return accepted, audit

def main():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    plans = read(SOURCE / 'plans.json')
    folds = {(f['Mode'], f['Clock'], f['Month']): f for f in read(SOURCE / 'folds.json')}
    gates = {(g['Mode'], g['OfferID']): g for g in read(SOURCE / 'filter-decisions.json')}
    saved = read(SOURCE / 'trades.json')
    offers = collections.defaultdict(list)
    morning_history = collections.defaultdict(list)
    pressure_cases, guard_cases, quantile_cases = [], [], []
    sessions = collections.defaultdict(set)
    used_sources = [Path(__file__).resolve()] + [SOURCE / n for n in ['protocol.json', 'plans.json', 'folds.json', 'filter-decisions.json', 'trades.json', 'verification.json']]
    rule = ROOT / '.test-results/iti-recovery-portfolio-v1/hypotheses/rules.json'
    assert hashlib.sha256(rule.read_bytes()).hexdigest() == 'eba21b70579bfb1ae94993edcf9925f97359c21140f55d3df82a790eb919be92'
    used_sources += [rule, rule.with_name('eligibility.py'), SOURCE / 'extract.py', SOURCE / 'replay.py', SOURCE / 'runner/Program.cs', SOURCE / 'runner/Replay.csproj']
    for plan in plans:
        mode = plan['Mode']
        lower = '2022-12-01' if mode == 'Bars' else '2024-12-01'
        source = SOURCE / 'extracted' / (plan['Key'] + '.json')
        used_sources.append(source)
        part = read(source)
        sessions[mode].update(s['Date'] for s in part['Sessions'] if s['Eligible'] and lower <= s['Date'] < '2026-12-01')
        for wave in part['Morning']:
            if ':Bull:' in wave['ID']:
                morning_history[mode].append(wave)
            if ':Bull:' not in wave['ID'] or not lower <= wave['Date'] < '2026-12-01':
                continue
            cutoff = folds[mode, 'Bull', wave['Date'][:7]]
            f = wave['Features']
            fraction = None if f['DCVWAPDistanceT'] > cutoff['VWAP'] and f['DCRTHReturnT'] > cutoff['Open'] else .15 if f['ATRRatio'] >= cutoff['ATR'] and f['ReversalEfficiency'] >= cutoff['Eff'] else .25
            if fraction == .15 and wave['Signal15'] is not None and wave['Signal15']['DownsideT'] > cutoff['Downside']:
                fraction = .25
            guard_cases.append(dict(Features=dict(AtrRatio=f['ATRRatio'], ReversalEfficiency=f['ReversalEfficiency'], VwapDistanceT=f['DCVWAPDistanceT'], RthReturnT=f['DCRTHReturnT']),
                Cutoffs=dict(AtrQ40=cutoff['ATR'], EfficiencyQ40=cutoff['Eff'], VwapQ80=cutoff['VWAP'], RthReturnQ80=cutoff['Open'], DownsideQ60=cutoff['Downside']),
                First15Downside=wave['Signal15']['DownsideT'] if wave['Signal15'] else None, Expected=fraction))
            if fraction is not None:
                offer = wave['Outcomes'][str(fraction)]
                if offer:
                    offers[mode].append(offer)
        offers[mode].extend(o for o in part['Afternoon'] if o['Clock'] in ['Bull', 'Bear'] and lower <= o['Date'] < '2026-12-01')
    annual, monthly, branches, trades, audits, decisions = [], [], [], {}, {}, []
    for mode, candidates in offers.items():
        assert len({o['OfferID'] for o in candidates}) == len(candidates)
        kept = []
        for offer in candidates:
            g = gates[mode, offer['OfferID']]
            keep, reason = decide('H2_FailureConditionedPressure', offer['WaveDirection'], offer['TradeDirection'], g['Features'], offer['PVQualified'], g['Context']['Qualified'])
            assert (keep, reason) == (g['Keep'], g['Reason'])
            pressure_cases.append(dict(Input=dict(WaveDirection=offer['WaveDirection'], TradeDirection=offer['TradeDirection'], PriceVolumeQualified=offer['PVQualified'], HistoryQualified=g['Context']['Qualified'],
                Activity=g['Features']['PV30_VolumeActivity'], Efficiency=g['Features']['PV30_DirectionalEfficiency'], FailureSeverity=g['Features']['ConfirmedFailureSeverity5']), Expected=dict(Keep=keep, Reason=reason)))
            decisions.append(dict(g, RequestedFamily=offer['Branch'] != 'AfternoonBear'))
            if keep:
                kept.append(offer)
        full, _ = arbitrate(kept)
        assert full == saved[mode + '|Original'], ('FullArchiveParity', mode)
        requested = [o for o in kept if o['Branch'] != 'AfternoonBear']
        result, audit = arbitrate(requested)
        assert all(t['Branch'] in ['MorningBull', 'AfternoonBull', 'EarlyBearExtension', 'LateBearExtension'] for t in result)
        trades[mode], audits[mode] = result, audit
        for year in range(2022 if mode == 'Bars' else 2024, 2026):
            lo, hi = f'{year}-12-01', f'{year+1}-12-01'
            rows = [t for t in result if lo <= t['Date'] < hi]
            annual.append(dict(Mode=mode, Period=f'Dec{year}-Nov{year+1}', **stats(rows, sorted(d for d in sessions[mode] if lo <= d < hi))))
        for month in sorted({d[:7] for d in sessions[mode]}):
            monthly.append(dict(Mode=mode, Month=month, **stats([t for t in result if t['Date'].startswith(month)])))
        for family, names in [('MorningBull', ['MorningBull']), ('AfternoonBullFade', ['AfternoonBull']), ('AfternoonBearExtension', ['EarlyBearExtension', 'LateBearExtension'])]:
            branches.append(dict(Mode=mode, Family=family, **stats([t for t in result if t['Branch'] in names])))
    for name, value in [('trades', trades), ('capacity', audits), ('decisions', decisions), ('annual', annual), ('monthly', monthly), ('branches', branches)]:
        save(name, value)
    save('policies', dict(Detector='ES.ITI.OriginalAsymmetric.v1', Scope=dict(Root='ES', Horizon='Daily', TickSize=.25, Multiplier=50),
        Policies=[dict(Id='ES.Daily.MorningBull.GuardedEntry.v1', Branches=['MorningBull']),
                  dict(Id='ES.Daily.AfternoonBull.ExtensionFade.v1', Branches=['AfternoonBull']),
                  dict(Id='ES.Daily.AfternoonBear.ExtensionShort.v1', Branches=['EarlyBearExtension', 'LateBearExtension'])],
        Filter='H2_FailureConditionedPressure', LegacyBranchesExcluded=['AfternoonBear']))
    assert round(sum(t['Net'] for t in trades['Ticks']), 2) == 23591.68
    for (mode, clock, month), cutoff in folds.items():
        if clock != 'Bull':
            continue
        history = morning_history[mode] if mode == 'Bars' else [w for w in morning_history['Bars'] if w['Date'] < '2024-12-01'] + morning_history['Ticks']
        history = [w for w in history if cutoff['HistoryStart'] <= w['Date'][:7] < month]
        for field, name, q in [('ATRRatio', 'ATR', .4), ('ReversalEfficiency', 'Eff', .4), ('DCVWAPDistanceT', 'VWAP', .8), ('DCRTHReturnT', 'Open', .8)]:
            quantile_cases.append(dict(Values=[w['Features'][field] for w in history], Quantile=q, Expected=cutoff[name]))
        quantile_cases.append(dict(Values=[w['Signal15']['DownsideT'] for w in history if w['Signal15']], Quantile=.6, Expected=cutoff['Downside']))
    fixture = ROOT / 'test-support/es-daily-three-strategies/core-golden.json'
    fixture.parent.mkdir(parents=True, exist_ok=True)
    fixture.write_text(json.dumps(dict(PressureCases=pressure_cases, GuardCases=guard_cases, QuantileCases=quantile_cases), separators=(',', ':'), allow_nan=False), encoding='utf-8')
    used_sources.append(fixture)
    assemblies = list((ROOT / '.test-results/hmm-year-v1/build-kkt').glob('*.dll'))
    used_sources += assemblies
    save('sources', [dict(Path=str(p.relative_to(ROOT)), SHA256=hashlib.sha256(p.read_bytes()).hexdigest()) for p in used_sources])
    save('verification', dict(Status='Passed',OriginalFullArchiveParity=True, LegacyExcludedBeforeArbitration=True, FilterDecisionsIndependentlyReevaluated=len(decisions), BarTrades=len(trades['Bars']), TickTrades=len(trades['Ticks']), ArchivedAssemblies=len(assemblies), PaidData=False, LiveOrders=False))
    print(json.dumps(annual, indent=2))

if __name__ == '__main__':
    main()
