import hashlib
import importlib.util
import json
import subprocess
import sys
from pathlib import Path
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location("chart_compare", Path(__file__).resolve().parents[1] / "Compare-BacktestingChartRuns.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class CompletedRunComparisonTests(unittest.TestCase):
    """Synthetic report fixtures test refusal/parity, not product performance."""
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.engine = self.root / "not-executed-engine.bin"
        self.engine.write_bytes(b"synthetic fixture")
        self.preset = self.write("preset.json", {"Fees": 2.5, "SlippageTicks": 1})
        self.source = self.write("source.json", {"ReplayExecutable": {"Path": str(self.engine),
            "Bytes": self.engine.stat().st_size, "Sha256": self.sha(self.engine)}})
        self.left = self.report("left", True)
        self.right = self.report("right", False)

    def sha(self, path):
        return hashlib.sha256(path.read_bytes()).hexdigest()

    def write(self, name, value):
        path = self.root / name
        path.write_text(json.dumps(value), encoding="utf-8")
        return path

    def report(self, run, charts):
        identity = {"RunId": run, "Generation": 1}
        requested = {"OperationId": run + "-operation", "StartDate": "2026-11-04", "EndDateInclusive": "2026-11-06",
            "InitialCapitalUsd": 50000, "SourceManifestSha256": self.sha(self.source), "StrategyPresetSha256": self.sha(self.preset)}
        fill = {"ExecutionFillId": run + "-fill", "ExecutionAttemptId": run + "-attempt", "ComponentId": run + "-component",
                "TradeLegId": run + "-leg", "ExternalExecutionId": run + "-external", "SignedQuantity": 1,
                "Price": 6780.25, "Commission": 2.5, "FilledAtUtc": "2026-11-04T15:00:00.1234567Z", "ContractId": "ES20261218"}
        trade = {"TradeId": run + "-trade", "Policy": "morning", "OpeningWorkflowId": run + "-workflow",
                 "DecisionId": run + "-decision", "ValueDate": "2026-11-04", "DetectorPolicy": "asymmetric", "Status": "Closed",
                 "EstablishedAtUtc": "2026-11-04T15:00:00Z", "ClosedAtUtc": "2026-11-04T15:01:00Z",
                 "OpeningFills": [fill], "ClosingFills": [fill | {"ExecutionFillId": run + "-fill2", "ExternalExecutionId": run + "-external2",
                    "SignedQuantity": -1, "Price": 6781.25, "FilledAtUtc": "2026-11-04T15:01:00Z"}]}
        financial = {"Reconciled": True, "Differences": [], "FinancialRevision": 10, "LedgerCashUsd": 50045, "EmulatorCashUsd": 50045,
                     "GrossPnlUsd": 50, "CommissionsUsd": 5, "NetPnlUsd": 45, "BrokerFills": 2, "EstablishedTrades": 1,
                     "ClosedTrades": 1, "OpenPositions": 0, "HeldCapacityRows": 0, "WorkingCapacityRows": 0, "PositionCapacityRows": 0,
                     "EmulatorLedgerSha256": run + "-opaque", "StrategyTrades": [trade],
                     "CapitalAudit": {"Verified": True, "Differences": [], "CapitalJournalCount": 1, "CapitalCashUsd": 50000,
                                      "JournalEvidenceSha256": run + "-opaque"}}
        packages = {"Version": 1, "TerminalVerified": True, "Files": [
            {"Role": role, "Bytes": 10, "Sha256": "a" * 64, "Path": run + "/" + role}
            for role in sorted(MODULE.REQUIRED_PACKAGES)]}
        return {"Version": 1, "Scope": "ActualPublicHistoricalWorker", "EvidenceKind": "Historical", "PaidData": False, "LiveOrders": False, "Result": "Passed", "RuntimePackages": packages,
                "Input": requested, "Accepted": identity, "Terminal": identity | {"Stage": "Completed", "IsTerminal": True},
                "Output": {"Run": identity, "EffectiveInput": requested, "EffectiveSettings": {"Fees": 2.5, "SlippageTicks": 1},
                           "Completion": identity | {"Outcome": "Completed", "AdmissionStopped": True, "CausalWorkDrained": True, "FinancialReconciled": True},
                           "Results": {"Subscriptions": {"Version":1,"Reconciled":True,"Differences":[],
                               "ObservedBusinessAuthorities":3,"ExpectedWorkflows":1,"ExpectedOrders":1,"ExpectedPositions":1,
                               "UnknownAuthorities":0,"ActiveBusinessLeases":0,"PendingHandoffs":0,"PendingProjectionEvents":0,"RejectedProjectionEvents":0,"PendingOutbox":0},
                               "ChartsEnabled": charts, "Replay": {"InputFrames": 100, "TimerFrames": 50,
                               "EndedAtUtc": "2026-11-06T21:00:00Z", "Stopped": False}, "SessionRange": None, "Financial": financial}}}

    def compare(self, evidence_kind="Historical"):
        return MODULE.compare(self.write("left.json", self.left), self.write("right.json", self.right), self.source, self.preset, evidence_kind)

    def controlled(self):
        for report in (self.left, self.right):
            report["EvidenceKind"] = "SyntheticControlled"
            report["Scope"] = MODULE.SCOPES["SyntheticControlled"]

    def test_controlled_requires_explicit_kind_and_retains_nonhistorical_scope(self):
        self.controlled()
        with self.assertRaises(ValueError): self.compare()
        result = self.compare("SyntheticControlled")
        self.assertTrue(result["EconomicParity"])
        self.assertEqual("SyntheticControlled", result["EvidenceKind"])
        self.assertTrue(any("remains synthetic" in value for value in result["Limitations"]))

    def test_mixed_missing_or_relabelled_scope_and_kind_refused(self):
        self.controlled()
        for field, value in (("EvidenceKind", "Historical"), ("EvidenceKind", None),
                             ("Scope", MODULE.SCOPES["Historical"]), ("Scope", None)):
            original = self.right[field]
            self.right[field] = value
            with self.assertRaises(ValueError): self.compare("SyntheticControlled")
            self.right[field] = original
        with self.assertRaises(ValueError): self.compare("unknown")
        self.left["EvidenceKind"] = self.right["EvidenceKind"] = "Historical"
        with self.assertRaises(ValueError): self.compare()  # A kind label cannot relabel a controlled scope.

    def test_controlled_failed_empty_or_unreconciled_remains_refused(self):
        self.controlled()
        for target, field, value in ((self.right, "Result", "Failed"),
                (self.right["Output"]["Results"]["Financial"], "StrategyTrades", []),
                (self.right["Output"]["Results"]["Financial"], "BrokerFills", 0),
                (self.right["Output"]["Completion"], "FinancialReconciled", False)):
            original = target[field]; target[field] = value
            with self.assertRaises(ValueError): self.compare("SyntheticControlled")
            target[field] = original

    def test_cli_explicit_controlled_and_default_historical_are_not_interchangeable(self):
        self.controlled()
        command = [sys.executable, str(SPEC.origin), str(self.write("left.json", self.left)),
            str(self.write("right.json", self.right)), "--source-manifest", str(self.source),
            "--strategy-preset", str(self.preset)]
        wrong = self.root / "wrong.json"
        self.assertNotEqual(0, subprocess.run(command + ["--output", str(wrong)], capture_output=True).returncode)
        self.assertFalse(wrong.exists())
        output = self.root / "controlled.json"
        result = subprocess.run(command + ["--evidence-kind", "SyntheticControlled", "--output", str(output)], capture_output=True)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("SyntheticControlled", json.loads(output.read_text())["EvidenceKind"])

    def test_matching_economics_with_different_ids_pass_and_duration_unavailable(self):
        result = self.compare()
        self.assertTrue(result["EconomicParity"])
        self.assertEqual("Unavailable", result["PhysicalReplayDuration"]["Status"])

    def test_missing_failed_unknown_or_pending_subscription_proof_is_refused(self):
        result=self.right["Output"]["Results"]; proof=result.pop("Subscriptions")
        with self.assertRaises(ValueError): self.compare()
        result["Subscriptions"]=proof
        for field,value in (("Version",True),("Reconciled",False),("Differences",["unreleased"]),
                ("ExpectedWorkflows",0),("ExpectedOrders",0),("ExpectedPositions",0),("ObservedBusinessAuthorities",2),
                ("UnknownAuthorities",1),("ActiveBusinessLeases",1),("PendingHandoffs",1),("PendingProjectionEvents",1),("RejectedProjectionEvents",1),("RejectedProjectionEvents",True),("RejectedProjectionEvents",-1),("PendingOutbox",1),
                ("ExpectedOrders",True),("ExpectedOrders",-1)):
            original=proof[field];proof[field]=value
            with self.assertRaises(ValueError,msg=field):self.compare()
            proof[field]=original
        removed=proof.pop("RejectedProjectionEvents")
        with self.assertRaises(ValueError):self.compare()
        proof["RejectedProjectionEvents"]=removed
        proof["UnreviewedRawDigest"]="opaque"
        with self.assertRaises(ValueError):self.compare()

    def test_different_valid_subscription_counts_are_compared_as_semantic_data(self):
        self.right["Output"]["Results"]["Subscriptions"]["ObservedBusinessAuthorities"]=4
        self.assertFalse(self.compare()["EconomicParity"])

    def test_stopped_failed_or_unreconciled_refused(self):
        for target, field, value in ((self.right, "Result", "Failed"), (self.right["Terminal"], "Stage", "Stopped"),
                (self.right["Output"]["Completion"], "CausalWorkDrained", False),
                (self.right["Output"]["Results"]["Financial"], "Reconciled", False)):
            original = target[field]
            target[field] = value
            with self.assertRaises(ValueError): self.compare()
            target[field] = original

    def test_mismatched_capital_source_preset_dates_refused(self):
        for field in ("InitialCapitalUsd", "SourceManifestSha256", "StrategyPresetSha256", "StartDate", "EndDateInclusive"):
            original = self.right["Input"][field]
            self.right["Input"][field] = "different"
            with self.assertRaises(ValueError): self.compare()
            self.right["Input"][field] = original

    def test_same_chart_mode_identity_mismatch_and_missing_trade_proof_refused(self):
        self.right["Output"]["Results"]["ChartsEnabled"] = True
        with self.assertRaises(ValueError): self.compare()
        self.right["Output"]["Results"]["ChartsEnabled"] = False
        self.right["Output"]["Completion"]["RunId"] = "foreign"
        with self.assertRaises(ValueError): self.compare()
        self.right["Output"]["Completion"]["RunId"] = "right"
        self.right["Output"]["Results"]["Financial"]["StrategyTrades"] = []
        with self.assertRaises(ValueError): self.compare()

    def test_mutated_engine_or_preset_files_refused(self):
        self.engine.write_bytes(b"changed")
        with self.assertRaises(ValueError): self.compare()
        self.engine.write_bytes(b"synthetic fixture")
        self.preset.write_text("{}", encoding="utf-8")
        with self.assertRaises(ValueError): self.compare()

    def test_prices_fees_outcomes_quantity_clock_and_seventh_tick_not_normalized(self):
        results = self.right["Output"]["Results"]
        for target, field, value in ((results["Replay"], "EndedAtUtc", "2026-11-06T21:00:01Z"),
                (results["Financial"], "NetPnlUsd", 44),
                (results["Financial"]["StrategyTrades"][0]["OpeningFills"][0], "FilledAtUtc", "2026-11-04T15:00:00.1234568Z"),
                (results["Financial"]["StrategyTrades"][0]["OpeningFills"][0], "Price", 6780.50),
                (results["Financial"]["StrategyTrades"][0]["OpeningFills"][0], "Commission", 3),
                (results["Financial"]["StrategyTrades"][0]["OpeningFills"][0], "SignedQuantity", 2)):
            original = target[field]
            target[field] = value
            self.assertFalse(self.compare()["EconomicParity"])
            target[field] = original

    def test_duplicate_execution_relationship_not_hidden(self):
        fills = self.right["Output"]["Results"]["Financial"]["StrategyTrades"][0]
        fills["ClosingFills"][0]["ExternalExecutionId"] = fills["OpeningFills"][0]["ExternalExecutionId"]
        self.assertFalse(self.compare()["EconomicParity"])

    def test_new_unrecognized_economic_fields_are_compared(self):
        self.right["Output"]["Results"]["Financial"]["NewRiskExposure"] = 10
        self.assertFalse(self.compare()["EconomicParity"])

    def test_duplicate_case_keys_refused_and_exact_decimals_preserved(self):
        path = self.root / "ambiguous.json"
        path.write_text('{"Price":1,"price":2}', encoding="utf-8")
        with self.assertRaises(ValueError): MODULE.read_json(path)
        path.write_text('{"value":0.123456789012345678901}', encoding="utf-8")
        self.assertEqual("0.123456789012345678901", str(MODULE.read_json(path)["value"]))

    def test_captured_worker_measurements_and_scope(self):
        for report, wall, enabled in ((self.left, 110, True), (self.right, 100, False)):
            report["Output"]["Results"]["Performance"] = {"Version": 1, "Phase": "ReplayThroughCausalDrain",
                "ReplayWallMilliseconds": wall, "ProcessCpuMilliseconds": 50, "ManagedAllocatedBytes": 10000,
                "ThroughReconciliationAndArchiveWallMilliseconds": wall + 20,
                "IncludesConcurrentObserver": enabled, "ExcludesStartupAndWarmup": True}
        result = self.compare()
        self.assertTrue(result["EconomicParity"])
        self.assertEqual("Captured", result["PhysicalReplayDuration"]["Status"])
        self.assertEqual(10, result["PhysicalReplayDuration"]["ReplayWallPercentChange"])
        self.left["Output"]["Results"]["Performance"]["ExcludesStartupAndWarmup"] = False
        with self.assertRaises(ValueError): self.compare()

    def test_one_missing_measurement_does_not_invent_timing(self):
        self.left["Output"]["Results"]["Performance"] = {"ReplayWallMilliseconds": 100}
        # An absent second measurement must not become an inferred duration.
        self.left["Output"]["Results"].pop("Performance")
        self.right["Output"]["Results"]["Performance"] = {"ReplayWallMilliseconds": 100}
        self.assertEqual("Unavailable", self.compare()["PhysicalReplayDuration"]["Status"])

    def test_runtime_core_change_or_missing_terminal_receipt_refuses_comparison(self):
        receipt = self.right["RuntimePackages"]
        core = next(file for file in receipt["Files"] if file["Role"].endswith("Core.dll"))
        core["Sha256"] = "b" * 64
        with self.assertRaisesRegex(ValueError, "package hashes/sizes differ"): self.compare()
        core["Sha256"] = "a" * 64
        receipt["TerminalVerified"] = False
        with self.assertRaisesRegex(ValueError, "verified unchanged"): self.compare()
        self.right.pop("RuntimePackages")
        with self.assertRaisesRegex(ValueError, "verified unchanged"): self.compare()

    def test_runtime_roles_and_sizes_are_exact_paths_are_diagnostic_only(self):
        self.assertTrue(self.compare()["EconomicParity"])
        self.right["RuntimePackages"]["Files"][0]["Bytes"] += 1
        with self.assertRaises(ValueError): self.compare()


if __name__ == "__main__":
    unittest.main()
