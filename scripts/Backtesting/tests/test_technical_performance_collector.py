"""Technical collector guards; no actual controller, lifecycle, DB or packages."""
import copy
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("technical_collector_tests", Path(__file__).resolve().parents[1] / "Measure-BacktestingTechnicalPrefix.py")
collector = importlib.util.module_from_spec(spec); spec.loader.exec_module(collector)


class TechnicalCollectorTests(unittest.TestCase):
    def setUp(self):
        self.run = "00000000-0000-0000-0000-000000000001"; operation = "00000000-0000-0000-0000-000000000002"
        self.accepted = dict(runid=self.run, generation=1, requestsha256="a" * 64, targetregistrysha256="b" * 64, operationid=operation)
        self.replay_operation = collector.module("technical_zero_orders", "Read-BacktestingTechnicalZeroOrders.py").replay_operation_id(
            self.run, 1, self.accepted["targetregistrysha256"])
        self.input = dict(OperationId=operation, StartDate="2026-11-04", EndDateInclusive="2026-11-04", InitialCapitalUsd=50000,
                          SourceManifestSha256="c" * 64, StrategyPresetSha256="d" * 64)
        self.proof = dict(Scope=collector.SCOPE, SourceEvidenceKind="Historical", StrategyAcceptanceQualified=False,
            DerivedDataset=dict(Sha256="c" * 64), StrategyPreset=dict(Sha256="d" * 64),
            BusinessExclusiveEndUtc="2026-11-03T23:05:07.5246056+00:00")
        self.settings = {"Commission": 1, "SlippageTicks": 1, "PhysicalLifetime": "12:00:00"}
        self.output = {"run": {**self.accepted, "stage": "Completed", "isterminal": True}, "worker": None,
            "effectiveSettings": self.settings,
            "effectiveInput": self.input, "completion": {**self.accepted, "operationid": self.replay_operation, "outcome": "Completed", "admissionStopped": True,
                "causalWorkDrained": True, "financialReconciled": True},
            "results": {"replay": {"inputFrames": 25, "timerFrames": 12, "stopped": False, "endedAtUtc": self.proof["BusinessExclusiveEndUtc"]},
                "financial": {"reconciled": True, "differences": [], "strategyTrades": [], "ledgerCashUsd": 50000, "emulatorCashUsd": 50000,
                    "capitalAudit": {"verified": True, "capitalJournalCount": 1, "journalCount": 1, "capitalCashUsd": 50000}},
                "performance": {"phase": "ReplayThroughCausalDrain", "excludesStartupAndWarmup": True, "includesConcurrentObserver": True,
                    "replayWallMilliseconds": 20, "processCpuMilliseconds": 4, "managedAllocatedBytes": 100,
                    "throughReconciliationAndArchiveWallMilliseconds": 21}}}
        financial = self.output["results"]["financial"]
        for key in ["brokerFills", "establishedTrades", "closedTrades", "openPositions", "heldCapacityRows", "workingCapacityRows", "positionCapacityRows",
                    "grossPnlUsd", "commissionsUsd", "netPnlUsd", "marginHeldUsd", "cashFundingReservedUsd", "fundingAboveMarginUsd", "financialMarginReservedUsd"]:
            financial[key] = 0
        self.zero = dict(Verified=True, RunId=self.run, Generation=1, RequestSha256="a" * 64, TargetRegistrySha256="b" * 64,
                         Counts=dict.fromkeys(collector.ZERO_COUNTS, 0))
        self.output["results"]["subscriptions"] = {"version": 1, "reconciled": True, "differences": [],
            **dict.fromkeys(collector.SUBSCRIPTION_ZERO_COUNTS, 0)}
        self.packages = [{"Role": "Worker", "Sha256": "e" * 64}]

    def validate(self, output=None, proof=None, zero=None, after=None):
        return collector.validate_terminal(output or self.output, self.accepted, self.input, proof or self.proof,
            self.packages, self.packages if after is None else after, zero or self.zero, self.settings)

    def test_only_explicit_measured_technical_result_never_strategy_pass(self):
        result = self.validate()
        self.assertEqual("Measured", result["Result"]); self.assertEqual(collector.SCOPE, result["Scope"])
        self.assertFalse(result["StrategyAcceptanceQualified"]); self.assertFalse(result["P4P7TradingAcceptance"])

    def test_failed_stopped_undrained_or_unreconciled_rejected(self):
        cases = [("run", "stage", "Failed"), ("completion", "outcome", "Stopped"),
                 ("completion", "causalWorkDrained", False), ("completion", "financialReconciled", False)]
        for group, key, value in cases:
            out = copy.deepcopy(self.output); out[group][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): self.validate(out)

    def test_nonzero_trade_fee_cash_capacity_or_extra_funding_rejected(self):
        for key, value in [("brokerFills", 1), ("establishedTrades", 1), ("openPositions", 1), ("netPnlUsd", 1),
                           ("commissionsUsd", 1), ("workingCapacityRows", 1), ("marginHeldUsd", 1), ("ledgerCashUsd", 50001)]:
            out = copy.deepcopy(self.output); out["results"]["financial"][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): self.validate(out)
        out = copy.deepcopy(self.output); out["results"]["financial"]["capitalAudit"]["capitalJournalCount"] = 2
        with self.assertRaises(ValueError): self.validate(out)

    def test_nonzero_missing_or_foreign_independent_order_audit_rejected(self):
        for key, value in [("Verified", False), ("RunId", "foreign"), ("RequestSha256", "f" * 64)]:
            zero = copy.deepcopy(self.zero); zero[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): self.validate(zero=zero)
        for count in collector.ZERO_COUNTS:
            zero = copy.deepcopy(self.zero); zero["Counts"][count] = 1
            with self.subTest(count=count), self.assertRaises(ValueError): self.validate(zero=zero)
        zero = copy.deepcopy(self.zero); del zero["Counts"]["TradeOrders"]
        with self.assertRaises(ValueError): self.validate(zero=zero)

    def test_scope_frozen_inputs_end_and_packages_fenced(self):
        for key, value in [("Scope", "HistoricalStrategyAcceptance"), ("SourceEvidenceKind", "SyntheticControlled"),
                           ("StrategyAcceptanceQualified", True)]:
            proof = copy.deepcopy(self.proof); proof[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): self.validate(proof=proof)
        out = copy.deepcopy(self.output); out["effectiveInput"]["StrategyPresetSha256"] = "f" * 64
        with self.assertRaises(ValueError): self.validate(out)
        out = copy.deepcopy(self.output); out["effectiveSettings"]["Commission"] = 2
        with self.assertRaises(ValueError): self.validate(out)
        out = copy.deepcopy(self.output); out["results"]["replay"]["endedAtUtc"] = "2026-11-03T23:05:07.5246055Z"
        with self.assertRaises(ValueError): self.validate(out)
        with self.assertRaises(ValueError): self.validate(after=[{"Role": "Worker", "Sha256": "f" * 64}])

    def test_start_retry_must_preserve_all_actual_identities(self):
        collector.validate_accepted(self.accepted, self.accepted, self.input)
        for key in ["runid", "generation", "requestsha256", "targetregistrysha256", "operationid"]:
            retry = copy.deepcopy(self.accepted); retry[key] = 2 if key == "generation" else "foreign"
            with self.subTest(key=key), self.assertRaises(ValueError): collector.validate_accepted(self.accepted, retry, self.input)

    def test_start_and_replay_effect_are_distinct_authenticated_operation_roles(self):
        self.assertNotEqual(self.accepted["operationid"], self.replay_operation)
        self.validate()
        for operation in [self.accepted["operationid"], "00000000-0000-0000-0000-000000000009", None]:
            out = copy.deepcopy(self.output); out["completion"]["operationid"] = operation
            with self.subTest(operation=operation), self.assertRaises(ValueError): self.validate(out)

    def test_technical_zero_subscription_proof_cannot_waive_pending_rejected_or_unknown_sources(self):
        for key in collector.SUBSCRIPTION_ZERO_COUNTS:
            for value in [1, True, -1, None]:
                out = copy.deepcopy(self.output); out["results"]["subscriptions"][key] = value
                with self.subTest(key=key, value=value), self.assertRaises(ValueError): self.validate(out)
        for key in ["version", "reconciled", "differences", "rejectedprojectionevents"]:
            out = copy.deepcopy(self.output); del out["results"]["subscriptions"][key]
            with self.subTest(missing=key), self.assertRaises(ValueError): self.validate(out)
        out = copy.deepcopy(self.output); del out["results"]["subscriptions"]
        with self.assertRaises(ValueError): self.validate(out)

    def test_boolean_capital_counts_are_not_one_original_journal(self):
        for key in ["capitalJournalCount", "journalCount"]:
            out = copy.deepcopy(self.output); out["results"]["financial"]["capitalAudit"][key] = True
            with self.subTest(key=key), self.assertRaises(ValueError): self.validate(out)

    def test_range_variant_requires_actual_exact_capable_native_receipt(self):
        executable = {"Sha256": "e" * 64}
        receipt = {"Version": 1, "RunId": self.run, "Generation": 1, "ExecutableSha256": "e" * 64,
            "ProviderFree": True, "SupportsArchiveWindow": True}
        collector.validate_window_receipt(receipt, self.accepted, executable)
        for key, value in [("Version", True), ("RunId", "foreign"), ("Generation", 2), ("Generation", True),
                           ("ExecutableSha256", "f" * 64), ("ProviderFree", False), ("SupportsArchiveWindow", False)]:
            changed = dict(receipt); changed[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): collector.validate_window_receipt(changed, self.accepted, executable)

    def test_public_collector_retries_same_start_then_reads_joined_output_and_zero_audit(self):
        self._public_collector_case(False)

    def test_failure_retains_prestart_package_snapshot_and_original_joined_output(self):
        self._public_collector_case(True)

    def _public_collector_case(self, fail_audit):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary); (root / "qualification").mkdir()
            engine = root / "engine.exe"; engine.write_bytes(b"tiny test artifact; never executed")
            def ref(path):
                raw = path.read_bytes(); return {"Path": str(path), "Bytes": len(raw), "Sha256": collector.prefix.sha(raw)}
            base = root / "calendar.json"; base.write_text('{"AsOfUtc":"2026-11-03T23:05:00Z"}')
            original = {"Version": 1, "ValueDate": "2026-11-04", "InitialHistoryStartUtc": "2026-11-03T23:00:00Z",
                "BusinessStartUtc": "2026-11-03T23:05:02.5246056Z", "BusinessExclusiveEndUtc": "2026-11-04T22:00:00Z",
                "EconomicCalendar": ref(base), "ReplayExecutable": ref(engine), "MarketArchives": [{"Original": True}]}
            source = root / "original.json"; source.write_text(json.dumps(original))
            preset = root / "preset.json"; preset.write_text(json.dumps(self.settings))
            proof = collector.prefix.build(source, ref(source)["Sha256"], preset, ref(preset)["Sha256"], root / "review")
            config = root / "config.json"; config.write_text(json.dumps({"StateRoot": str(root)}))
            calls = []; output = copy.deepcopy(self.output); packages = self.packages; zero = copy.deepcopy(self.zero)
            test = self
            class FakeControl:
                input = None
                def call(self, route, body=None):
                    calls.append((route, copy.deepcopy(body)))
                    if route == "/status":
                        return {"mode": "Backtesting", "bootstrapReady": True, "canStart": True,
                            "worker": None, "activeRun": None, "currentRun": {"runId": test.run}}
                    if route == "/inputs": return [{"name": collector.prefix.NAME,
                        "sourceManifestSha256": proof["DerivedDataset"]["Sha256"], "strategyPresetSha256": proof["StrategyPreset"]["Sha256"],
                        "firstDate": "2026-11-04", "lastDate": "2026-11-04"}]
                    if route == "/start":
                        if self.input is None: self.input = body
                        else: test.assertEqual(self.input, body)
                        return {**test.accepted, "operationid": body["OperationId"]}
                    if route.endswith("/output"):
                        result = copy.deepcopy(output); result["effectiveInput"] = self.input
                        result["run"]["operationid"] = self.input["OperationId"]
                        result["completion"]["operationid"] = collector.module("technical_zero_orders", "Read-BacktestingTechnicalZeroOrders.py").replay_operation_id(
                            test.run, 1, test.accepted["targetregistrysha256"])
                        return result
                    if route == "/runs/" + test.run:
                        return {**test.accepted, "isterminal": True, "revision": 5}
                    raise AssertionError("Unexpected mutation/route: " + route)
            invocation_dir = root / "control" / "workers" / collector.uuid.UUID(self.run).hex; invocation_dir.mkdir(parents=True)
            (invocation_dir / "invocation.json").write_text('{"ActualFixture":"test-only"}')
            client = FakeControl()
            def audit(config, invocation, received):
                test.assertEqual("test-only", invocation["ActualFixture"])
                test.assertEqual(2, len([call for call in calls if call[0] == "/start"]))
                test.assertEqual("Completed", received["completion"]["outcome"])
                if fail_audit:
                    raise ValueError("Deliberate independent audit rejection")
                return zero
            if fail_audit:
                failed_report = root / "qualification" / "failed.json"
                with self.assertRaisesRegex(ValueError, "Deliberate independent audit rejection"):
                    collector.collect(config, root / "review" / "TECHNICAL-prefix-provenance.json", "50000",
                        failed_report, 30, control_factory=lambda _: client, packages=lambda _: packages, zero_reader=audit)
                failed = json.loads(failed_report.read_text())
                self.assertEqual("Failed", failed["Result"])
                self.assertEqual(packages + [collector.native_snapshot(original)], failed["RuntimePackagesBefore"])
                self.assertEqual("Completed", failed["OriginalControllerOutput"]["completion"]["outcome"])
                self.assertEqual(self.run, failed["Accepted"]["runid"])
                self.assertIsNone(failed["OriginalControllerTerminalStatus"]["worker"])
                self.assertFalse(any(call[0] == "/stop" for call in calls))
                return
            result = collector.collect(config, root / "review" / "TECHNICAL-prefix-provenance.json", "50000",
                root / "qualification" / "new.json", 30, control_factory=lambda _: client, packages=lambda _: packages, zero_reader=audit)
            self.assertEqual("Measured", result["Result"]); self.assertTrue(result["IdempotentStartRetry"])
            self.assertEqual(2, len([call for call in calls if call[0] == "/start"]))
            self.assertFalse(any(call[0] == "/stop" for call in calls))


    def test_terminal_worker_join_waits_under_original_deadline_and_reads_output_after_join(self):
        calls=[]; now=[0.0]
        class Client:
            pending=2
            def call(inner, route):
                calls.append(route)
                if route == "/status":
                    inner.pending-=1
                    return {"worker": {"pid": 1} if inner.pending else None,
                            "activeRun": {"runId": self.run} if inner.pending else None,
                            "currentRun": {"runId": self.run}}
                self.assertEqual(0, inner.pending)
                return {"Actual": "joined-output"}
        output,status=collector.wait_joined_output(Client(),self.accepted,3,
            monotonic=lambda:now[0],sleep=lambda seconds:now.__setitem__(0,now[0]+seconds))
        self.assertEqual({"Actual":"joined-output"},output)
        self.assertEqual(["/status","/status","/runs/"+self.run+"/output"],calls)
        self.assertIsNone(status['worker'])

    def test_worker_join_timeout_or_foreign_current_run_never_fetches_output(self):
        for foreign in (False,True):
            now=[0.0];calls=[]
            class Client:
                def call(inner,route):
                    calls.append(route)
                    return {"worker":{"pid":1},"activeRun":{"runId":self.run},
                            "currentRun":{"runId":"foreign" if foreign else self.run}}
            with self.subTest(foreign=foreign),self.assertRaises(ValueError):
                collector.wait_joined_output(Client(),self.accepted,2,monotonic=lambda:now[0],
                    sleep=lambda seconds:now.__setitem__(0,now[0]+seconds))
            self.assertTrue(all(route=="/status"for route in calls))



if __name__ == "__main__": unittest.main()
