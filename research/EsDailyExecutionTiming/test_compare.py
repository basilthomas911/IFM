"""Hand-calculated sequencing cases, independent of the historical outcomes."""
import unittest
import numpy as np
from compare import DTYPE, NS, at, simulate, first_exit, arbitrate, delay_ns


DAY='2025-02-03'


def tape(offsets,prices,hour=14):
    start=at(DAY,hour,0)
    times=[start+int(round(s*NS)) for s in offsets]+[at(DAY,15,55),at(DAY,15,56)]
    values=prices+[prices[-1],prices[-1]]
    a=np.zeros(len(times),dtype=DTYPE)
    a['ns']=times;a['q']=[int(p*4) for p in values]
    return a


def offer(a,branch='AfternoonBull',target=95,direction=-1):
    return dict(OfferID='hand-checked',Date=DAY,Branch=branch,Clock='Bull',
        SignalRow=1,SignalNs=int(a['ns'][0]),TradeDirection=direction,
        Trade=dict(Date=DAY,Contract='ES20250321',Distance=10,Target=target,Costs=29.50,
            SignalRow=1,SignalNs=int(a['ns'][0]),Fraction=None,Threshold=10))


def scenario(ms):return dict(Name=f'{ms}ms',DelayMs=ms)


class SequencingTests(unittest.TestCase):
    def test_zero_delay_entry_is_next_record_even_with_identical_timestamps(self):
        a=tape([0,0,.05,.1,.15,.2,.3],[100,100,101,96,94,95,97])
        r=simulate(offer(a),a,np.array([],dtype=np.int64),False,scenario(0))
        self.assertEqual((r['EntryRow'],r['EntryObservedDelayMs']),(2,0))
        self.assertEqual((r['ExitRow'],r['Gross'],r['Net']),(5,300,270.5))

    def test_exit_order_remains_latched_while_price_rebounds_before_fill(self):
        a=tape([0,0,.05,.1,.15,.2,.3],[100,100,101,96,94,95,97])
        r=simulate(offer(a),a,np.array([],dtype=np.int64),False,scenario(100))
        self.assertEqual((r['EntryRow'],r['ExitTriggerRow'],r['ExitRow']),(4,5,7))
        self.assertEqual((r['EntryPrice'],r['ExitPrice'],r['Reason']),(96,97,'PriceTarget'))
        self.assertEqual(r['Net'],-79.5)

    def test_afternoon_bear_target_is_rebased_to_delayed_actual_fill(self):
        a=tape([0,0,.05,.1,.2,.3,.4,.6],[100,100,99,98,92,91,90,89])
        o=offer(a,'EarlyBearExtension',92.5);o['Trade']['Distance']=15
        r=simulate(o,a,np.array([],dtype=np.int64),False,scenario(100))
        self.assertEqual(r['WorkingTarget'],90.5)
        self.assertEqual((r['ExitTriggerRow'],r['ExitRow'],r['Gross']),(7,8,450))

    def test_cash_drawdown_restarts_from_actual_fill_and_retains_zero_peak_floor(self):
        a=tape([0,0,.05,.1,.2,.3,.4,.5,.6],[100,100,99,98,96,100,130,136,137],hour=10)
        o=offer(a,'MorningBearATR10DD2000',80)
        r=simulate(o,a,np.array([],dtype=np.int64),False,scenario(100))
        self.assertIsNone(r['WorkingTarget'])
        self.assertEqual((r['EntryPrice'],r['ExitTriggerPrice'],r['ExitPrice']),(98,136,137))
        self.assertEqual((r['Reason'],r['Gross'],r['Net']),('Drawdown',-1950,-1979.5))

    def test_passed_target_is_filled_then_protected_not_hindsight_no_fill(self):
        a=tape([0,0,.1,.2],[100,100,94,93])
        r=simulate(offer(a),a,np.array([],dtype=np.int64),False,scenario(100))
        self.assertEqual((r['EntryPrice'],r['ExitPrice']),(94,93))
        self.assertEqual(r['Reason'],'ProtectionTargetPassed')
        self.assertEqual(r['Net'],20.5)

    def test_native_event_before_entry_is_not_retroactively_used(self):
        a=tape([0,0,.05,.1,.2,.3,.4],[100,100,101,100,101,102,101],hour=10)
        o=offer(a,'MorningBull',120,direction=1)
        r=simulate(o,a,np.array([2,5]),False,scenario(100))
        self.assertEqual((r['EntryRow'],r['ExitTriggerRow'],r['ExitRow']),(4,6,7))
        self.assertEqual(r['Reason'],'Extension')

    def test_stop_has_priority_over_extension_on_same_record(self):
        q=np.array([400,400,360],dtype=np.int32)
        self.assertEqual(first_exit(q,1,2,1,40,500,np.array([2])),(2,'Stop'))

    def test_pending_close_holds_capacity_until_actual_exit_row(self):
        offers=[dict(Date=DAY,SignalRow=r,OfferID=n) for r,n in [(1,'a'),(9,'b'),(10,'c')]]
        paths={n:dict(Date=DAY,SignalRow=r,ExitRow=x,OfferID=n) for n,r,x in [('a',1,10),('b',9,12),('c',10,13)]}
        chosen,audit=arbitrate(offers,paths)
        self.assertEqual([x['OfferID'] for x in chosen],['a','c'])
        self.assertEqual(audit[1]['Reason'],'Busy')

    def test_simultaneous_candidates_conflict_instead_of_imposing_a_new_priority(self):
        offers=[dict(Date=DAY,SignalRow=1,OfferID=n) for n in ['a','b']]
        chosen,audit=arbitrate(offers,{})
        self.assertEqual(chosen,[])
        self.assertEqual([x['Reason'] for x in audit],['Conflict','Conflict'])

    def test_variable_latency_is_prespecified_deterministic_and_bounded(self):
        s=dict(Variable=True)
        a=delay_ns(s,'x','entry')
        self.assertEqual(a,delay_ns(s,'x','entry'))
        self.assertTrue(10_000_000<=a<=1_000_000_000)
        self.assertNotEqual(a,delay_ns(s,'x','exit'))


if __name__=='__main__':unittest.main()
