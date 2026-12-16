import copy,datetime as dt,importlib.util,unittest
from pathlib import Path
D=Path(__file__).resolve().parents[1]
def load(name,file):
    s=importlib.util.spec_from_file_location(name,D/file);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
V=load('pressure','Verify-QualifiedPressure.py');B=load('fixtures','Build-ControlledEsDailyFixtures.py')

def fixture(bull):
    start=dt.datetime(2026,11,4,18,tzinfo=B.UTC);end=start+dt.timedelta(minutes=35);signal=B.ns(start+dt.timedelta(minutes=33))
    kind='afternoon-'+('bull-fade'if bull else 'bear-extension')+'-profit'
    frames=[dict(eventns=B.ns(at),price=price,size=10)for at,price in B.business_prices(start.date(),start,end,kind)if B.ns(at)<=signal]
    actual=V.calculate(frames,signal,1 if bull else -1)
    pressure=dict(qualified=True,historyqualified=True,coverageseconds=1800,maximumsourcens=signal,
        activity=1,efficiency=actual['efficiency'],gapvolumeshare=0,failureseverity=.41935483870967744 if bull else .7368421052631579)
    return dict(signalns=signal,wavedirection=1 if bull else -1,tradedirection=-1,pressure=pressure,
        reason='BaselineOutsideFailureState'if bull else 'BaselinePressureCompatible'),frames

class Tests(unittest.TestCase):
    def test_prior_session_context_is_recomputed_without_future_or_unresolved_waves(self):
        fixture=dict(valuedate='2026-11-04',entries=[dict(key='2026-11-0'+str(i),result=dict(summary=dict(date='2026-11-0'+str(i),eligible=True,
            waves=[dict(clock=1,direction=-1,resolved=True,reachedextension=False),dict(clock=1,direction=-1,resolved=False,reachedextension=True)])))for i in range(1,4)])
        for day in ['2026-10-29','2026-10-30']:
            fixture['entries'].append(dict(key=day,result=dict(summary=dict(date=day,eligible=True,waves=[dict(clock=1,direction=-1,resolved=True,reachedextension=False)]))))
        fixture['entries'].append(dict(key='2026-11-04',result=dict(summary=dict(date='2026-11-04',eligible=True,waves=[]))))
        d,_=globals()['fixture'](False);d['pressure']['failureseverity']=1
        result=V.verify_history_context(d,fixture);self.assertEqual(5,result['PriorResolvedWaves']);self.assertEqual(5,result['PriorFailedWaves'])
        d['pressure']['failureseverity']=.5
        with self.assertRaises(ValueError):V.verify_history_context(d,fixture)
    def test_full_original_baseline_and_genuine_context_have_no_fallback(self):
        for bull in [True,False]:
            d,frames=fixture(bull);actual=V.calculate(frames,d['signalns'],d['wavedirection'])
            self.assertEqual(1800,actual['baselinebars']);self.assertEqual(1800,actual['coverage']);self.assertEqual(1,actual['activity'])
            self.assertEqual(0,actual['efficiency'])if bull else self.assertGreater(actual['efficiency'],.1)
            self.assertTrue(V.verify(d,frames)['QualifiedPressureSourceVerified'])
    def test_shortened_missing_or_tampered_pressure_history_fails(self):
        faults=['short','qualified','context','fallback','activity','efficiency','gap','future','zero-volume']
        for bull in [True,False]:
            for fault in faults:
                with self.subTest(bull=bull,fault=fault):
                    d,frames=fixture(bull)
                    if fault=='short':frames=frames[-600:]
                    if fault=='qualified':d['pressure']['qualified']=False
                    if fault=='context':d['pressure']['historyqualified']=False
                    if fault=='fallback':d['reason']='BaselineFallbackUnqualifiedPV'
                    if fault=='activity':d['pressure']['activity']=.9
                    if fault=='efficiency':d['pressure']['efficiency']+=.1
                    if fault=='gap':d['pressure']['gapvolumeshare']=.1
                    if fault=='future':d['pressure']['maximumsourcens']+=1
                    if fault=='zero-volume':
                        for frame in frames:frame['size']=0
                    with self.assertRaises(ValueError):V.verify(d,frames)
    def test_new_signal_price_is_not_used_as_a_completed_second_close(self):
        d,frames=fixture(False);before=V.calculate(frames,d['signalns'],-1)
        frames[-1]['price']=9000
        self.assertEqual(before,V.calculate(frames,d['signalns'],-1))

if __name__=='__main__':unittest.main()
