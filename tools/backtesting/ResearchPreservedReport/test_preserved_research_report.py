import copy
import json
import pathlib
import struct
import tempfile
import unittest
from decimal import Decimal
import preserved_research_report as tool

class Fixture:
    def __init__(self, root):
        self.root = root
        self.entries = []
        self.raw = b"".join(struct.pack("<qi", ns, q) for ns, q in [(100, 400), (100, 401), (101, 402), (102, 406)])
        self.source = self.blob(r"Z:\ForbiddenOriginal\raw.bin", self.raw)
        self.warmup = self.blob(r"Z:\ForbiddenOriginal\warmup.csv", b"original,warmup\n")
        self.calibration = self.blob(r"Z:\ForbiddenOriginal\calibration-path-proof.json", b'{"OriginalPassed":true}')
        self.trades = [dict(Rule=rule, Date="2026-01-01", Contract="ES20260320", OfferID="original:"+rule,
                            DCRow=1, DCNs=100, SignalRow=2, SignalNs=100, EntryRow=3, EntryNs=101, ExitRow=4, ExitNs=102,
                            EntryPrice=100.5, ExitPrice=101.5, Gross=50, Costs=29.5, Net=20.5) for rule in tool.RULES]
        three = {"Bars": self.trades[:1], "Ticks": self.trades[:1]}
        four = {"ExistingThree": self.trades[:1], "PlusMorningBear": self.trades}
        self.blob("Z:\\ForbiddenOriginal\\"+tool.REFERENCES["three"][0], self.encode(three))
        self.blob("Z:\\ForbiddenOriginal\\"+tool.REFERENCES["four"][0], self.encode(four))
        self.plans = [{"Key": "Ticks-0001", "Mode": "Ticks", "Raw": True, "Daily": True, "Contract": "ES20260320",
                       "FirstDate": "2026-01-01", "LastDate": "2026-01-01", "ExcludedCalendarDates": [],
                       "PreparedPath": self.source["OriginalPath"], "DeclaredInputSha256": self.source["Sha256"],
                       "WarmupPaths": {"2026-01-01": self.warmup["OriginalPath"]}, "DeclaredWarmupSha256": self.warmup["Sha256"]}]
        self.metadata = {
            "archive-manifest.json": {"Schema": "IFM.LegacyResearch.VerifiedArchive.v1", "ArchiveFiles": self.entries},
            "coverage-register.json": {"Plans": self.plans, "ModeCounts": {"Bars": 1, "Ticks": 1}},
            "saved-reference-counts.json": {"Counts": {tool.REFERENCES["three"][0].replace("\\", "/"): {"Bars": 1, "Ticks": 1},
                                                      tool.REFERENCES["four"][0].replace("\\", "/"): {"ExistingThree": 1, "PlusMorningBear": 5}}},
        }
        self.seal()
    @staticmethod
    def encode(value):
        return json.dumps(value).encode()
    def blob(self, original, data):
        digest = tool.sha(data)
        name = "blobs/"+digest[:2]+"/"+digest
        path = self.root/name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        item = dict(OriginalPath=original, Bytes=len(data), Sha256=digest, ArchiveBlob=name, CopySha256=digest,
                    OriginalStableDuringCopy=True, DeclaredExpectedHashMatches=True)
        self.entries.append(item)
        return item
    def seal(self):
        pins = []
        for name, value in self.metadata.items():
            data = self.encode(value)
            (self.root/name).write_bytes(data)
            pins.append(dict(Path=name, Bytes=len(data), Sha256=tool.sha(data)))
        data = self.encode(dict(Schema="IFM.LegacyResearch.BaselineIndex.v1", Files=pins))
        (self.root/"baseline-index.json").write_bytes(data)
        self.baseline = tool.sha(data)
    def archive(self, budget=1_048_576):
        return tool.Archive(self.root, self.baseline, budget)

class ReportTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = pathlib.Path(self.temp.name)
        self.f = Fixture(self.root)
    def tearDown(self):
        self.temp.cleanup()
    def test_real_shape_preserves_scopes_source_ordinals_exact_money_and_absence(self):
        report = tool.build(self.f.archive())
        self.assertEqual(["Bars", "Ticks", "Ticks", "Ticks"], [r["Mode"] for r in report["SavedReferences"]])
        self.assertEqual(5, len(report["SelectedSourceTupleChecks"]))
        self.assertTrue(all(r["SourceTupleVerdict"] == "ExactSourceTupleOnly" for r in report["SelectedSourceTupleChecks"]))
        self.assertEqual(4, len({r["Target"] for r in report["DraftResearchSourceBindings"]}))
        self.assertTrue(all(not r["RuntimeConsumable"] and r["ExplicitAbsences"] for r in report["DraftResearchSourceBindings"]))
        self.assertEqual("NotQualifiedForScope", report["WorkflowParity"])
        self.assertEqual("NotQualifiedForScope", report["FinancialParity"])
        self.assertFalse(report["ResearchExecuted"])
        self.assertEqual("29.5", report["SavedReferences"][0]["ByOriginalRule"][0]["Costs"])
        self.assertEqual(1, len(report["CalibrationEvidence"]))
    def test_equal_timestamp_rows_remain_distinct_original_ordinals(self):
        checks = tool.raw12_checks(self.f.root/self.f.source["ArchiveBlob"], self.f.source, self.f.trades[0])
        self.assertEqual([1, 2], [r["OriginalRow"] for r in checks[:2]])
        self.assertEqual([100, 100], [r["ActualNs"] for r in checks[:2]])
    def test_wrong_original_entry_price_is_reported_not_changed_to_source_price(self):
        trade = dict(self.f.trades[0], EntryPrice=Decimal("100.75"))
        checks = tool.raw12_checks(self.f.root/self.f.source["ArchiveBlob"], self.f.source, trade)
        self.assertFalse(checks[2]["Exact"])
        self.assertEqual("100.75", checks[2]["ExpectedPrice"])
        self.assertEqual("100.5", checks[2]["ActualPrice"])
    def test_raw_source_one_based_bound_and_partial_record_reject(self):
        with self.assertRaisesRegex(ValueError, "ordinal"):
            tool.raw12_checks(self.f.root/self.f.source["ArchiveBlob"], self.f.source, dict(self.f.trades[0], DCRow=0))
        with self.assertRaisesRegex(ValueError, "partial"):
            tool.raw12_checks(self.f.root/self.f.source["ArchiveBlob"], dict(self.f.source, Bytes=49), self.f.trades[0])
    def test_baseline_hash_conflict_rejects_before_source_reads(self):
        with self.assertRaisesRegex(ValueError, "hash conflict"):
            tool.Archive(self.root, "f"*64, 10000)
    def test_declared_metadata_length_conflict_rejects(self):
        data = tool.text_json((self.root/"baseline-index.json").read_bytes())
        data["Files"][0]["Bytes"] += 1
        raw = self.f.encode(data)
        (self.root/"baseline-index.json").write_bytes(raw)
        with self.assertRaisesRegex(ValueError, "declared length"):
            tool.Archive(self.root, tool.sha(raw), 10000)
    def test_blob_mutation_cannot_be_hidden_by_unchanged_length(self):
        path = self.root/self.f.source["ArchiveBlob"]
        path.write_bytes(b"x"*len(self.f.raw))
        with self.assertRaisesRegex(ValueError, "source hash"):
            self.f.archive().verify(self.f.source)
    def test_cached_archive_receipt_cannot_hide_changed_raw_bytes_at_tuple_read(self):
        path = self.f.archive().verify(self.f.source)
        path.write_bytes(b"x"*len(self.f.raw))
        with self.assertRaisesRegex(ValueError, "held source hash"):
            tool.raw12_checks(path, self.f.source, self.f.trades[0])
    def test_blob_traversal_and_duplicate_original_identity_reject(self):
        self.f.entries[0]["ArchiveBlob"] = "../outside"
        self.f.seal()
        with self.assertRaisesRegex(ValueError, "blob receipt"):
            self.f.archive()
    def test_duplicate_original_identity_case_alias_rejects(self):
        self.f.entries.append(dict(self.f.source, OriginalPath=self.f.source["OriginalPath"].upper()))
        self.f.seal()
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.f.archive()
    def test_exact_plan_ambiguity_never_chooses_first_or_nearest(self):
        coverage = {"Plans": self.f.plans*2}
        with self.assertRaisesRegex(ValueError, "unique"):
            tool.source_plans(coverage, self.f.trades[0])
    def test_declared_source_budget_is_strict_and_verified_hashes_reuse_budget(self):
        with self.assertRaisesRegex(ValueError, "budget exceeded"):
            self.f.archive(len(self.f.raw)-1).verify(self.f.source)
        archive = self.f.archive(len(self.f.raw))
        archive.verify(self.f.source)
        archive.verify(self.f.source)
        self.assertEqual(0, archive.remaining)
    def test_duplicate_json_and_nonfinite_metadata_reject(self):
        for value in (b'{"a":1,"a":2}', b'{"a":NaN}'):
            with self.assertRaises(ValueError):
                tool.text_json(value)
    def test_saved_count_claim_is_checked_against_actual_original_array(self):
        self.f.metadata["saved-reference-counts.json"]["Counts"][tool.REFERENCES["four"][0].replace("\\", "/")]["PlusMorningBear"] = 6
        self.f.seal()
        with self.assertRaisesRegex(ValueError, "count conflict"):
            tool.build(self.f.archive())
    def test_report_output_never_overwrites_original_or_earlier_receipt(self):
        output = self.root/"new-report"
        tool.write_report({"Scope": "NotQualifiedForScope"}, output)
        with self.assertRaises(FileExistsError):
            tool.write_report({"Changed": True}, output)

if __name__ == "__main__":
    unittest.main()
