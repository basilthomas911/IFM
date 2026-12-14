"""Pure synthetic file/report fixtures; no runtime, DB, lifecycle or package scan."""
import copy
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    result = importlib.util.module_from_spec(spec); spec.loader.exec_module(result); return result


HERE = Path(__file__).parent
compare = load("managed_technical_tests", HERE.parent / "Compare-BacktestingManagedTechnicalPrefixes.py")
fixtures = load("managed_technical_fixtures", HERE / "test_technical_performance_collector.py")


class ManagedTechnicalComparisonTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(); self.addCleanup(self.temp.cleanup)
        root = Path(self.temp.name)
        self.proofs = {}; self.reports = []
        engine = {"Path": str(root / "native.exe"), "Bytes": 10, "Sha256": compare.NATIVE}
        dataset = {"ReplayExecutable": engine, "NativeLibrary": {"Sha256": compare.LIBRARY},
            "BusinessStartUtc": "2026-11-03T23:05:02.5246056Z", "BusinessExclusiveEndUtc": "2026-11-03T23:06:02.5246056Z",
            "MarketArchives": [{"Sha256": "8" * 64}], "Definitions": {"Sha256": "9" * 64}, "Calendar": {"Sha256": "7" * 64}}
        for index in range(2):
            f = fixtures.TechnicalCollectorTests(); f.setUp()
            run = f"00000000-0000-0000-0000-{index+1:012d}"
            operation = f"00000000-0000-0000-0000-{index+11:012d}"
            f.accepted.update(runid=run, operationid=operation, requestsha256=("a" if index == 0 else "d") * 64,
                targetregistrysha256=("b" if index == 0 else "c") * 64)
            f.input.update(OperationId=operation, SourceManifestSha256=compare.SOURCE, StrategyPresetSha256=compare.PRESET)
            f.proof.update(DerivedDataset={"Path": str(root / "same-source.json"), "Bytes": 10, "Sha256": compare.SOURCE},
                StrategyPreset={"Path": str(root / "same-preset.json"), "Bytes": 10, "Sha256": compare.PRESET},
                OriginalDataset={"Path": str(root / "same-original.json"), "Sha256": "6" * 64},
                BusinessExclusiveEndUtc=dataset["BusinessExclusiveEndUtc"])
            f.output["run"] = {**f.accepted, "stage": "Completed", "isterminal": True}
            f.output["completion"].update(f.accepted)
            replay_op = compare.collector.module("managed_test_effect", "Read-BacktestingTechnicalZeroOrders.py").replay_operation_id(run, 1, f.accepted["targetregistrysha256"])
            f.output["completion"]["operationid"] = replay_op
            f.output["results"]["replay"].update(inputFrames=2040, timerFrames=240, endedAtUtc=dataset["BusinessExclusiveEndUtc"])
            f.output["results"]["performance"].update(replayWallMilliseconds=20 if index == 0 else 10,
                throughReconciliationAndArchiveWallMilliseconds=21 if index == 0 else 11)
            f.output["results"]["financial"]["unrealizedPnlUsd"] = 0
            f.output["results"]["financial"]["capitalAudit"]["differences"] = []
            f.output["results"]["requiredProjections"] = {"version": 1, "reconciled": True, "differences": [],
                "sourceFence": 100, "sourcesInspected": 100, "requiredSources": 20, "completed": 20,
                "alreadyCompleted": 0, "superseded": 0, "contractPlanSha256": "5" * 64, **dict.fromkeys(compare.REQUIRED_ZEROS, 0)}
            f.output["results"]["quoteProjection"] = {"Policy": "Replay.FlatRawQuoteProjection.v1", "Capacity": 512,
                "Remaining": False, "NativeAndInlineBrokerEveryRawRecord": True}
            f.zero.update(Version=1, PortfolioId=101, FundId=701, RunId=run, RequestSha256=f.accepted["requestsha256"], TargetRegistrySha256=f.accepted["targetregistrysha256"],
                StartOperationId=operation, ReplayOperationId=replay_op, ReadOnly=True, ActorQueries=False, DatabaseWrites=False,
                SnapshotIsolation="RepeatableRead", EmulatorOrderCount=0, EmulatorPositionCount=0, EmulatorObservationCount=0,
                EmulatorFileBytesSha256="4" * 64)
            f.packages = [{"Role": role, "Path": str(root / role.replace("/", "_")), "Bytes": 10,
                "Sha256": compare.UI if role == "UiExecutable" else (("e" if index == 0 else "f") * 64)}
                for role in ["WorkerExecutable", "UiExecutable", "Worker/TomasAI.IFM.Runtime.dll", "Host/TomasAI.IFM.Control.dll"]]
            f.packages.append({"Role": "NativeReplayExecutable", **engine})
            result = f.validate()
            result.update(ProvenancePath=str(index), RuntimePackagesBefore=f.packages, IdempotentStartRetry=True,
                OriginalControllerOutput=f.output, OriginalControllerTerminalStatus={"worker": None, "activeRun": None,
                    "currentRun": copy.deepcopy(f.output["run"])})
            self.proofs[str(index)] = (copy.deepcopy(f.proof), copy.deepcopy(dataset), copy.deepcopy(f.settings))
            self.reports.append(result)
        identities = {p["Role"]: {k: p[k] for k in ("Bytes", "Sha256")} for p in self.reports[0]["RuntimePackages"] if p["Role"] != "NativeReplayExecutable"}
        self.protocol = {"Version": 2, "Scope": compare.SCOPE, "SourceManifestSha256": compare.SOURCE, "StrategyPresetSha256": compare.PRESET,
            "NativeExecutableSha256": compare.NATIVE, "NativeLibrarySha256": compare.LIBRARY, "UiExecutableSha256": compare.UI,
            "ExpectedInputFrames": 2040, "ExpectedTimerFrames": 240, "InitialCapitalUsd": 50000,
            "ExpectedBusinessStartUtc": dataset["BusinessStartUtc"], "ExpectedEndUtc": dataset["BusinessExclusiveEndUtc"],
            "StartDate": "2026-11-04", "EndDateInclusive": "2026-11-04", "RequireAllThreeReconciliations": True,
            "BaselinePackageIdentities": identities, "AllowedManagedRoles": [k for k in identities if k != "UiExecutable"],
            **dict.fromkeys(["TradingAcceptance", "FullDayAcceptance", "FourTimesTargetQualified", "SourceDataOrStrategyChangesAllowed", "PaidData", "LiveOrders"], False)}

    def run_compare(self, **kwargs):
        return compare.compare(*self.reports, self.protocol, provenance_reader=lambda p: self.proofs[p], **kwargs)

    def mutate_package(self, role, key, value, index=1):
        for group in ("RuntimePackages", "RuntimePackagesBefore"):
            next(p for p in self.reports[index][group] if p["Role"] == role)[key] = value

    def test_managed_only_pair_reports_observed_ratio_without_acceptance(self):
        result = self.run_compare()
        self.assertEqual("Comparable", result["Result"])
        self.assertEqual(2, result["Metrics"]["replaywallmilliseconds"]["ObservedBaselineOverCandidateRatio"])
        self.assertEqual(-50, result["Metrics"]["replaywallmilliseconds"]["ChangePercent"])
        for key in ("TradingAcceptance", "FullDayAcceptance", "FourTimesTargetQualified"): self.assertFalse(result[key])
        self.assertEqual("NoCoverage", result["OwnerMeters"]["Baseline"]["Availability"])

    def test_existing_distinct_native_contract_is_not_relaxed(self):
        with self.assertRaises(ValueError): compare.existing.compare(*self.reports, compare.NATIVE, compare.NATIVE)

    def test_ui_native_and_unexpected_managed_paths_cannot_change(self):
        for role in ("UiExecutable", "NativeReplayExecutable", "Worker/TomasAI.IFM.Runtime.dll"):
            original = copy.deepcopy(self.reports)
            self.mutate_package(role, "Sha256" if role != "Worker/TomasAI.IFM.Runtime.dll" else "Path", "1" * 64)
            with self.subTest(role=role), self.assertRaises(ValueError): self.run_compare()
            self.reports = original

    def test_baseline_is_exact_qualified_package_not_merely_allowed_role(self):
        self.mutate_package("Worker/TomasAI.IFM.Runtime.dll", "Sha256", "1" * 64, 0)
        with self.assertRaises(ValueError): self.run_compare()

    def test_missing_extra_and_unchanged_package_cohorts_rejected(self):
        for action in ("missing", "extra", "same"):
            saved = copy.deepcopy(self.reports)
            for group in ("RuntimePackages", "RuntimePackagesBefore"):
                if action == "missing": self.reports[1][group].pop(2)
                elif action == "extra": self.reports[1][group].append({"Role": "Worker/foreign.dll", "Path": "foreign", "Bytes": 1, "Sha256": "2" * 64})
                else: self.reports[1][group] = copy.deepcopy(self.reports[0][group])
            with self.subTest(action=action), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved

    def test_failure_unjoined_foreign_or_completion_rejection_rejected(self):
        for field, value in (("worker", {}), ("failure", {"Code": "original"}), ("CompletionUnavailable", {"Code": "missing"})):
            saved = copy.deepcopy(self.reports); self.reports[1]["OriginalControllerOutput"][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved
        self.reports[1]["OriginalControllerTerminalStatus"]["currentRun"]["targetregistrysha256"] = "9" * 64
        with self.assertRaises(ValueError): self.run_compare()

    def test_input_source_preset_and_settings_mutations_rejected(self):
        for field, value in (("SourceManifestSha256", "9" * 64), ("StrategyPresetSha256", "8" * 64), ("InitialCapitalUsd", True), ("EndDateInclusive", "2026-11-05")):
            saved = copy.deepcopy(self.reports); self.reports[1]["Input"][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved

    def test_exact_raw_timer_and_100ns_end_fence(self):
        for field, value in (("inputFrames", 2041), ("timerFrames", True), ("endedAtUtc", "2026-11-03T23:06:02.5246055Z")):
            saved = copy.deepcopy(self.reports); self.reports[1]["OriginalControllerOutput"]["results"]["replay"][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved

    def test_all_required_issue_counts_missing_boolean_or_positive_rejected(self):
        for field in compare.REQUIRED_ZEROS:
            for value in (1, True, -1, None):
                saved = copy.deepcopy(self.reports)
                self.reports[1]["OriginalControllerOutput"]["results"]["requiredProjections"][field] = value
                with self.subTest(field=field, value=value), self.assertRaises(ValueError): self.run_compare()
                self.reports = saved

    def test_individually_valid_but_different_required_facts_not_normalized(self):
        required = self.reports[1]["OriginalControllerOutput"]["results"]["requiredProjections"]
        required.update(requiredSources=21, completed=21)
        with self.assertRaises(ValueError): self.run_compare()

    def test_cash_fee_subscription_and_independent_audit_changes_rejected(self):
        mutations = [("financial", "netPnlUsd", 1), ("financial", "commissionsUsd", 1),
            ("subscriptions", "rejectedprojectionevents", 1)]
        for group, field, value in mutations:
            saved = copy.deepcopy(self.reports); self.reports[1]["OriginalControllerOutput"]["results"][group][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved
        self.reports[1]["ZeroOrderAudit"]["ReadOnly"] = False
        with self.assertRaises(ValueError): self.run_compare()

    def test_saved_measurement_cannot_disagree_with_original_evidence(self):
        self.reports[1]["Performance"]["replaywallmilliseconds"] = 1
        with self.assertRaises(ValueError): self.run_compare()

    def test_full_data_native_library_and_provenance_are_exact(self):
        for field in ("MarketArchives", "Definitions", "Calendar", "NativeLibrary"):
            saved = copy.deepcopy(self.proofs); self.proofs["1"][1][field] = {"Sha256": "3" * 64}
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.proofs = saved

    def add_owner(self, dropped=0):
        report = self.reports[1]
        artifact = {"Scope": {**report["Accepted"], "SourceManifestSha256": compare.SOURCE, "StrategyPresetSha256": compare.PRESET},
            "ExcludesStartupAndWarmup": True, "MeasurementsAreOverlappingNotAdditive": True,
            "Timings": {"Version": 1, "PhysicalDiagnosticsOnly": True, "DroppedMeasurements": dropped,
                "Measurements": [{"Instrument": "ifm.actor.stage.duration", "Unit": "ms", "Tags": "stage=persistence", "Count": 2, "Total": 7, "Maximum": 5}]}}
        path = Path(self.temp.name) / "original-owner.json"; raw = json.dumps(artifact).encode(); path.write_bytes(raw)
        report["OriginalControllerOutput"]["results"]["performance"]["OwnerMeterTimings"] = {"Availability": "Ready", "Path": str(path), "Sha256": hashlib.sha256(raw).hexdigest()}
        report["Performance"] = compare.collector.lower(report["OriginalControllerOutput"])["results"]["performance"]
        return path, artifact

    def test_actual_owner_file_is_hash_scope_bound_and_overlap_explicit(self):
        self.add_owner()
        value = self.run_compare()["OwnerMeters"]["Candidate"]
        self.assertEqual("Ready", value["Availability"]); self.assertTrue(value["MeasurementsAreOverlappingNotAdditive"])
        self.assertEqual(7, value["Measurements"][0]["total"])

    def test_owner_loss_is_partial_and_not_fabricated_as_complete(self):
        self.add_owner(dropped=2)
        value = self.run_compare()["OwnerMeters"]["Candidate"]
        self.assertEqual("Partial", value["Availability"]); self.assertEqual(2, value["DroppedMeasurements"])

    def test_original_unavailable_owner_diagnostics_remain_unavailable(self):
        report = self.reports[1]
        report["OriginalControllerOutput"]["results"]["performance"]["OwnerMeterTimings"] = {
            "Availability": "Unavailable", "Path": None, "Sha256": None, "ErrorType": "IOError"}
        report["Performance"] = compare.collector.lower(report["OriginalControllerOutput"])["results"]["performance"]
        self.assertEqual("Unavailable", self.run_compare()["OwnerMeters"]["Candidate"]["Availability"])
        report["OriginalControllerOutput"]["results"]["performance"]["OwnerMeterTimings"]["Availability"] = "Ready"
        report["Performance"] = compare.collector.lower(report["OriginalControllerOutput"])["results"]["performance"]
        with self.assertRaises(ValueError): self.run_compare()

    def test_extra_or_boolean_independent_counts_and_foreign_financial_owner_rejected(self):
        for key, value in (("TradeOrders", True), ("UnexpectedBusinessCount", 1)):
            saved = copy.deepcopy(self.reports); self.reports[1]["ZeroOrderAudit"]["Counts"][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): self.run_compare()
            self.reports = saved
        self.reports[1]["ZeroOrderAudit"]["PortfolioId"] = 999
        with self.assertRaises(ValueError): self.run_compare()

    def test_owner_tamper_crossrun_and_unrecorded_baseline_override_rejected(self):
        path, artifact = self.add_owner(); path.write_bytes(b'changed')
        with self.assertRaises(ValueError): self.run_compare()
        artifact["Scope"]["runid"] = "foreign"; raw = json.dumps(artifact).encode(); path.write_bytes(raw)
        descriptor = self.reports[1]["OriginalControllerOutput"]["results"]["performance"]["OwnerMeterTimings"]
        descriptor["Sha256"] = hashlib.sha256(raw).hexdigest()
        self.reports[1]["Performance"] = compare.collector.lower(self.reports[1]["OriginalControllerOutput"])["results"]["performance"]
        with self.assertRaises(ValueError): self.run_compare()
        with self.assertRaises(ValueError): compare.owner_meters(self.reports[0], path)

    def test_predeclaration_cannot_allow_ui_source_or_target_acceptance(self):
        for field, value in (("UiExecutableSha256", "1" * 64), ("FourTimesTargetQualified", True), ("ExpectedInputFrames", True)):
            old = self.protocol[field]; self.protocol[field] = value
            with self.subTest(field=field), self.assertRaises(ValueError): self.run_compare()
            self.protocol[field] = old
        self.protocol["AllowedManagedRoles"].append("UiExecutable")
        with self.assertRaises(ValueError): self.run_compare()

    def test_duplicate_json_bounds_and_create_new_output(self):
        p = Path(self.temp.name) / "data.json"; p.write_text('{"a":1,"a":2}')
        with self.assertRaises(ValueError): compare.read_file(p)
        p.write_text('[]' * 20)
        with self.assertRaises(ValueError): compare.read_file(p, 3)
        p.write_text('original')
        with self.assertRaises(FileExistsError): compare.write_report(p, {})
        self.assertEqual('original', p.read_text())


if __name__ == "__main__": unittest.main()
