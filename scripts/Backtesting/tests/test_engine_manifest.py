import hashlib
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "Clone-BacktestingSessionEngine.py"
SPEC = importlib.util.spec_from_file_location("engine_manifest", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class EngineManifestTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.engine = self.root / "synthetic-engine-not-executed.bin"
        self.engine.write_bytes(b"synthetic fixture; never executed")
        self.receipt = {"Path": str(self.engine), "Bytes": self.engine.stat().st_size,
                        "Sha256": hashlib.sha256(self.engine.read_bytes()).hexdigest()}
        self.source = {"Version": 1, "MarketArchives": [{"Sha256": "original-source"}],
                       "InitialHistoryStartUtc": "2026-11-03T23:00:00Z",
                       "BusinessStartUtc": "2026-11-03T23:05:02.5246056Z",
                       "BusinessExclusiveEndUtc": "2026-11-04T22:00:00+00:00",
                       "InitializationPublicationStartUtc": "2026-11-03T23:05:01Z",
                       "ReplayExecutable": {"Path": "old"}, "OriginalInteger": 1793747102524605466}

    def test_all_non_engine_values_and_exact_utc_strings_survive(self):
        changed = MODULE.select_engine(self.source, self.receipt)
        self.assertEqual(self.source, changed | {"ReplayExecutable": self.source["ReplayExecutable"]})
        self.assertEqual(1793747102524605466, changed["OriginalInteger"])
        self.assertEqual("old", self.source["ReplayExecutable"]["Path"])

    def test_equal_instant_with_local_offset_is_rejected_not_silently_normalized(self):
        for name in ("InitialHistoryStartUtc", "BusinessStartUtc", "BusinessExclusiveEndUtc",
                     "InitializationPublicationStartUtc"):
            with self.subTest(name=name):
                source = self.source | {name: "2026-11-03T18:05:01-05:00"}
                with self.assertRaises(ValueError):
                    MODULE.select_engine(source, self.receipt)

    def test_existing_output_and_wrong_engine_hash_preserve_original_files(self):
        source = self.root / "source.json"; source.write_text(json.dumps(self.source), encoding="utf-8")
        receipt = self.root / "engine.json"; receipt.write_text(json.dumps(self.receipt), encoding="utf-8")
        output = self.root / "successor.json"
        original = source.read_bytes()
        MODULE.clone(source, receipt, output)
        first = output.read_bytes()
        with self.assertRaises(FileExistsError):
            MODULE.clone(source, receipt, output)
        self.assertEqual(first, output.read_bytes())
        with self.assertRaises(ValueError):
            MODULE.select_engine(self.source, self.receipt | {"Sha256": "0" * 64})
        self.assertEqual(original, source.read_bytes())


if __name__ == "__main__":
    unittest.main()
