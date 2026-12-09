"""Metadata-only engine-variant guards; no native execution, catalog or DB."""
import copy
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("technical_engine_variant_tests", Path(__file__).resolve().parents[1] / "Build-TechnicalReplayEngineVariant.py")
variant = importlib.util.module_from_spec(spec); spec.loader.exec_module(variant)
base = variant.base


class EngineVariantTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(); self.addCleanup(temp.cleanup); self.root = Path(temp.name)
        def ref(name, raw):
            path = self.root / name; path.write_bytes(raw); return variant.reference(path, raw)
        self.old = ref("old.exe", b"metadata fixture old; never executed")
        self.candidate = ref("candidate.exe", b"metadata fixture candidate; never executed")
        self.original = {"Version": 1, "ValueDate": "2026-11-04", "Contract": "ES20261218",
            "InitialHistoryStartUtc": "2026-11-03T23:00:00Z", "BusinessStartUtc": "2026-11-03T23:05:02.5246056Z",
            "BusinessExclusiveEndUtc": "2026-11-04T22:00:00Z", "ReplayExecutable": self.old,
            "MarketArchives": [{"OriginalImmutable": True}], "Warmup": {"OriginalImmutable": True},
            "EconomicCalendar": ref("base.json", b'{"AsOfUtc":"2026-11-03T23:05:00Z"}'), "AdditionalEconomicCalendars": []}
        self.source = ref("source.json", json.dumps(self.original).encode())
        self.preset = ref("preset.json", b'{"FrozenCosts":1}')
        base.build(self.source["Path"], self.source["Sha256"], self.preset["Path"], self.preset["Sha256"], self.root / "parent")
        self.parent = self.root / "parent" / "TECHNICAL-prefix-provenance.json"

    def prepare(self):
        result = variant.build(self.parent, base.sha(self.parent.read_bytes()), self.candidate["Path"], self.candidate["Sha256"], self.root / "variant")
        return result, self.root / "variant" / "TECHNICAL-engine-variant-provenance.json"

    def test_only_engine_changes_and_plain_delta_remains_strict(self):
        parent_bytes = self.parent.read_bytes(); proof, path = self.prepare()
        _, original, _ = base.verify_provenance(self.parent); _, actual, _ = base.verify_provenance(path)
        expected = copy.deepcopy(original); expected["ReplayExecutable"] = self.candidate
        self.assertEqual(expected, actual); self.assertEqual(parent_bytes, self.parent.read_bytes())
        self.assertEqual(variant.NAME, proof["CatalogChoiceName"])
        with self.assertRaises(ValueError): base.verify_delta(self.original, actual, [])

    def test_engine_marker_is_required_and_unknown_or_foreign_mode_is_rejected(self):
        proof, path = self.prepare()
        cases = [lambda p: p.pop("RuntimeEngineVariant"), lambda p: p["RuntimeEngineVariant"].update(Version=2),
                 lambda p: p["RuntimeEngineVariant"].update(Kind="OtherMode"), lambda p: p.update(Scope="SyntheticControlled"),
                 lambda p: p["RuntimeEngineVariant"].update(BaselineReplayExecutable=self.candidate)]
        for mutate in cases:
            changed = copy.deepcopy(proof); mutate(changed); path.write_text(json.dumps(changed))
            with self.subTest(mutate=mutate), self.assertRaises(ValueError): base.verify_provenance(path)

    def test_restamping_changed_seed_source_or_time_cannot_hide_extra_mutations(self):
        proof, path = self.prepare(); dataset_path = Path(proof["DerivedDataset"]["Path"])
        original = json.loads(dataset_path.read_text())
        for key, value in [("Warmup", {"Changed": True}), ("Contract", "NQ20261218"),
                           ("BusinessStartUtc", "2026-11-03T23:05:03Z")]:
            changed = copy.deepcopy(original); changed[key] = value; raw = json.dumps(changed).encode(); dataset_path.write_bytes(raw)
            current = copy.deepcopy(proof); current["DerivedDataset"] = variant.reference(dataset_path, raw); path.write_text(json.dumps(current))
            with self.subTest(key=key), self.assertRaises(ValueError): base.verify_provenance(path)

    def test_parent_hash_recursion_and_candidate_bytes_are_fenced(self):
        proof, path = self.prepare()
        changed = copy.deepcopy(proof); changed["RuntimeEngineVariant"]["ParentProvenance"]["Sha256"] = "0" * 64
        path.write_text(json.dumps(changed))
        with self.assertRaises(ValueError): base.verify_provenance(path)
        changed = copy.deepcopy(proof); changed["RuntimeEngineVariant"]["ParentProvenance"] = variant.reference(path, path.read_bytes())
        path.write_text(json.dumps(changed))
        with self.assertRaises(ValueError): base.verify_provenance(path)
        path.write_text(json.dumps(proof)); Path(self.candidate["Path"]).write_bytes(b"changed")
        with self.assertRaises(ValueError): base.verify_provenance(path)


if __name__ == "__main__": unittest.main()
