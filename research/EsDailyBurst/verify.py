"""Independently audit every measured ordinal, count, journal hash and policy signal."""
import json, pathlib, math, hashlib
import numpy as np
ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.test-results/es-four-strategy-bursts-20261212'
selection=json.loads((OUT/'selection.json').read_text())
plans=json.loads((ROOT/'.test-results/iti-atr-scaled-transfer-v1/plans.json').read_text())
summary=[]
for sample in selection:
    p=next(p for p in plans if p['Key']==sample['Key'])
    a=np.memmap(p['Output'],dtype=[('ns','<i8'),('p','<i4')],mode='r')
    lo,hi=np.searchsorted(a['ns'],[sample['StartNs'],sample['EndNs']])
    seed=json.loads((OUT/sample['Label']/'checkpoint.json').read_text())
    assert seed['Eligible'] and not seed['State']['Activation']['CaptureOnly']
    hashes=set()
    for mode in ['Calculation-Unpaced','Calculation-RecordedCadence','WalAndCalculation-Unpaced','WalAndCalculation-RecordedCadence']:
        r=json.loads((OUT/sample['Label']/mode/'results.json').read_text());m=r['Metrics']
        hashes.add(r['FinalStateHash'])
        assert r['Frames']==r['Processed']==len(m)==hi-lo
        assert r['MorningBearEnabled'] and r['FinalBacklog']==0 and r['StateEqual']
        assert [x['Row'] for x in m]==list(range(int(lo)+1,int(hi)+1))
        assert [x['EventNs'] for x in m]==list(a['ns'][lo:hi])
        assert [x['Ordinal'] for x in m]==list(range(r['PrefixLastOrdinal']+1,r['PrefixLastOrdinal']+1+len(m)))
        assert all(math.isfinite(x['ServiceUs']) and x['ServiceUs']>=0 for x in m)
        assert all(x['Missing']==0 for x in [r])
        if mode.startswith('Wal'): assert r['Recovered']==len(m) and r['RecoveryHash']==r['FinalStateHash']
        if sample.get('ExpectedPolicy'):
            policy={'MorningBull':'ES.Daily.MorningBull.GuardedEntry.v1',
                'MorningBearATR10DD2000':'ES.Daily.MorningBear.ATR10.Drawdown2000.v1',
                'AfternoonBull':'ES.Daily.AfternoonBull.ExtensionFade.v1',
                'EarlyBearExtension':'ES.Daily.AfternoonBear.ExtensionShort.v1'}[sample['ExpectedPolicy']]
            assert any(c['Accepted'] and c['Policy']==policy for c in r['Candidates']),sample
        summary.append({k:r[k] for k in ['Mode','Frames','WallMs','SustainedTicksPerSecond','MaxBacklog','DrainMs','ServiceUs','QueueUs','AdmissionLagUs','DurableWaitUs','CaptureToDoneUs','DueToDoneUs']}|{'Label':sample['Label']})
    assert len(hashes)==1
    del a
combined={}
for mode in sorted(set(r['Mode'] for r in summary)):
    rows=[r for r in summary if r['Mode']==mode]
    metrics=[x for r in rows for x in json.loads((OUT/r['Label']/mode/'results.json').read_text())['Metrics']]
    def dist(key):
        a=np.array([m[key] for m in metrics]);return dict(zip(['P50','P95','P99','Max'],map(float,np.quantile(a,[.5,.95,.99,1]))))
    combined[mode]={'Frames':len(metrics),'ServiceUs':dist('ServiceUs'),'QueueUs':dist('QueueUs'),
        'DurableWaitUs':dist('DurableWaitUs'),'CaptureToDoneUs':dist('CaptureToDoneUs'),'DueToDoneUs':dist('DueToDoneUs'),
        'AdmissionLagUs':dist('AdmissionUs'),'MaxBacklog':max(r['MaxBacklog'] for r in rows),'MaxDrainMs':max(r['DrainMs'] for r in rows),
        'ObservedTicksPerWallSecond':sum(r['Frames'] for r in rows)/(sum(r['WallMs'] for r in rows)/1000)}
verification={'Status':'Passed','Samples':len(selection),'Runs':len(summary),'DistinctSourceTicks':sum(r['Frames'] for r in summary if r['Mode']=='Calculation-Unpaced'),
    'MeasuredDeliveries':sum(r['Frames'] for r in summary),'Missing':0,'Reordered':0,'FinalBacklog':0,'Combined':combined,'RunsDetail':summary}
(OUT/'verification.json').write_text(json.dumps(verification,indent=2))
print(json.dumps({k:v for k,v in verification.items() if k!='RunsDetail'},indent=2))

# Highest recorded second for the isolated full intake/actor load test.
sample=max((s for s in selection if s.get('PeakTrades')),key=lambda s:s['PeakTrades'])
p=next(p for p in plans if p['Key']==sample['Key'])
a=np.memmap(p['Output'],dtype=[('ns','<i8'),('p','<i4')],mode='r')
lo,hi=np.searchsorted(a['ns'],[sample['PeakSecond']*10**9,(sample['PeakSecond']+1)*10**9])
vm=json.loads((ROOT/'.test-results/iti-morning-entry-condition-v1/volume-inputs.json').read_text())
v=np.memmap(next(x['Path'] for x in vm if x['Contract']==p['Contract']),dtype=[('ns','<i8'),('p','<i4'),('size','<u4')],mode='r')
base=int(np.searchsorted(v['ns'],p['SessionStartNs']))
assert np.array_equal(a['ns'][lo:hi],v['ns'][base+lo:base+hi])
assert np.array_equal(a['p'][lo:hi],v['p'][base+lo:base+hi])
ticks=[dict(EventNs=int(a['ns'][i]),Price=float(a['p'][i])/4,Size=int(v['size'][base+i]),OriginalRow=i+1) for i in range(int(lo),int(hi))]
assert len(ticks)==1732
(OUT/'actor-source.json').write_text(json.dumps(ticks))

if (OUT/'actor-results.json').exists():
    actor=json.loads((OUT/'actor-results.json').read_text())
    assert actor['Sources']==actor['CheckedFrames']==len(ticks)
    assert [m['Ordinal'] for m in actor['Metrics']]==list(range(2,len(ticks)+2))
    assert [m['OriginalRow'] for m in actor['Metrics']]==[t['OriginalRow'] for t in ticks]
    assert actor['Missing']==actor['Reordered']==actor['DuplicateDeliveries']==0
    def d(key): return dict(zip(['P50','P95','P99','Max'],map(float,np.quantile([m[key] for m in actor['Metrics']],[.5,.95,.99,1]))))
    report={k:actor[k] for k in ['Status','Boundary','Protocol','Sources','WallMs','ProducerMs','DrainMs','Missing','Reordered','DuplicateDeliveries']}
    report['MaxObservedBacklog']=max(x['Pending'] for x in actor['Backlog'])
    report['FinalObservedBacklog']=actor['Backlog'][-1]['Pending']
    report['DistributionsMs']={k:d(k) for k in ['BatchAdmissionMs','InputDurabilityMs','IntakeToCommittedMs','DueToCommittedMs']}
    (OUT/'actor-summary.json').write_text(json.dumps(report,indent=2))
    print('ACTOR',json.dumps(report,indent=2))
