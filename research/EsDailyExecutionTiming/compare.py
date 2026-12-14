"""Offline execution-timing comparison; no application/broker/provider connections.

Replays all frozen, pre-capacity four-policy opportunities against original raw
trade records. It recomputes exits from each simulated actual fill, then repeats
chronological one-contract arbitration. Trade prints are execution proxies, not
historical bid/ask, order acknowledgements or limit-order-book reconstruction.
"""
from __future__ import annotations

import argparse
import collections
import csv
import hashlib
import json
import math
from pathlib import Path
from datetime import date, datetime, time, timezone
from statistics import NormalDist, mean, stdev
from zoneinfo import ZoneInfo
import numpy as np

REPO = Path(__file__).resolve().parents[2]
SOURCE = REPO/'.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1'
INPUTS = REPO/'.test-results/iti-atr-scaled-transfer-v1'
BEAR_EVENTS = REPO/'.test-results/es-morning-bear-rebound-first-pass-two-raw-years-v1/events.json'
NS = 1_000_000_000
EASTERN = ZoneInfo('America/New_York')
DTYPE = np.dtype([('ns','<i8'),('q','<i4')])
SYMBOL_COST_CENTS = 1250  # one ES quarter-point tick


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def sha(path):
    with Path(path).open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def at(day, hour, minute):
    return int(datetime.combine(date.fromisoformat(day), time(hour,minute), EASTERN).timestamp())*NS


def delay_ns(scenario, offer_id, leg):
    if scenario.get('Variable'):
        # Prespecified distribution, not fitted to trading outcomes or IBKR.
        u=(int.from_bytes(hashlib.sha256((offer_id+'|'+leg).encode()).digest()[:8],'big')+.5)/2**64
        z=NormalDist().inv_cdf(max(1e-12,min(1-1e-12,u)))
        seconds=math.exp(math.log(.100)+math.log(2.5)/NormalDist().inv_cdf(.95)*z)
        return int(round(max(.010,min(1.0,seconds))*NS))
    return int(round(scenario['DelayMs']*1_000_000))


def first_exit(q, entry, last, direction, distance_q, target_q, native_rows,
               cash_drawdown=False, half_cost=0):
    """First trigger, with stop/drawdown before target before cutoff on ties."""
    path=q[entry:last+1].astype(np.int64)
    if cash_drawdown:
        marks=(int(q[entry])-path)*SYMBOL_COST_CENTS-half_cost
        peaks=np.maximum.accumulate(np.maximum(marks,0))
        hits=np.flatnonzero(peaks-marks>=200000)
        stop_reason='Drawdown'
    else:
        best=np.maximum.accumulate(path) if direction>0 else np.minimum.accumulate(path)
        hits=np.flatnonzero(direction*(path-best)<=-distance_q)
        stop_reason='Stop'
    options=[(last,2,'Cutoff')]
    if len(hits):
        options.append((entry+int(hits[0]),0,stop_reason))
    if native_rows is not None:
        ix=int(np.searchsorted(native_rows,entry))
        if ix<len(native_rows) and native_rows[ix]<=last:
            options.append((int(native_rows[ix]),1,'Extension'))
    elif target_q is not None:
        hits=np.flatnonzero(direction*(path-target_q)>=0)
        if len(hits):
            options.append((entry+int(hits[0]),1,'PriceTarget'))
    trigger,_,reason=min(options)
    return trigger,reason


def simulate(offer, tape, native_rows, shortened, scenario):
    ts=tape['ns']; q=tape['q']; base=offer['Trade']; branch=offer['Branch']
    day=offer['Date']; signal=offer['SignalRow']-1
    assert int(ts[signal])==offer['SignalNs']
    entry_delay=delay_ns(scenario,offer['OfferID'],'entry')
    exit_delay=delay_ns(scenario,offer['OfferID'],'exit')
    entry_due=offer['SignalNs']+entry_delay
    entry=max(signal+1,int(np.searchsorted(ts,entry_due,'left')))
    if entry>=len(tape):
        raise ValueError(('No observed trade after opening arrival',day,scenario['Name']))
    direction=offer['TradeDirection']
    cutoff=at(day,12,45) if shortened else at(day,15,55)
    cutoff_row=int(np.searchsorted(ts,cutoff,'left'))
    if cutoff_row>=len(tape):
        raise ValueError(('Missing unchanged session cutoff source',day))
    window_end=at(day,11,0) if branch.startswith('Morning') else at(day,15,0) if branch in ('AfternoonBull','EarlyBearExtension') else at(day,15,45)
    morning_bear=branch=='MorningBearATR10DD2000'
    # Preserve the current research charge, including its existing slippage.
    # Do not additionally move each fill by the already charged slippage ticks.
    fee=int(round(base['Costs']*100)); assert fee%2==0
    target_q=None if morning_bear else int(q[entry])-30 if branch in ('EarlyBearExtension','LateBearExtension') else base['Target']*4
    distance_q=160 if morning_bear else int(round(base['Distance']*4))
    reason=None
    # A marketable order already in flight does not receive a hindsight no-fill
    # because price deteriorated. Simulate its fill and then protection/closure.
    if int(ts[entry])>=window_end or int(ts[entry])>=cutoff:
        reason='ProtectionLateFill'
    elif not morning_bear and direction*(target_q-int(q[entry]))<=0:
        reason='ProtectionTargetPassed'
    if reason:
        trigger=entry
    else:
        trigger,reason=first_exit(q,entry,cutoff_row,direction,distance_q,target_q,
            native_rows if branch in ('MorningBull','MorningBearATR10DD2000') else None,
            cash_drawdown=morning_bear,half_cost=fee//2)
    exit_due=int(ts[trigger])+exit_delay
    exit_row=max(trigger,int(np.searchsorted(ts,exit_due,'left')))
    if exit_row>=len(tape):
        raise ValueError(('No observed trade after closing arrival',day,scenario['Name'],reason))
    values=(q[entry:exit_row+1].astype(np.int64)-int(q[entry]))*direction*SYMBOL_COST_CENTS-fee//2
    gross=int(q[exit_row]-q[entry])*direction*SYMBOL_COST_CENTS
    net=gross-fee
    curve=np.r_[0,values,net]
    peaks=np.maximum.accumulate(curve)
    result=dict(base,OfferID=offer['OfferID'],Branch=branch,Clock=offer['Clock'],
        Scenario=scenario['Name'],EntryRow=entry+1,EntryNs=int(ts[entry]),EntryPrice=int(q[entry])/4,
        ExitRow=exit_row+1,ExitNs=int(ts[exit_row]),ExitPrice=int(q[exit_row])/4,
        ExitTriggerRow=trigger+1,ExitTriggerNs=int(ts[trigger]),ExitTriggerPrice=int(q[trigger])/4,
        EntryRequestedDelayMs=entry_delay/1e6,ExitRequestedDelayMs=exit_delay/1e6,
        EntryObservedDelayMs=(int(ts[entry])-offer['SignalNs'])/1e6,
        ExitObservedDelayMs=(int(ts[exit_row])-int(ts[trigger]))/1e6,
        WorkingTarget=None if target_q is None else target_q/4,
        Direction=direction,Reason=reason,Gross=gross/100,Costs=fee/100,Net=net/100,
        Min=int(curve.min())/100,Max=int(curve.max())/100,
        LocalDrawdown=int((peaks-curve).max())/100,
        ExitOrderInFlightPriceMovePoints=(int(q[exit_row])-int(q[trigger]))/4)
    # Preserve legacy informational Target for the cash-only morning short;
    # the operational target for that policy is explicitly None above.
    result['Target']=base.get('Target') if morning_bear else target_q/4
    return result


def arbitrate(offers, paths):
    grouped=collections.defaultdict(list)
    for offer in offers:
        grouped[(offer['Date'],offer['SignalRow'])].append(offer)
    trades=[]; audit=[]; day=None; busy=-1
    for (d,row),group in sorted(grouped.items()):
        if d!=day:
            day=d;busy=-1
        reason='Busy' if row<busy else 'Conflict' if len(group)>1 else None
        if reason:
            audit.extend(dict(Date=d,OfferID=o['OfferID'],Reason=reason) for o in group)
            continue
        offer=group[0]; trade=paths[offer['OfferID']]
        trades.append(trade);busy=trade['ExitRow']
        audit.append(dict(Date=d,OfferID=offer['OfferID'],Reason='Accepted'))
    return trades,audit


def metrics(trades,days):
    cash=peak=dd=closed_peak=closed_dd=0
    daily=collections.defaultdict(int)
    for i,t in enumerate(trades):
        if i and trades[i-1]['Date']==t['Date']:
            assert trades[i-1]['ExitRow']<=t['SignalRow']
        minimum=int(round(t['Min']*100)); maximum=int(round(t['Max']*100))
        local=int(round(t['LocalDrawdown']*100));net=int(round(t['Net']*100))
        dd=max(dd,peak-cash-minimum,local);peak=max(peak,cash+maximum)
        cash+=net;closed_peak=max(closed_peak,cash);closed_dd=max(closed_dd,closed_peak-cash)
        daily[t['Date']]+=net
    wins=[t for t in trades if t['Net']>0];losses=[t for t in trades if t['Net']<0]
    returns=[daily[d]/100 for d in days];sd=stdev(returns) if len(returns)>1 else 0
    return dict(Trades=len(trades),Gross=round(sum(t['Gross'] for t in trades),2),
        Costs=round(sum(t['Costs'] for t in trades),2),Net=cash/100,
        Wins=len(wins),Losses=len(losses),WinPct=round(100*len(wins)/len(trades),4) if trades else None,
        MaxDrawdown=dd/100,ClosedDrawdown=closed_dd/100,
        ProfitFactor=round(sum(t['Net'] for t in wins)/-sum(t['Net'] for t in losses),4) if losses else None,
        AnnualizedSharpe=round(math.sqrt(252)*mean(returns)/sd,4) if sd else None,
        Exits=dict(collections.Counter(t['Reason'] for t in trades)))


def baseline_check(actual, reference):
    assert len(actual)==len(reference),(len(actual),len(reference))
    keys=['OfferID','Date','Contract','Branch','Clock','SignalRow','SignalNs','DCRow','DCNs',
        'EntryRow','EntryNs','ExitRow','ExitNs','EntryPrice','ExitPrice','Direction','Reason',
        'Gross','Costs','Net','Min','Max','LocalDrawdown','Fraction','Target']
    for a,b in zip(actual,reference):
        for key in keys:
            assert a.get(key)==b.get(key),('BASELINE_MISMATCH',a['OfferID'],key,a.get(key),b.get(key))


def write_csv(path,rows):
    if not rows:return
    fields=list(dict.fromkeys(k for row in rows for k in row))
    with Path(path).open('w',newline='',encoding='utf-8') as f:
        w=csv.DictWriter(f,fieldnames=fields);w.writeheader()
        for row in rows:
            w.writerow({k:json.dumps(v) if isinstance(v,(dict,list)) else v for k,v in row.items()})


def run(output):
    output=Path(output);output.mkdir(parents=True,exist_ok=True)
    if (output/'results.json').exists():raise FileExistsError('Use a new results directory.')
    scenarios=[dict(Name='BaselineNextRecord',DelayMs=0)]+[
        dict(Name=f'Delay{ms}ms',DelayMs=ms) for ms in [50,100,250,500,1000,6000,10500]]+[
        dict(Name='Variable100msP50_250msP95',Variable=True)]
    protocol=dict(ResearchOnly=True,NoPaidData=True,NoLiveOrders=True,NoProductionIntegration=True,
        Period='Dec 2024-Nov 2026, same two raw-tick years and source eligibility as saved baseline',
        SignalPolicy='All 438 original pre-capacity opportunities, guard/H2/ATR gates and training frozen; not just the 428 previously accepted trades.',
        Baseline='Next original record opening; exit trigger record closing. Must exactly reproduce every saved accepted trade and annual metric.',
        Execution='One-lot marketable execution proxy: first observed original trade at/after simulated arrival, preserving row order and positive latency.',
        DelayMeaning='Prespecified total event/signal-to-fill delay on entry, and exit-trigger-to-fill delay on closure. Not measured IBKR broker RTT.',
        Scenarios=scenarios,VariableDistribution='Deterministic SHA256 per opportunity/leg; lognormal p50=100ms p95=250ms, clipped 10-1000ms. No fitting to P&L.',
        SlowScenarios='6s and 10.5s per leg are symmetric stress cases informed by earlier 5.66-10.46s signal-to-order acceptance observations, not measured exit latency.',
        State='Rebase all trails to simulated opening fill; rebase afternoon bearish 7.5-point target; keep DC/signal-based fade target; latch first exit and keep exposure/capacity through closing fill.',
        LateOpening='Already in-flight openings fill then request protective close if window expired or a price target is already passed; do not grant hindsight perfect cancellations.',
        Costs='Unchanged $29.50/$29.48 modeled roundtrip fees+slippage; charged once. Morning bearish research marks subtract half this charge before applying peak drawdown.',
        Capacity='One ES, including opening/closing in-flight intervals; chronological re-arbitration; conflict reject; no same-wave retry; release at simulated closing fill, without an additional settlement delay.',
        Limits='Raw trade prices, not bid/ask or order-book fills. No queue/partial-fill model, depth-dependent spread, measured IBKR timings, or calibrated correlation between volatility and latency.',
        NotRetuned=True)
    (output/'protocol.json').write_text(json.dumps(protocol,indent=2))
    offers=read(SOURCE/'offers.json');reference=read(SOURCE/'trades.json')['PlusMorningBear']
    assert len(offers)==438 and len(reference)==428 and all(o['Trade'] is not None for o in offers)
    plans=[p for p in read(INPUTS/'plans.json') if p.get('Raw')]
    by_date=collections.defaultdict(list)
    for o in offers:by_date[o['Date']].append(o)
    all_paths={s['Name']:{} for s in scenarios};eligible=set();sources=[]
    bear_events=read(BEAR_EVENTS)
    for i,p in enumerate(plans):
        d=p['Date'];path=Path(p['Output'])
        assert path.stat().st_size%12==0
        tape=np.memmap(path,dtype=DTYPE,mode='r')
        assert len(tape)>0 and np.all(tape['ns'][1:]>=tape['ns'][:-1])
        digest=sha(path)
        if p.get('InputSha256'):assert digest==p['InputSha256']
        sources.append(dict(Date=d,Path=str(path),Rows=len(tape),Sha256=digest))
        part=read(INPUTS/'extracted'/f'{p["Key"]}.json')
        eligible.update(x['Date'] for x in part['Sessions'] if x['Eligible'])
        if by_date[d]:
            native=read(INPUTS/'native'/f'{p["Key"]}.json')
            bull=np.array(sorted(e['Row']-1 for e in native['Events'] if e['Clock']=='Bull' and e['CanonicalEvent']==3 and e['Direction']==1),dtype=np.int64)
            bear=np.array(sorted(e['Row']-1 for e in bear_events.get(d,[]) if e['CanonicalEvent']==3 and e['Direction']==-1),dtype=np.int64)
            for o in by_date[d]:
                assert int(tape['ns'][o['SignalRow']-1])==o['SignalNs']
                ext=bear if o['Branch']=='MorningBearATR10DD2000' else bull
                for s in scenarios:
                    all_paths[s['Name']][o['OfferID']]=simulate(o,tape,ext,p['Calendar'][d],s)
        del tape
        if (i+1)%50==0:print(f'Replayed {i+1}/{len(plans)} source days through {d}',flush=True)
    accepted={};audits={}
    for s in scenarios:
        name=s['Name'];accepted[name],audits[name]=arbitrate(offers,all_paths[name])
    baseline_check(accepted['BaselineNextRecord'],reference)
    saved=[x for x in read(SOURCE/'results.json')['Annual'] if x['Portfolio']=='PlusMorningBear']
    annual=[];monthly=[];branches=[];timings=[];changes=[]
    periods=[('2024-12-01','2025-12-01','Dec2024-Nov2025'),('2025-12-01','2026-12-01','Dec2025-Nov2026'),('2024-12-01','2026-12-01','Both')]
    branch_kind=lambda b:'AfternoonBearExtension' if b in ('EarlyBearExtension','LateBearExtension') else 'MorningBear' if b=='MorningBearATR10DD2000' else 'AfternoonBullFade' if b=='AfternoonBull' else b
    for s in scenarios:
        name=s['Name'];tt=accepted[name]
        for lo,hi,label in periods:
            selected=[t for t in tt if lo<=t['Date']<hi];days=sorted(d for d in eligible if lo<=d<hi)
            row=dict(Scenario=name,Period=label,**metrics(selected,days));annual.append(row)
            if name=='BaselineNextRecord':
                old=next(x for x in saved if x['Period']==label)
                for key in ['Trades','Gross','Costs','Net','WinPct','MaxDrawdown','ClosedDrawdown','ProfitFactor','AnnualizedSharpe','Exits']:
                    assert row[key]==old[key],('BASELINE_METRIC',label,key,row[key],old[key])
            for kind in ['MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension']:
                subset=[t for t in selected if branch_kind(t['Branch'])==kind]
                branches.append(dict(Scenario=name,Period=label,Strategy=kind,**metrics(subset,days)))
        for month in sorted({d[:7] for d in eligible}):
            monthly.append(dict(Scenario=name,Month=month,**metrics([t for t in tt if t['Date'].startswith(month)],sorted(d for d in eligible if d.startswith(month)))))
        for leg in ['Entry','Exit']:
            a=np.array([t[leg+'ObservedDelayMs'] for t in tt])
            timings.append(dict(Scenario=name,Leg=leg,ObservedMedianMs=float(np.median(a)),ObservedP95Ms=float(np.percentile(a,95)),ObservedMaxMs=float(a.max())))
        base={t['OfferID']:t for t in accepted['BaselineNextRecord']};new={t['OfferID']:t for t in tt}
        for oid in sorted(base.keys()|new.keys()):
            a=base.get(oid);b=new.get(oid);t=b or a
            changes.append(dict(Scenario=name,Date=t['Date'],OfferID=oid,Strategy=branch_kind(t['Branch']),
                Status='Added' if a is None else 'Removed' if b is None else 'Retained',
                BaselineNet=None if a is None else a['Net'],DelayedNet=None if b is None else b['Net'],
                NetChange=round((b['Net'] if b else 0)-(a['Net'] if a else 0),2),
                BaselineExit=None if a is None else a['Reason'],DelayedExit=None if b is None else b['Reason']))
    checks=dict(Status='Passed',ExactBaselineTrades=len(reference),ExactBaselineFieldComparison=True,
        ExactBaselineAnnualMetrics=True,InputDays=len(plans),EligibleScoringDays=len(eligible),
        RawRecords=sum(x['Rows'] for x in sources),OpportunityCount=len(offers),
        ScenarioCount=len(scenarios),NoOverlapAllScenarios=True,
        Sources={'Offers':sha(SOURCE/'offers.json'),'ReferenceTrades':sha(SOURCE/'trades.json'),
                 'Plan':sha(INPUTS/'plans.json'),'BearEvents':sha(BEAR_EVENTS)},OriginalInputHashes=sources)
    (output/'verification.json').write_text(json.dumps(checks,indent=2))
    results=dict(Annual=annual,Monthly=monthly,ByStrategy=branches,ObservedTimings=timings,
        CapacityCounts={n:dict(collections.Counter(x['Reason'] for x in a)) for n,a in audits.items()})
    (output/'results.json').write_text(json.dumps(results,indent=2))
    (output/'trades.json').write_text(json.dumps(accepted,indent=2))
    (output/'capacity.json').write_text(json.dumps(audits,indent=2))
    for name,rows in [('annual',annual),('monthly',monthly),('by-strategy',branches),('timings',timings),('trade-changes',changes)]:
        write_csv(output/f'{name}.csv',rows)
    print(json.dumps({'Verification':{k:v for k,v in checks.items() if k not in ('OriginalInputHashes','Sources')},'Annual':annual},indent=2),flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--output',required=True)
    run(parser.parse_args().output)
