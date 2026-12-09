"""Tiny metadata fixtures only: no archive scans, providers, actors or DB calls."""
import copy
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("technical_builder_tests", Path(__file__).resolve().parents[1] / "Build-TechnicalReplayPrefix.py")
builder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(builder)


class TechnicalPrefixFixture(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(); self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        def reference(name, at):
            p = self.root / name; raw = json.dumps({"AsOfUtc": at}).encode(); p.write_bytes(raw)
            return {"Path": str(p), "Bytes": len(raw), "Sha256": builder.sha(raw)}
        self.original = {"Version": 1, "ValueDate": "2026-11-04", "Contract": "ES20261218",
            "InitialHistoryStartUtc": "2026-11-03T23:00:00+00:00", "InitializationPublicationStartUtc": "2026-11-03T23:05:00Z",
            "BusinessStartUtc": "2026-11-03T23:05:02.5246056+00:00", "BusinessExclusiveEndUtc": "2026-11-04T22:00:00Z",
            "ReplayExecutable": {"Path": "original-engine.exe", "Bytes": 2, "Sha256": "e" * 64},
            "MarketArchives": [{"Path": "original-archive.dbn", "Bytes": 999999999, "Sha256": "a" * 64}],
            "Definitions": {"OriginalExact": True}, "Warmup": {"OriginalExact": True}, "AdditionalWarmup": [],
            "EconomicCalendar": reference("base.json", "2026-11-03T23:05:00Z"),
            "AdditionalEconomicCalendars": [reference("future.json", "2026-11-04T14:30:00Z")]}
        self.source = self.root / "original.json"; self.raw = json.dumps(self.original).encode(); self.source.write_bytes(self.raw)
        self.preset = self.root / "preset.json"; self.preset.write_bytes(b'{"Costs":"unchanged"}')

    def prepare(self):
        return builder.build(self.source, builder.sha(self.raw), self.preset, builder.sha(self.preset.read_bytes()), self.root / "review")

    def test_exact_submicrosecond_end_preserves_all_source_refs_and_omitted_original_calendar(self):
        proof = self.prepare(); _, derived = builder.read(proof["DerivedDataset"]["Path"])
        self.assertEqual("2026-11-03T23:05:07.5246056+00:00", derived["BusinessExclusiveEndUtc"])
        self.assertEqual(self.original["MarketArchives"], derived["MarketArchives"])
        self.assertEqual(self.original["BusinessStartUtc"], derived["BusinessStartUtc"])
        self.assertEqual([], derived["AdditionalEconomicCalendars"])
        self.assertEqual(self.original["AdditionalEconomicCalendars"][0], proof["OmittedFutureCalendarReferences"][0]["Reference"])
        self.assertEqual(self.raw, self.source.read_bytes())
        self.assertFalse(proof["CatalogActivated"]); self.assertFalse(proof["StrategyAcceptanceQualified"])
        self.assertFalse(proof["OriginalArchiveBytesRehashedByBuilder"])
        builder.verify_provenance(self.root / "review" / "TECHNICAL-prefix-provenance.json")

    def test_tampered_immutable_field_rejected_even_if_derivative_and_proof_hashes_are_restamped(self):
        proof = self.prepare(); path = Path(proof["DerivedDataset"]["Path"]); value = json.loads(path.read_bytes())
        value["Contract"] = "NQ20261218"; raw = json.dumps(value).encode(); path.write_bytes(raw)
        proof["DerivedDataset"].update(Bytes=len(raw), Sha256=builder.sha(raw))
        pp = self.root / "review" / "TECHNICAL-prefix-provenance.json"; pp.write_text(json.dumps(proof))
        with self.assertRaises(ValueError): builder.verify_provenance(pp)

    def test_wrong_scope_or_future_calendar_provenance_is_rejected(self):
        proof = self.prepare(); pp = self.root / "review" / "TECHNICAL-prefix-provenance.json"
        for key, value in [("Scope", "HistoricalStrategyAcceptance"), ("StrategyAcceptanceQualified", True),
                           ("OmittedFutureCalendarReferences", [])]:
            changed = copy.deepcopy(proof); changed[key] = value; pp.write_text(json.dumps(changed))
            with self.subTest(key=key), self.assertRaises(ValueError): builder.verify_provenance(pp)

    def test_nonzero_offset_short_source_synthetic_or_changed_seed_rejected(self):
        cases = [{"BusinessStartUtc": "2026-11-03T18:05:02.5246056-05:00"},
                 {"BusinessExclusiveEndUtc": "2026-11-03T23:05:03Z"}, {"Scope": "SyntheticControlled"}]
        for changed in cases:
            value = copy.deepcopy(self.original); value.update(changed)
            with self.subTest(changed=changed), self.assertRaises(ValueError): builder.derive(value)
        derived, omitted = builder.derive(self.original); derived["Warmup"] = {"OriginalExact": False}
        with self.assertRaises(ValueError): builder.verify_delta(self.original, derived, omitted)

    def test_bad_original_hash_rejected_before_review_directory_creation(self):
        with self.assertRaises(ValueError):
            builder.build(self.source, "0" * 64, self.preset, builder.sha(self.preset.read_bytes()), self.root / "review")
        self.assertFalse((self.root / "review").exists())

    def test_one_minute_preserves_every_other_source_field_and_fractional_boundary(self):
        proof = builder.build(self.source, builder.sha(self.raw), self.preset,
            builder.sha(self.preset.read_bytes()), self.root / "minute", duration_seconds=60)
        _, derived = builder.read(proof["DerivedDataset"]["Path"])
        self.assertEqual("2026-11-03T23:06:02.5246056+00:00", derived["BusinessExclusiveEndUtc"])
        self.assertEqual(60, proof["DurationSeconds"])
        self.assertEqual(builder.choice_name(60), proof["CatalogChoiceName"])
        self.assertEqual("TECHNICAL-one-minute-original-es-source.json", Path(proof["DerivedDataset"]["Path"]).name)
        for key in self.original:
            if key not in ("BusinessExclusiveEndUtc", "AdditionalEconomicCalendars"):
                self.assertEqual(self.original[key], derived[key], key)
        builder.verify_provenance(self.root / "minute" / "TECHNICAL-prefix-provenance.json")
        self.assertEqual(self.raw, self.source.read_bytes())

    def test_exclusive_calendar_boundary_depends_only_on_declared_duration(self):
        start = builder.ticks(self.original["BusinessStartUtc"])
        refs = [{"at": builder.instant(start + offset)} for offset in (50000000, 599999999, 600000000)]
        original = copy.deepcopy(self.original); original["EconomicCalendar"] = {"at": builder.instant(start)}
        original["AdditionalEconomicCalendars"] = refs
        five, _ = builder.derive(original, calendar_reader=lambda r: r["at"])
        minute, omitted = builder.derive(original, duration_seconds=60, calendar_reader=lambda r: r["at"])
        self.assertEqual([], five["AdditionalEconomicCalendars"])
        self.assertEqual(refs[:2], minute["AdditionalEconomicCalendars"])
        self.assertEqual(refs[2], omitted[0]["Reference"])

    def test_legacy_default_five_second_provenance_without_new_fields_remains_valid(self):
        proof = self.prepare(); self.assertEqual(5, proof.pop("DurationSeconds"))
        self.assertEqual(builder.NAME, proof.pop("CatalogChoiceName"))
        pp = self.root / "review" / "TECHNICAL-prefix-provenance.json"; pp.write_text(json.dumps(proof))
        builder.verify_provenance(pp)

    def test_invalid_duration_rejected_before_output_exists(self):
        for bad in (0, 6, 59, 61, True, "60", 60.0):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                builder.build(self.source, builder.sha(self.raw), self.preset,
                    builder.sha(self.preset.read_bytes()), self.root / "invalid", duration_seconds=bad)
        self.assertFalse((self.root / "invalid").exists())

    def test_restamped_duration_label_missing_declaration_and_window_tamper_rejected(self):
        proof = builder.build(self.source, builder.sha(self.raw), self.preset,
            builder.sha(self.preset.read_bytes()), self.root / "minute", duration_seconds=60)
        pp = self.root / "minute" / "TECHNICAL-prefix-provenance.json"
        for key, value in (("DurationSeconds", 5), ("CatalogChoiceName", builder.NAME), ("DurationSeconds", None)):
            changed = copy.deepcopy(proof)
            if value is None: changed.pop(key)
            else: changed[key] = value
            pp.write_text(json.dumps(changed))
            with self.subTest(key=key, value=value), self.assertRaises(ValueError): builder.verify_provenance(pp)
        changed = copy.deepcopy(proof); path = Path(proof["DerivedDataset"]["Path"])
        derived = json.loads(path.read_bytes()); derived["BusinessExclusiveEndUtc"] = builder.instant(builder.ticks(derived["BusinessExclusiveEndUtc"]) + 1)
        raw = json.dumps(derived).encode(); path.write_bytes(raw)
        changed["DerivedDataset"].update(Bytes=len(raw), Sha256=builder.sha(raw))
        changed["BusinessExclusiveEndUtc"] = derived["BusinessExclusiveEndUtc"]; pp.write_text(json.dumps(changed))
        with self.assertRaises(ValueError): builder.verify_provenance(pp)

    def test_sixty_second_request_cannot_extend_original_coverage(self):
        original = copy.deepcopy(self.original)
        original["BusinessExclusiveEndUtc"] = builder.instant(builder.ticks(original["BusinessStartUtc"]) + 599999999)
        with self.assertRaises(ValueError): builder.derive(original, duration_seconds=60)


if __name__ == "__main__": unittest.main()
