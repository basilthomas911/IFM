import importlib.util
from datetime import date, datetime, timezone
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("vx_companion", Path(__file__).resolve().parents[1] / "Prepare-ReplayVxCompanion.py")
vx = importlib.util.module_from_spec(spec)
spec.loader.exec_module(vx)


class VxCompanionTests(unittest.TestCase):
    def test_date_shift_preserves_eastern_wall_clock_across_dst_and_keeps_last_actual_observation(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "vx.csv"
            rows = []
            for seconds, price in [(10, "18.30"), (40, "18.25")]:
                at = datetime(2026, 9, 30, 13, 30, seconds, tzinfo=timezone.utc)
                rows.append(f"VX20261118,2026-09-30,{int(at.timestamp()) * 1000000000},09:30:{seconds},{price},1\n")
            path.write_text("".join(rows))
            result = vx.prepare(path, date(2026, 9, 30), date(2026, 11, 4), "VX20261118")
            self.assertEqual("SyntheticControlled", result["EvidenceKind"])
            self.assertTrue(result["Provenance"]["DateShifted"])
            self.assertEqual([{"AtUtc": "2026-11-04T14:30:40Z", "Price": 18.25}], result["Points"])
            self.assertEqual(18.3, result["SessionOpenPrice"])
            with self.assertRaises(ValueError):
                vx.prepare(path, date(2026, 9, 30), date(2026, 11, 4), "VX20261216")
