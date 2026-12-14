import importlib.util
import io
from pathlib import Path
import unittest
from unittest.mock import patch
from decimal import Decimal
import datetime as dt

spec = importlib.util.spec_from_file_location('recovery', Path(__file__).with_name('Recover-EsDailyHistory.py'))
recovery = importlib.util.module_from_spec(spec)
spec.loader.exec_module(recovery)


class RecoveryEvidenceTests(unittest.TestCase):
    def test_only_exact_zero_cost_is_authorized(self):
        for value in (b'0', b'0.0000'):
            with patch.object(recovery, 'request', return_value=io.BytesIO(value)):
                self.assertEqual(Decimal(recovery.zero_cost({})), 0)
        for value in (b'0.000001', b'-1', b'NaN', b'Infinity'):
            with patch.object(recovery, 'request', return_value=io.BytesIO(value)):
                with self.assertRaises(RuntimeError):
                    recovery.zero_cost({})

    def test_trade_conversion_retains_nanoseconds_price_size_and_sequence(self):
        row = dict(ts_event='1796662800123456789', ts_recv='1796662800123467890', price='6875.25',
                   size='3', instrument_id='10252', action='T', sequence='774401')
        self.assertEqual(recovery.canonical(row), (1796662800123456789,1796662800123467890,Decimal('6875.25'),3,10252,'T',774401))
        row['action'] = 'A'
        with self.assertRaises(ValueError):
            recovery.canonical(row)

    def test_warmup_uses_real_trade_extremes_and_actual_first_last_timestamps(self):
        step = recovery.FIVE_MINUTES
        tape = [(step+7,0,Decimal('10'),1,1,'T',1), (step+15,0,Decimal('12'),2,1,'T',2),
                (step+19,0,Decimal('9'),1,1,'T',3), (step+28,0,Decimal('11'),1,1,'T',4),
                (3*step+1,0,Decimal('13'),1,1,'T',5)]
        result = recovery.bars(tape)
        self.assertEqual(result, [[step,2*step,Decimal('10'),Decimal('12'),Decimal('9'),Decimal('11'),step+7,step+28],
                                  [3*step,4*step,Decimal('13'),Decimal('13'),Decimal('13'),Decimal('13'),3*step+1,3*step+1]])
        self.assertEqual(len(result), 2, 'No invented empty bars across a source gap')

    def test_eastern_session_bounds_preserve_dst_and_nanosecond_roundtrip(self):
        self.assertEqual(recovery.stamp(recovery.utc_ns(dt.date(2026,12,6),18)), '2026-12-06T23:00:00.000000000Z')
        self.assertEqual(recovery.stamp(recovery.utc_ns(dt.date(2026,7,6),18)), '2026-07-06T22:00:00.000000000Z')
        self.assertEqual(recovery.stamp(1796662800123456789)[-11:], '.123456789Z')


if __name__ == '__main__':
    unittest.main()
