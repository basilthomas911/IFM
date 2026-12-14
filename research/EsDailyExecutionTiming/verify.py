"""Independent raw-path, first-arrival, exit-causality and account-curve audit.

Does not import the comparison engine or use its monitoring/arbitration helpers.
"""
from pathlib import Path
from datetime import datetime,date,time
from zoneinfo import ZoneInfo
import argparse
import collections
import json
import numpy as np

ROOT=Path(__file__).resolve().parents[2]
INPUT=ROOT/'.test-results/iti-atr-scaled-transfer-v1'
SOURCE=ROOT/'.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1'
NS=10**9;Z=ZoneInfo('America/New_York')


def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))


def wall(d,h,m):return int(datetime.combine(date.fromisoformat(d),time(h,m),Z).timestamp())*NS


def verify(output):
    output=Path(output);trades=read(output/'trades.json');results=read(output/'results.json')
    scenarios={x['Name']:x for x in read(output/'protocol.json')['Scenarios']}
    offers=read(SOURCE/'offers.json');om={o['OfferID']:o for o in offers}
    original=read(SOURCE/'trades.json')['PlusMorningBear']
    plans={p['Date']:p for p in read(INPUT/'plans.json') if p.get('Raw')}
    bear=read(ROOT/'.test-results/es-morning-bear-rebound-first-pass-two-raw-years-v1/events.json')
    grouped=collections.defaultdict(list)
    for name,tt in trades.items():
        for t in tt:grouped[t['Date']].append((name,t))
    path_summary={};checks=0;protections=0;late_fills=0
    for d,rows in sorted(grouped.items()):
        p=plans[d];a=np.memmap(p['Output'],dtype=[('ns','<i8'),('q','<i4')],mode='r')
        ts=a['ns'];q=a['q'];native=read(INPUT/'native'/f'{p["Key"]}.json')
        up=sorted(e['Row']-1 for e in native['Events'] if e['Clock']=='Bull' and e['CanonicalEvent']==3 and e['Direction']==1)
        down=sorted(e['Row']-1 for e in bear.get(d,[]) if e['CanonicalEvent']==3 and e['Direction']==-1)
        cutoff=wall(d,12,45) if p['Calendar'][d] else wall(d,15,55)
        last=int(np.searchsorted(ts,cutoff))
        for name,t in rows:
            o=om[t['OfferID']];base=o['Trade'];sg=o['TradeDirection'];b=o['Branch']
            cash=b=='MorningBearATR10DD2000'
            signal=o['SignalRow']-1;entry=t['EntryRow']-1;trigger=t['ExitTriggerRow']-1;close=t['ExitRow']-1
            entry_due=o['SignalNs']+round(t['EntryRequestedDelayMs']*10**6)
            close_due=t['ExitTriggerNs']+round(t['ExitRequestedDelayMs']*10**6)
            assert entry==max(signal+1,int(np.searchsorted(ts,entry_due)))
            assert close==max(trigger,int(np.searchsorted(ts,close_due)))
            assert signal<entry<=trigger<=close
            assert t['EntryNs']==int(ts[entry]) and t['ExitNs']==int(ts[close])
            assert t['ExitTriggerNs']==int(ts[trigger])
            assert t['EntryPrice']==int(q[entry])/4 and t['ExitPrice']==int(q[close])/4
            if 'DelayMs' in scenarios[name]:
                assert t['EntryRequestedDelayMs']==t['ExitRequestedDelayMs']==scenarios[name]['DelayMs']
            else:
                assert 10<=t['EntryRequestedDelayMs']<=1000 and 10<=t['ExitRequestedDelayMs']<=1000
            assert t['EntryObservedDelayMs']>=t['EntryRequestedDelayMs']
            assert t['ExitObservedDelayMs']>=t['ExitRequestedDelayMs']
            target=None if cash else int(q[entry])-30 if b in ('EarlyBearExtension','LateBearExtension') else base['Target']*4
            assert t['WorkingTarget']==(None if target is None else target/4)
            end=wall(d,11,0) if b.startswith('Morning') else wall(d,15,0) if b in ('AfternoonBull','EarlyBearExtension') else wall(d,15,45)
            fee=round(base['Costs']*100)
            late=int(ts[entry])>=min(end,cutoff)
            passed=not cash and sg*(target-int(q[entry]))<=0
            if late or passed:
                protections+=1;late_fills+=late
                assert trigger==entry
                assert t['Reason']==('ProtectionLateFill' if late else 'ProtectionTargetPassed')
            else:
                # Independently express protection as deterioration in signed
                # marked equity, rather than the runner's price-extreme stops.
                move=(q[entry:last+1].astype(np.int64)-int(q[entry]))*sg*1250
                half=fee//2
                if cash:
                    marked=move-half
                    loss=np.maximum.accumulate(np.r_[0,marked])[1:]-marked
                    bound=200000;stop_reason='Drawdown'
                else:
                    loss=np.maximum.accumulate(move)-move
                    bound=round(base['Distance']*4)*1250;stop_reason='Stop'
                hit=np.flatnonzero(loss>=bound)
                options=[(last,2,'Cutoff')]
                if len(hit):options.append((entry+int(hit[0]),0,stop_reason))
                if b in ('MorningBull','MorningBearATR10DD2000'):
                    ee=next((row for row in (down if cash else up) if entry<=row<=last),None)
                    if ee is not None:options.append((ee,1,'Extension'))
                else:
                    hit=np.flatnonzero(sg*(q[entry:last+1].astype(np.int64)-target)>=0)
                    if len(hit):options.append((entry+int(hit[0]),1,'PriceTarget'))
                expected,_,reason=min(options)
                assert (trigger,t['Reason'])==(expected,reason),(name,t['OfferID'],'first trigger')
            gross=(q[entry:close+1].astype(np.int64)-int(q[entry]))*sg*1250
            net=int(gross[-1])-fee
            curve=np.r_[0,gross-fee//2,net]
            local=int((np.maximum.accumulate(curve)-curve).max())
            assert (int(gross[-1]),fee,net)==tuple(round(t[k]*100) for k in ['Gross','Costs','Net'])
            assert (int(curve.min()),int(curve.max()),local)==tuple(round(t[k]*100) for k in ['Min','Max','LocalDrawdown'])
            path_summary[(name,t['OfferID'])]=(int(curve.min()),int(curve.max()),local,net)
            checks+=1
        del a

    # Independent event queue for capacity, including both in-flight legs.
    outcomes={}
    offered=collections.defaultdict(list)
    for o in offers:offered[(o['Date'],o['SignalRow'])].append(o['OfferID'])
    for name,tt in trades.items():
        actual={t['OfferID']:t for t in tt};expected=[];day=None;release=None
        for (d,row),ids in sorted(offered.items()):
            if day!=d:day=d;release=None
            if release is not None and row>=release:release=None
            if release is not None or len(ids)!=1:continue
            oid=ids[0]
            assert oid in actual,(name,oid,'unexpected omitted free-capacity signal')
            expected.append(oid);release=actual[oid]['ExitRow']
        assert expected==[t['OfferID'] for t in tt]
        outcomes[name]=len(tt)
    assert len(original)==len(trades['BaselineNextRecord'])==428
    for a,b in zip(trades['BaselineNextRecord'],original):
        for k in ['OfferID','EntryRow','ExitRow','EntryNs','ExitNs','EntryPrice','ExitPrice','Reason','Gross','Costs','Net','Min','Max','LocalDrawdown']:
            assert a[k]==b[k],('baseline',k,a['OfferID'])

    def account(name,tt):
        total=highest=drawdown=0
        for t in tt:
            lo,hi,local,net=path_summary[(name,t['OfferID'])]
            drawdown=max(drawdown,highest-(total+lo),local)
            highest=max(highest,total+hi);total+=net
        return total/100,drawdown/100
    groups=0
    for row in results['Annual']:
        name=row['Scenario'];lo,hi=('2024-12-01','2025-12-01') if row['Period']=='Dec2024-Nov2025' else ('2025-12-01','2026-12-01') if row['Period']=='Dec2025-Nov2026' else ('2024-12-01','2026-12-01')
        tt=[t for t in trades[name] if lo<=t['Date']<hi]
        assert account(name,tt)==(row['Net'],row['MaxDrawdown']);groups+=1
    for row in results['Monthly']:
        name=row['Scenario'];tt=[t for t in trades[name] if t['Date'].startswith(row['Month'])]
        assert account(name,tt)==(row['Net'],row['MaxDrawdown']);groups+=1
    report=dict(Status='Passed',IndependentTradePaths=checks,IndependentAccountCurveGroups=groups,
        ScenarioTradeCounts=outcomes,FirstArrivalAndExitTriggersVerified=True,
        PendingOrderCapacityVerified=True,ExactOriginalBaseline=True,
        FilledThenProtectedCases=protections,LateFillProtectionCases=late_fills)
    (output/'independent-verification.json').write_text(json.dumps(report,indent=2))
    print(json.dumps(report,indent=2))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--output',required=True)
    verify(p.parse_args().output)
