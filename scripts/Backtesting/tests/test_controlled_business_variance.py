"""Synthetic authoring invariants, without databases, providers or trade claims."""
import datetime as dt
import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location("controlled", Path(__file__).resolve().parents[1] / "Build-ControlledEsDailyFixtures.py")
builder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(builder)


class ControlledVarianceTests(unittest.TestCase):
    def path(self, kind):
        day = dt.date(2026, 11, 4)
        suffix = dt.datetime(2026, 11, 4, 14 if kind == "morning-bull" else 17, 25 if kind == "morning-bull" else 55, tzinfo=dt.timezone.utc)
        end = dt.datetime(2026, 11, 4, 14 if kind == "morning-bull" else 18, 38, tzinfo=dt.timezone.utc)
        return day, suffix, end, list(builder.business_prices(day, suffix, end, kind))

    def test_declared_knots_survive_at_their_exact_original_seconds_and_prices(self):
        for kind in ("morning-bull", "bull-fade", "bear-extension"):
            day, suffix, end, rows = self.path(kind)
            values = dict(rows)
            self.assertEqual(len(rows), int((end - suffix).total_seconds()) - 1)
            for hour, minute, second, price in builder.scenario_knots(kind):
                self.assertEqual(values[dt.datetime.combine(day, dt.time(hour, minute, second), dt.timezone.utc)], price)
            self.assertTrue(all(price > 0 and price * 4 == int(price * 4) for _, price in rows))

    def test_quiet_variance_is_at_most_one_inward_tick_and_does_not_extend_original_segment_extremes(self):
        for kind in ("morning-bull", "bull-fade", "bear-extension"):
            day, _, _, rows = self.path(kind)
            changes = {dt.datetime.combine(day, dt.time(h, m, s), dt.timezone.utc): p for h, m, s, p in builder.scenario_knots(kind) + builder.additional_knots(kind)}
            held, direction = 6000, 1
            for at, price in rows:
                if at in changes:
                    value = changes[at]
                    if value != held:
                        direction = 1 if value > held else -1
                    held = value
                self.assertIn(price, (held, held - direction * .25))

    def test_every_twenty_closed_fifteen_second_and_minute_window_has_variance(self):
        for kind in ("morning-bull", "bull-fade", "bear-extension"):
            _, _, end, rows = self.path(kind)
            for seconds in (15, 60):
                buckets = {}
                for at, price in rows:
                    bucket = int(at.timestamp()) // seconds
                    if (bucket + 1) * seconds <= end.timestamp():
                        buckets[bucket] = price
                closes = list(buckets.values())
                for index in range(19, len(closes)):
                    self.assertGreater(max(closes[index-19:index+1]) - min(closes[index-19:index+1]), 0, (kind, seconds, index))

    def test_unknown_scenario_is_not_silently_authored_as_bearish(self):
        with self.assertRaises(ValueError):
            builder.scenario_knots("unknown")


if __name__ == "__main__":
    unittest.main()
