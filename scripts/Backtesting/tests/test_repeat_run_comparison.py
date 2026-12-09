"""Synthetic retained-report fixtures test comparator rules, not trading proof."""
import importlib.util
import json
from pathlib import Path
import unittest
import uuid
from unittest.mock import patch

HERE = Path(__file__).resolve().parent


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


base = load("repeat_fixture", HERE / "test_chart_run_comparison.py")
tool = load("repeat_tool", HERE.parent / "Compare-BacktestingRepeatRuns.py")
POLICY = "ES.Daily.MorningBull.GuardedEntry.v1"


class RepeatComparisonTests(unittest.TestCase):
    def setUp(self):
        self.fixture = base.CompletedRunComparisonTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)
        self.left, self.right = self.fixture.left, self.fixture.right
        for number, report in enumerate((self.left, self.right), 1):
            operation = str(uuid.UUID(int=number + 100))
            report.update(EvidenceKind="Historical", OperationId=operation, RequiredClosedPolicies=[POLICY])
            report["Input"]["OperationId"] = operation
            for identity in (report["Accepted"], report["Terminal"], report["Output"]["Run"], report["Output"]["Completion"]):
                identity.update(RunId=str(uuid.UUID(int=number)), OperationId=operation,
                    RequestSha256="d" * 64, TargetRegistrySha256=str(number) * 64)
            result = report["Output"]["Results"]
            result["ChartsEnabled"] = True
            result["QuoteProjection"] = {"Policy": "Immediate.v1", "Capacity": 1, "Remaining": False,
                                         "NativeAndInlineBrokerEveryRawRecord": True}
            trade = result["Financial"]["StrategyTrades"][0]
            trade.update(Policy=POLICY, DecisionId=str(uuid.UUID(int=number + 200)),
                         OpeningWorkflowId=str(uuid.UUID(int=number + 300)))
            for index, fill in enumerate(trade["OpeningFills"] + trade["ClosingFills"]):
                fill["ExecutionFillId"] = str(uuid.UUID(int=number * 1000 + index))

    def paths(self):
        return self.fixture.write("left.json", self.left), self.fixture.write("right.json", self.right)

    def compare(self, kind="Historical", policies=None):
        return tool.compare(*self.paths(), self.fixture.source, self.fixture.preset, kind, policies or [POLICY])

    def test_identical_same_mode_economics_with_distinct_operational_ids_pass(self):
        result = self.compare()
        self.assertTrue(result["EconomicRepeatability"])
        self.assertEqual("Historical", result["EvidenceKind"])
        self.assertTrue(result["ChartsEnabled"])

    def test_subscription_proof_is_required_and_semantic_counts_are_compared(self):
        results=self.right["Output"]["Results"];proof=results.pop("Subscriptions")
        with self.assertRaises(ValueError):self.compare()
        results["Subscriptions"]=proof;proof["UnknownAuthorities"]=1
        with self.assertRaises(ValueError):self.compare()
        proof["UnknownAuthorities"]=0;proof["ObservedBusinessAuthorities"]+=1
        self.assertFalse(self.compare()["EconomicRepeatability"])

    def test_rejected_projection_receipts_are_not_hidden_by_zero_pending_count(self):
        proof=self.right["Output"]["Results"]["Subscriptions"]
        self.assertEqual(0,proof["PendingProjectionEvents"])
        for value in (1,True,-1):
            proof["RejectedProjectionEvents"]=value
            with self.assertRaises(ValueError):self.compare()
        del proof["RejectedProjectionEvents"]
        with self.assertRaises(ValueError):self.compare()

    def test_explicit_synthetic_scope_is_preserved_and_cross_scope_refused(self):
        for report in (self.left, self.right):
            report.update(EvidenceKind="SyntheticControlled", Scope=tool.SCOPES["SyntheticControlled"])
        result = self.compare("SyntheticControlled")
        self.assertTrue(result["EconomicRepeatability"])
        self.assertIn("SyntheticControlled", result["Scope"])
        with self.assertRaises(ValueError):
            self.compare("Historical")
        self.right["Scope"] = tool.SCOPES["Historical"]
        with self.assertRaises(ValueError):
            self.compare("SyntheticControlled")

    def test_failed_stopped_undrained_empty_unreconciled_or_unfunded_refused(self):
        financial = self.right["Output"]["Results"]["Financial"]
        for target, key, value in ((self.right, "Result", "Failed"), (self.right["Terminal"], "Stage", "Stopped"),
            (self.right["Output"]["Completion"], "CausalWorkDrained", False), (financial, "StrategyTrades", []),
            (financial, "Reconciled", False), (financial["CapitalAudit"], "Verified", False), (financial, "HeldCapacityRows", 1)):
            old = target[key]
            target[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.compare()
            target[key] = old

    def test_nonzero_fully_closed_required_policy_and_source_ids_are_mandatory(self):
        trade = self.right["Output"]["Results"]["Financial"]["StrategyTrades"][0]
        for key, value in (("Policy", "unknown"), ("DecisionId", None), ("OpeningWorkflowId", str(uuid.UUID(int=0))),
                           ("ClosingFills", []), ("Status", "Open")):
            old = trade[key]
            trade[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.compare()
            trade[key] = old
        with self.assertRaises(ValueError):
            self.compare(policies=[POLICY, "ES.Daily.AfternoonBear.ExtensionShort.v1"])

    def test_actual_fill_quantity_identity_and_chronology_are_validated(self):
        trade = self.right["Output"]["Results"]["Financial"]["StrategyTrades"][0]
        opening, closing = trade["OpeningFills"][0], trade["ClosingFills"][0]
        for target, key, value in ((closing, "SignedQuantity", 1), (opening, "SignedQuantity", 0),
            (opening, "ExecutionFillId", None), (closing, "ExternalExecutionId", opening["ExternalExecutionId"]),
            (closing, "FilledAtUtc", "2026-11-04T14:00:00Z"), (trade, "ClosedAtUtc", "2026-11-04T15:00:00Z")):
            old = target[key]
            target[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.compare()
            target[key] = old

    def test_prices_fees_seventh_tick_and_financial_changes_are_not_normalized(self):
        result = self.right["Output"]["Results"]
        fill = result["Financial"]["StrategyTrades"][0]["OpeningFills"][0]
        for target, key, value in ((fill, "Price", 6780.5), (fill, "Commission", 3),
            (fill, "FilledAtUtc", "2026-11-04T15:00:00.1234568Z"), (result["Financial"], "NetPnlUsd", 44),
            (result["Replay"], "InputFrames", 99)):
            old = target[key]
            target[key] = value
            with self.subTest(key=key):
                self.assertFalse(self.compare()["EconomicRepeatability"])
            target[key] = old

    def test_same_run_operation_target_or_foreign_completion_is_refused(self):
        for key in ("RunId", "OperationId", "TargetRegistrySha256"):
            identities = (self.right["Accepted"], self.right["Terminal"], self.right["Output"]["Run"], self.right["Output"]["Completion"])
            old = identities[0][key]
            for item in identities:
                item[key] = self.left["Terminal"][key]
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.compare()
            for item in identities:
                item[key] = old
        self.right["Output"]["Completion"]["RequestSha256"] = "f" * 64
        with self.assertRaises(ValueError):
            self.compare()

    def test_unknown_report_version_and_boolean_generation_are_refused(self):
        self.right["Version"] = True
        with self.assertRaises(ValueError):
            self.compare()
        self.right["Version"] = 2
        with self.assertRaises(ValueError):
            self.compare()
        self.right["Version"] = 1
        self.right["Terminal"]["Generation"] = True
        with self.assertRaises(ValueError):
            self.compare()

    def test_changed_observer_or_projection_mode_refused(self):
        result = self.right["Output"]["Results"]
        result["ChartsEnabled"] = False
        with self.assertRaises(ValueError):
            self.compare()
        result["ChartsEnabled"] = True
        result["QuoteProjection"]["Remaining"] = True
        with self.assertRaises(ValueError):
            self.compare()
        result["QuoteProjection"]["Remaining"] = False
        result["QuoteProjection"]["Capacity"] = 512
        with self.assertRaises(ValueError):
            self.compare()

    def test_matching_frozen_candidate_mode_passes_but_unknown_policy_is_refused(self):
        settings = {"Fees": 2.5, "SlippageTicks": 1,
                    "QuoteProjection": {"PolicyVersion": "Replay.FlatRawQuoteProjection.v1", "Capacity": 512}}
        self.fixture.preset = self.fixture.write("candidate.json", settings)
        for report in (self.left, self.right):
            report["Input"]["StrategyPresetSha256"] = self.fixture.sha(self.fixture.preset)
            report["Output"]["EffectiveSettings"] = settings.copy()
            report["Output"]["Results"]["QuoteProjection"].update(Policy="Replay.FlatRawQuoteProjection.v1", Capacity=512)
        self.assertTrue(self.compare()["EconomicRepeatability"])
        settings["QuoteProjection"]["PolicyVersion"] = "Unknown.v1"
        self.fixture.preset = self.fixture.write("unknown.json", settings)
        for report in (self.left, self.right):
            report["Input"]["StrategyPresetSha256"] = self.fixture.sha(self.fixture.preset)
            report["Output"]["Results"]["QuoteProjection"]["Policy"] = "Unknown.v1"
        with self.assertRaises(ValueError):
            self.compare()

    def test_boolean_fill_values_duplicate_policy_roster_and_same_guid_spelling_refused(self):
        fill = self.right["Output"]["Results"]["Financial"]["StrategyTrades"][0]["OpeningFills"][0]
        fill["Price"] = True
        with self.assertRaises(ValueError):
            self.compare()
        fill["Price"] = 6780.25
        self.right["RequiredClosedPolicies"] = [POLICY, POLICY]
        with self.assertRaises(ValueError):
            self.compare()
        self.right["RequiredClosedPolicies"] = [POLICY]
        value = "abcdefab-0000-0000-0000-000000000001"
        for report, spelling in ((self.left, value), (self.right, value.upper())):
            for identity in (report["Accepted"], report["Terminal"], report["Output"]["Run"], report["Output"]["Completion"]):
                identity["RunId"] = spelling
        with self.assertRaises(ValueError):
            self.compare()
    def test_changed_input_cost_settings_package_or_local_engine_refused(self):
        for target, key, value in ((self.right["Input"], "InitialCapitalUsd", 60000),
            (self.right["Output"]["EffectiveSettings"], "Fees", 3),
            (self.right["RuntimePackages"]["Files"][0], "Sha256", "f" * 64)):
            old = target[key]
            target[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.compare()
            target[key] = old
        self.fixture.engine.write_bytes(b"changed")
        with self.assertRaises(ValueError):
            self.compare()

    def test_new_economic_fields_are_compared_unknown_families_refused(self):
        result = self.right["Output"]["Results"]
        result["Financial"]["NewExposure"] = 1
        self.assertFalse(self.compare()["EconomicRepeatability"])
        del result["Financial"]["NewExposure"]
        result["UnknownResults"] = {}
        with self.assertRaises(ValueError):
            self.compare()

    def test_physical_timing_and_archive_descriptors_do_not_change_economic_equality(self):
        for number, report in enumerate((self.left, self.right)):
            report["Output"]["Results"].update(Performance={"PhysicalOnly": number}, ChartArchive={"Path": str(number)})
        self.assertTrue(self.compare()["EconomicRepeatability"])

    def test_chart_on_off_comparator_remains_strictly_separate(self):
        with self.assertRaisesRegex(ValueError, "charts-on"):
            base.MODULE.compare(*self.paths(), self.fixture.source, self.fixture.preset)

    def test_cli_preserves_existing_output_and_requires_explicit_scope(self):
        left, right = self.paths()
        output = self.fixture.write("existing.json", {"Original": True})
        args = ["compare", str(left), str(right), "--source-manifest", str(self.fixture.source),
                "--strategy-preset", str(self.fixture.preset), "--evidence-kind", "Historical",
                "--required-closed-policy", POLICY, "--output", str(output)]
        with patch("sys.argv", args), self.assertRaises(FileExistsError):
            tool.main()
        self.assertEqual({"Original": True}, json.loads(output.read_text()))
        with self.assertRaises(ValueError):
            tool.compare(left, right, self.fixture.source, self.fixture.preset, "", [POLICY])


if __name__ == "__main__":
    unittest.main()
