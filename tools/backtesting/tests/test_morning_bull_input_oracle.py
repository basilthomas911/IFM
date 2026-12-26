"""File-only oracle contract regressions. Never run the application or a broker."""
import copy
import importlib.util
import json
from pathlib import Path
import struct
import shutil
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
SPEC = importlib.util.spec_from_file_location("morning_bull_input_oracle", ROOT / "tools/backtesting/DeriveMorningBullInputOracle.py")
O = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(O)


class MorningBullInputOracleTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.package = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v1"
        cls.oracle = O.derive(cls.package, ROOT, allow_protocol_mismatch=True)
        cls.expected = cls.oracle["Expected"]
        sources = json.loads((cls.package / "sources.json").read_bytes())["sources"]
        cls.source = next(source for source in sources if source["id"] == "es-events")
        cls.raw = O.pinned(cls.package, cls.source["artifact"])
        _, cls.rows = O.quotes(cls.raw)

    def witness(self):
        e = self.expected
        return {"caseId": self.oracle["CaseId"], "marketSha256": self.oracle["MarketSha256"],
                "fills": [{"signedQuantity": side, "contract": e["Contract"], "price": e[key + "FillPrice"],
                           "occurredAtUtc": e[key + "FillLogicalUtc"], "quoteRecordSha256": e[key + "Quote"]["OriginalRecordSha256"]}
                          for key, side in [("Opening", 1), ("Closing", -1)]],
                **{key: e[key] for key in ["GrossPnlUsd", "FeesUsd", "NetPnlUsd", "FinalCashUsd"]},
                "exitReason": e["NormalExitReason"], "openPositions": 0, "reconciled": True}

    def test_original_inputs_imply_exact_economics_without_observed_financial_results(self):
        e = self.expected
        self.assertEqual(("6002.25", "6010.25", "400.00", "2", "398.00", "50398.00"),
                         tuple(e[key] for key in ["OpeningFillPrice", "ClosingFillPrice", "GrossPnlUsd", "FeesUsd", "NetPnlUsd", "FinalCashUsd"]))
        self.assertEqual("2026-11-04T14:33:00.020001Z", e["OpeningFillLogicalUtc"])
        self.assertEqual("2026-11-04T14:34:00.040001Z", e["ClosingFillLogicalUtc"])
        self.assertFalse(self.oracle["ObservedFinancialOutputsRead"])
        self.assertFalse(self.oracle["FullLifecycleQualified"])

    def test_declared_mbp1_cannot_qualify_actual_mbp10_original_bytes(self):
        codec, _ = O.quotes(self.raw, "DBN.Mbp10.v3")
        self.assertEqual("DBN.Mbp10.v3", codec)
        with self.assertRaises(ValueError):
            O.quotes(self.raw, "DBN.Mbp1.v3")

    def test_record_framing_is_not_inferred_from_filename(self):
        raw = bytearray(self.raw)
        offset = 8 + struct.unpack_from("<I", raw, 4)[0]
        raw[offset + 1] = 1
        with self.assertRaises(ValueError):
            O.quotes(raw)

    def test_both_guard_fractions_select_same_original_crossing(self):
        proof = self.oracle["EntryBranchProof"]
        self.assertEqual(["0.15", "0.25"], proof["NormalPossibleFractions"])
        self.assertTrue(proof["BothFractionsSelectSameOriginalEvent"])
        self.assertEqual("0.0", str(float(proof["RthReturnT"])))
        self.assertGreater(self.oracle["GuardDerivation"]["cutoffs"]["RthReturnT"], 0)

    def test_without_authored_quote_probe_the_passive_open_has_no_fill_before_expiry(self):
        without = [row for row in self.rows if row["action"] == "T"]
        with self.assertRaisesRegex(ValueError, "No original executable quote"):
            O.mechanical_oracle(without, O.instant("2026-11-04T14:30:00Z"), O.instant("2026-11-04T14:38:00Z"),
                                O.Decimal("50"), O.Decimal("1"), O.Decimal("0.25"))

    def test_matched_contract_fixture_does_not_claim_financial_durability(self):
        result = O.compare_witness_economics(self.oracle, self.witness())
        self.assertTrue(result["MatchesExpectedEconomics"])
        self.assertFalse(result["FinancialDurabilityQualified"])
        self.assertFalse(result["ActualRunOwnershipQualified"])

    def test_foreign_or_approval_only_witnesses_cannot_satisfy_economics(self):
        for fault in ["case", "source", "approval", "duplicate", "wrongPrice", "wrongTime", "wrongQuote", "cash", "fees", "normalExit"]:
            with self.subTest(fault=fault):
                w = self.witness()
                if fault == "case": w["caseId"] = "foreign"
                elif fault == "source": w["marketSha256"] = "0" * 64
                elif fault == "approval": w["fills"] = []; w["riskApproved"] = True
                elif fault == "duplicate": w["fills"].append(copy.deepcopy(w["fills"][0]))
                elif fault == "wrongPrice": w["fills"][0]["price"] = "6002.50"
                elif fault == "wrongTime": w["fills"][0]["occurredAtUtc"] = "2026-11-04T14:33:00.1Z"
                elif fault == "wrongQuote": w["fills"][0]["quoteRecordSha256"] = "f" * 64
                elif fault == "cash": w["FinalCashUsd"] = "50399"
                elif fault == "fees": w["FeesUsd"] = "0"
                elif fault == "normalExit": w["exitReason"] = "END_OF_FILE"
                with self.assertRaises(ValueError):
                    O.compare_witness_economics(self.oracle, w)

    def test_exact_nanosecond_source_time_round_trip_uses_no_float_clock(self):
        text = "2026-11-04T14:33:00.020000001Z"
        self.assertEqual(text, O.utc(O.instant(text)))

    def test_witness_timestamp_uses_exact_utc_instant_not_text_format(self):
        witness = self.witness()
        witness["fills"][0]["occurredAtUtc"] = "2026-11-04T14:33:00.0200010+00:00"
        witness["fills"][1]["occurredAtUtc"] = "2026-11-04T14:34:00.040001000Z"
        self.assertTrue(O.compare_witness_economics(self.oracle, witness)["MatchesExpectedEconomics"])
        witness["fills"][0]["occurredAtUtc"] = "2026-11-04T14:33:00.020001001Z"
        with self.assertRaises(ValueError):
            O.compare_witness_economics(self.oracle, witness)

    def test_frozen_normal_pricing_and_corrected_input_codec_bind_without_root_hash_cycle(self):
        draft = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v2-qualification-draft-03"
        proof = ROOT / "Documents/system/backtesting-inventories/2026-12-17/w01-w02/morning-bull-normal-pricing-proof-v1.json"
        first = O.derive(draft, ROOT, pricing_proof=proof)
        self.assertFalse(first["DescriptorCorrectionRequired"])
        self.assertEqual("InputDerived_NormalReferenceBound", first["Status"])
        with tempfile.TemporaryDirectory(prefix="oracle-contract-test-", dir=draft.parent) as name:
            target = Path(name)
            for file in draft.glob("*.json"):
                shutil.copyfile(file, target / file.name)
            case = json.loads((target / "case.json").read_bytes())
            case["provenance"]["limitations"].append("An oracle descriptor may be added without changing economic inputs.")
            (target / "case.json").write_text(json.dumps(case))
            second = O.derive(target, ROOT, pricing_proof=proof)
        self.assertNotEqual(first["ProvenanceOnlyInputCaseSha256"], second["ProvenanceOnlyInputCaseSha256"])
        self.assertEqual(first["EconomicInputProjectionSha256"], second["EconomicInputProjectionSha256"])

    def test_changed_explicit_cost_changes_oracle_and_economic_identity(self):
        draft = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v2-qualification-draft-03"
        first = O.derive(draft, ROOT)
        with tempfile.TemporaryDirectory(prefix="oracle-cost-test-", dir=draft.parent) as name:
            target = Path(name)
            for file in draft.glob("*.json"):
                shutil.copyfile(file, target / file.name)
            case = json.loads((target / "case.json").read_bytes())
            descriptor = case["executionProfile"]
            execution = json.loads((target / descriptor["path"]).read_bytes())
            execution["commissionPerContractSide"]["amount"] = "2"
            raw = json.dumps(execution).encode()
            (target / descriptor["path"]).write_bytes(raw)
            descriptor.update(bytes=len(raw), sha256=O.digest(raw))
            (target / "case.json").write_text(json.dumps(case))
            second = O.derive(target, ROOT)
        self.assertEqual("396.00", second["Expected"]["NetPnlUsd"])
        self.assertNotEqual(first["EconomicInputProjectionSha256"], second["EconomicInputProjectionSha256"])

    def test_future_guard_rows_are_not_used_for_prior_month_quantiles(self):
        path = ROOT / ".artifacts/w02-contracts/content/ca56311c456df713ef6cfdcbcc8f9b69fbdba23039de911ab0d73e0e0daeb0fd"
        history = json.loads(path.read_bytes())
        baseline = O.guard_context(history, O.dt.date(2026, 11, 4))
        changed = copy.deepcopy(history)
        changed["Entries"].append({"Key": "2026-11-04", "Result": {"Summary": {"Eligible": True, "MorningRows": [{"RthReturnT": 1000000}]}}})
        self.assertEqual(baseline, O.guard_context(changed, O.dt.date(2026, 11, 4)))

    def test_final_package_admits_all_eighteen_input_derived_assertions(self):
        final = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v3"
        report = O.admit_package_assertions(final, ROOT)
        self.assertTrue(report["Complete"])
        self.assertEqual(18, report["RequiredAssertionsVerified"])
        self.assertFalse(report["RuntimeWitnessQualified"])
        self.assertFalse(report["TradingAuthorized"])

    def test_non_es_source_availability_and_worker_map_are_economic_identity(self):
        final = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v3"
        baseline = O.derive(final, ROOT)
        self.assertEqual(21, len(baseline["EconomicInputProjection"]["SourcePins"]))
        for fault in ["sourceAvailability", "workerMap"]:
            with self.subTest(fault=fault), tempfile.TemporaryDirectory(prefix="oracle-source-binding-", dir=final.parent) as name:
                target = Path(name)
                for file in final.glob("*.json"):
                    shutil.copyfile(file, target / file.name)
                case = json.loads((target / "case.json").read_bytes())
                descriptor = case["sources"][0] if fault == "sourceAvailability" else case["workerAdapter"]
                value = json.loads(O.pinned(final, descriptor))
                if fault == "sourceAvailability":
                    next(row for row in value["sources"] if row["id"] == "vx-near-events")["availableAtUtc"] = "2026-11-04T14:25:01Z"
                else:
                    value["independentMutation"] = "different normal worker input mapping"
                raw = json.dumps(value).encode()
                (target / "mutated-economic-input.json").write_bytes(raw)
                descriptor.pop("contentId", None)
                descriptor.update(path="mutated-economic-input.json", sha256=O.digest(raw), bytes=len(raw))
                (target / "case.json").write_text(json.dumps(case))
                changed = O.derive(target, ROOT)
                self.assertNotEqual(baseline["EconomicInputProjectionSha256"], changed["EconomicInputProjectionSha256"])

    def test_updated_hashes_do_not_hide_changed_economic_assertions_or_oracle(self):
        final = ROOT / ".artifacts/w02-contracts/morning-bull-profit-v3"
        for fault in ["net", "fees", "price", "time", "quote", "missing", "weakenMissing", "foreignCountScope", "intentWindow", "oracleAndAssertion"]:
            with self.subTest(fault=fault), tempfile.TemporaryDirectory(prefix="oracle-admission-negative-", dir=final.parent) as name:
                target = Path(name)
                for file in final.glob("*.json"):
                    shutil.copyfile(file, target / file.name)
                case = json.loads((target / "case.json").read_bytes())
                descriptor = case["assertions"]
                ast = json.loads((target / descriptor["path"]).read_bytes())
                by_id = {row["id"]: row for row in ast["assertions"]}
                if fault == "net": by_id["exact-net-pnl"]["expected"]["value"] = "399.00"
                elif fault == "fees": by_id["round-trip-fees"]["expected"]["value"] = "0"
                elif fault == "price": by_id["opening-fill-price"]["expected"]["value"] = "6002.50"
                elif fault == "time": by_id["opening-fill-logical-utc"]["expected"]["value"] = "2026-11-04T14:33:00.1Z"
                elif fault == "quote": by_id["opening-original-quote"]["expected"]["value"] = "0" * 64
                elif fault == "missing": ast["assertions"].remove(by_id["opening-original-quote"])
                elif fault == "weakenMissing": by_id["exact-net-pnl"]["missingEvidence"] = "Incomplete"
                elif fault == "foreignCountScope": by_id["opening-fill-exactly-once"]["scope"]["accountRole"] = "foreign"
                elif fault == "intentWindow":
                    next(row for row in ast["intendedItiEvents"] if row["role"] == "Execution")["interval"]["startUtc"] = "2026-11-04T14:35:00Z"
                elif fault == "oracleAndAssertion":
                    oracle_ref = next(item for item in ast["references"] if item["role"] == "independent-lifecycle-input-oracle")
                    oracle = json.loads(O.pinned(final, oracle_ref))
                    oracle["Expected"]["NetPnlUsd"] = "399.00"
                    raw_oracle = json.dumps(oracle).encode()
                    (target / "oracle-mutant.json").write_bytes(raw_oracle)
                    oracle_ref.pop("contentId")
                    oracle_ref.update(path="oracle-mutant.json", bytes=len(raw_oracle), sha256=O.digest(raw_oracle))
                    by_id["exact-net-pnl"]["expected"]["value"] = "399.00"
                raw = json.dumps(ast).encode()
                (target / descriptor["path"]).write_bytes(raw)
                descriptor.update(bytes=len(raw), sha256=O.digest(raw))
                (target / "case.json").write_text(json.dumps(case))
                with self.assertRaises(ValueError):
                    O.admit_package_assertions(target, ROOT)


if __name__ == "__main__":
    unittest.main()
