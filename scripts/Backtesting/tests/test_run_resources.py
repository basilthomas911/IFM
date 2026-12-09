import copy
import importlib.util
import json
import hashlib
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

spec = importlib.util.spec_from_file_location("run_resources", Path(__file__).parents[1] / "Manage-BacktestingRunResources.py")
resources = importlib.util.module_from_spec(spec)
spec.loader.exec_module(resources)


class RunResourceSafetyTests(unittest.TestCase):
    instance = "a" * 32
    run_id = "00112233-4455-6677-8899-aabbccddeeff"

    def manifest(self):
        target = resources.targets(self.instance, self.run_id, 1)
        return {"Version": 1, "Targets": {"Identity": {"RunId": self.run_id, "Generation": 1},
            "InfrastructureInstance": self.instance, **{key: target[key] for key in ["PostgresDatabase", "ScyllaKeyspace", "RuntimePrincipal", "NatsAccount", "MutableDirectory"]}},
            "Containers": {name: "owned-" + name for name in resources.infra_module.NAMES}}

    def test_generated_names_match_closed_names_and_limits(self):
        expected = resources.targets(self.instance, self.run_id, 1)
        self.assertLessEqual(len(expected["ScyllaKeyspace"]), 48)
        self.assertLessEqual(len(expected["PostgresDatabase"]), 63)
        self.assertEqual(expected, resources.validate_manifest(self.manifest(), self.instance))
        self.assertNotEqual(expected["PostgresDatabase"], resources.targets(self.instance, self.run_id, 2)["PostgresDatabase"])

    def test_control_and_development_names_are_rejected_in_every_target_field(self):
        for field, bad in [("PostgresDatabase", "ifm_backtest_control"), ("PostgresDatabase", "ifm_application_development"),
                           ("ScyllaKeyspace", "trade_tick_quote_development_db"), ("RuntimePrincipal", "ifm_backtest_admin"),
                           ("NatsAccount", "BACKTEST_CONTROL"), ("MutableDirectory", "C:/repos/IFM")]:
            with self.subTest(field=field, target=bad):
                value = self.manifest(); value["Targets"][field] = bad
                with self.assertRaises(ValueError):
                    resources.validate_manifest(value, self.instance)

    def test_registry_cannot_change_generation_without_changing_all_targets(self):
        value = self.manifest(); value["Targets"]["Identity"]["Generation"] = 2
        with self.assertRaises(ValueError):
            resources.validate_manifest(value, self.instance)

    def test_another_instance_and_incomplete_container_identities_are_rejected(self):
        with self.assertRaises(ValueError):
            resources.validate_manifest(self.manifest(), "b" * 32)
        value = self.manifest(); value["Containers"].pop("ifm-backtest-nats")
        with self.assertRaises(ValueError):
            resources.validate_manifest(value, self.instance)

    def test_invalid_identity_never_produces_a_target(self):
        for instance, run, generation in [(self.instance, self.run_id, 0), (self.instance, self.run_id, -1),
                (self.instance, self.run_id, True), (self.instance, self.run_id, 2**63), ("invalid", self.run_id, 1),
                (self.instance, "00000000-0000-0000-0000-000000000000", 1)]:
            with self.assertRaises(ValueError):
                resources.targets(instance, run, generation)

    def test_missing_ownership_marker_preserves_all_existing_files(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-ownership-") as directory:
            root = Path(directory)
            original = root / "original.txt"; original.write_text("preserve", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "unowned"):
                resources.validate_directory(root, "expected")
            self.assertEqual("preserve", original.read_text(encoding="utf-8"))

    def test_wrong_marker_cannot_be_used_for_cleanup(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-ownership-") as directory:
            root = Path(directory)
            marker = root / ".ifm-backtesting-owner.json"; marker.write_text("other-owner", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "unowned"):
                resources.validate_directory(root, "expected")
            self.assertEqual("other-owner", marker.read_text(encoding="utf-8"))

    def test_authority_failure_precedes_role_file_and_database_mutations(self):
        resource = resources.RunResources.__new__(resources.RunResources)
        resource.validate_authority = Mock(side_effect=ValueError("Not quiesced"))
        resource.infrastructure = Mock()
        with self.assertRaisesRegex(ValueError, "Not quiesced"):
            resource.prepare()
        with self.assertRaisesRegex(ValueError, "Not quiesced"):
            resource.retire()
        resource.infrastructure.assert_not_called()

    def test_scylla_ownership_uses_exact_plain_column_not_cqlsh_json_display(self):
        resource = resources.RunResources.__new__(resources.RunResources)
        resource.target = {"ScyllaKeyspace": "ifm_ticks_bt_" + "a" * 32}
        resource.marker = '{"Instance":"owned","Generation":1}'
        resource.infrastructure = Mock()
        resource.infrastructure.cql.side_effect = [
            Mock(stdout=resource.target["ScyllaKeyspace"]),
            Mock(stdout=" owner\n-------\n " + resource.marker + "\n\n(1 rows)\n")]
        self.assertTrue(resource.keyspace())
        self.assertIn("SELECT owner FROM", resource.infrastructure.cql.call_args.args[1])
        resource.infrastructure.cql.side_effect = [
            Mock(stdout=resource.target["ScyllaKeyspace"]), Mock(stdout=' {"Instance":"different"}\n')]
        with self.assertRaisesRegex(ValueError, "unowned"):
            resource.keyspace()

    def test_nats_account_requires_exact_generation_users_permissions_and_secrets(self):
        resource = resources.RunResources.__new__(resources.RunResources)
        resource.target = resources.targets(self.instance, self.run_id, 1)
        metadata = {"Secrets": {"nats": "runtime-secret", "nats-reset": "reset-secret"}}
        account = resource.generation_account(metadata["Secrets"])
        config = {"accounts": {resource.target["NatsAccount"]: account}}
        resource.validate_account(config, metadata)
        for mutation in ["password", "permissions", "extra-user"]:
            changed = copy.deepcopy(config)
            users = changed["accounts"][resource.target["NatsAccount"]]["users"]
            if mutation == "password": users[0]["password"] = "another-owner"
            elif mutation == "permissions": users[1]["permissions"] = {}
            else: users.append({"user": "unowned"})
            with self.assertRaisesRegex(ValueError, "unowned NATS"):
                resource.validate_account(changed, metadata)

    def test_only_matching_committed_quiescence_receipt_authorizes_work(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-manifest-") as directory:
            manifest = Path(directory) / "manifest.json"; manifest.write_text(json.dumps(self.manifest()), encoding="utf-8")
            owner = Mock(); owner.credentials = {"instance": self.instance}; owner.state = Path(directory)
            owner.inspect.side_effect = lambda name: {"Id": "owned-" + name, "State": {"Running": True}, "Config": {"Labels": {resources.infra_module.OWNER: self.instance}}}
            resource = resources.RunResources(owner, manifest)
            proof = json.dumps({"RunId": self.run_id, "Generation": 1, "TargetSha256": resource.digest,
                "Scope": "ResourceQualificationOnly", "TradingWorkers": []}).encode()
            resource.quiescence_path.write_bytes(proof)
            proof_hash = hashlib.sha256(proof).hexdigest()
            for stage in ["Accepted", "Reset", "Prepared", "Replaying", "Failed"]:
                owner.postgres.return_value.stdout = json.dumps({"stage": stage, "generation": 1, "target": resource.digest})
                with self.assertRaisesRegex(ValueError, "Quiesced"):
                    resource.validate_authority()
            owner.postgres.return_value.stdout = json.dumps({"stage": "Quiesced", "generation": 1, "target": resource.digest, "evidence": proof_hash})
            resource.validate_authority()

    def worker_proof(self, worker):
        target = resources.targets(self.instance, self.run_id, 1)
        proof = json.dumps({"RunId": self.run_id, "Generation": 1, "TargetSha256": "a" * 64,
            "Scope": "BacktestingWorkers", "TradingWorkers": [worker]}).encode()
        return proof, target

    def test_live_worker_cannot_be_declared_quiescent(self):
        worker = {"ProcessId": os.getpid(), "StartedUtcTicks": 123, "ExecutablePath": str(Path(__file__).resolve())}
        proof, target = self.worker_proof(worker)
        with patch.object(resources, "query_process_identity", return_value={"Status": "running", "StartedUtcTicks": 123,
                "ExecutablePath": worker["ExecutablePath"]}):
            with self.assertRaisesRegex(ValueError, "requires proven original process exit"):
                resources.validate_quiescence(proof, hashlib.sha256(proof).hexdigest(), target, "a" * 64)
        self.assertFalse(resources.process_is_proven_absent(os.getpid()))

    def test_reused_pid_proves_original_absent_without_killing_the_new_process(self):
        worker = {"ProcessId": 100, "StartedUtcTicks": 123, "ExecutablePath": str(Path(__file__).resolve())}
        proof, target = self.worker_proof(worker)
        for observed in [{"Status": "absent"}, {"Status": "exited", "ExitCode": 0},
                {"Status": "running", "StartedUtcTicks": 124},
                {"Status": "running", "StartedUtcTicks": 124, "ExecutablePath": worker["ExecutablePath"]}]:
            with self.subTest(observed=observed), patch.object(resources, "query_process_identity", return_value=observed):
                resources.validate_quiescence(proof, hashlib.sha256(proof).hexdigest(), target, "a" * 64)

    def test_matching_creation_or_unverified_identity_fails_closed_including_unknown_or_changed_image(self):
        worker = {"ProcessId": 100, "StartedUtcTicks": 123, "ExecutablePath": str(Path(__file__).resolve())}
        proof, target = self.worker_proof(worker)
        for observed in [{"Status": "unknown", "Win32Error": 5}, {"Status": "running"},
                {"Status": "running", "StartedUtcTicks": 0}, {"Status": "running", "StartedUtcTicks": True},
                {"Status": "running", "StartedUtcTicks": 123},
                {"Status": "running", "StartedUtcTicks": 123, "ExecutablePath": "different.exe"}]:
            with self.subTest(observed=observed), patch.object(resources, "query_process_identity", return_value=observed):
                with self.assertRaisesRegex(ValueError, "requires proven original process exit"):
                    resources.validate_quiescence(proof, hashlib.sha256(proof).hexdigest(), target, "a" * 64)

    @unittest.skipUnless(os.name == "nt", "Windows process creation identity")
    def test_actual_windows_self_identity_is_live_and_a_different_creation_identity_is_absent(self):
        actual = resources.query_process_identity(os.getpid())
        self.assertEqual("running", actual["Status"])
        self.assertGreater(actual["StartedUtcTicks"], 0)
        self.assertTrue(Path(actual["ExecutablePath"]).is_absolute())
        expected = {"ProcessId": os.getpid(), **actual}
        self.assertFalse(resources.process_identity_is_proven_absent(expected))
        self.assertTrue(resources.process_identity_is_proven_absent({**expected, "StartedUtcTicks": actual["StartedUtcTicks"] - 1}))

    def test_changed_quiescence_evidence_and_wrong_generation_are_rejected(self):
        target = resources.targets(self.instance, self.run_id, 1)
        proof = json.dumps({"RunId": self.run_id, "Generation": 2, "TargetSha256": "a" * 64,
            "Scope": "ResourceQualificationOnly", "TradingWorkers": []}).encode()
        with self.assertRaisesRegex(ValueError, "differs"):
            resources.validate_quiescence(proof, "b" * 64, target, "a" * 64)
        with self.assertRaisesRegex(ValueError, "another target/generation"):
            resources.validate_quiescence(proof, hashlib.sha256(proof).hexdigest(), target, "a" * 64)

    def test_oversized_manifest_is_refused_before_full_file_allocation(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-bounded-") as directory:
            path = Path(directory) / "evidence.json"
            path.write_bytes(b"x" * 65537)
            with self.assertRaisesRegex(ValueError, "bounded size"):
                resources.read_bounded(path)

    def successor_fixture(self, directory):
        owner = Mock(); owner.credentials = {"instance": self.instance}; owner.state = Path(directory)
        owner.inspect.side_effect = lambda name: {"Id": "owned-" + name, "State": {"Running": True},
            "Config": {"Labels": {resources.infra_module.OWNER: self.instance}}}
        old_path = Path(directory) / "old.json"; old_path.write_text(json.dumps(self.manifest()), encoding="utf-8")
        old = resources.RunResources(owner, old_path)
        successor_id = "10112233-4455-6677-8899-aabbccddeeff"
        next_document = self.manifest()
        target = resources.targets(self.instance, successor_id, 1)
        for key in ["PostgresDatabase", "ScyllaKeyspace", "RuntimePrincipal", "NatsAccount", "MutableDirectory"]:
            next_document["Targets"][key] = target[key]
        next_document["Targets"]["Identity"]["RunId"] = successor_id
        previous = {"RunId": old.target["RunId"], "Generation": 1, "TargetSha256": old.digest}
        next_document["PreviousRun"] = previous
        next_path = Path(directory) / "next.json"; next_path.write_text(json.dumps(next_document), encoding="utf-8")
        successor = resources.RunResources(owner, next_path)
        proof = json.dumps({"RunId": successor_id, "Generation": 1, "TargetSha256": successor.digest,
            "Scope": "BacktestingWorkers", "TradingWorkers": [], "RetiringRuns": [previous]}).encode()
        successor.quiescence_path.write_bytes(proof)
        owner.postgres.side_effect = lambda *args: Mock(stdout=json.dumps(
            {"stage": "Quiesced", "generation": 1, "target": successor.digest, "evidence": hashlib.sha256(proof).hexdigest()}
            if "JOIN backtesting_control.current_run" in args[-1]
            else {"stage": "Completed", "generation": 1, "target": old.digest}))
        return owner, old, successor

    def test_successor_can_authorize_only_exact_terminal_predecessor(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-successor-") as directory:
            owner, old, successor = self.successor_fixture(directory)
            old.validate_retirement_authority(successor)
            self.assertEqual(2, owner.postgres.call_count)
            for status in ["Accepted", "Quiesced", "Reset", "Prepared", "Replaying", "Stopping"]:
                owner.postgres.side_effect = None
                owner.postgres.side_effect = [
                    Mock(stdout=json.dumps({"stage": "Quiesced", "generation": 1, "target": successor.digest,
                        "evidence": hashlib.sha256(successor.quiescence_path.read_bytes()).hexdigest()})),
                    Mock(stdout=json.dumps({"stage": status, "generation": 1, "target": old.digest}))]
                with self.subTest(status=status), self.assertRaisesRegex(ValueError, "terminal previous run"):
                    old.validate_retirement_authority(successor)

    def test_stale_quiesced_run_without_current_pointer_has_no_reset_authority(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-current-") as directory:
            owner, old, successor = self.successor_fixture(directory)
            owner.postgres.side_effect = None; owner.postgres.return_value.stdout = ""
            with self.assertRaisesRegex(ValueError, "Quiesced"):
                successor.validate_authority()
            self.assertIn("JOIN backtesting_control.current_run", owner.postgres.call_args.args[-1])
            with self.assertRaisesRegex(ValueError, "Quiesced"):
                old.validate_retirement_authority(successor)

    def test_successor_requires_both_accepted_manifest_and_committed_quiescence_to_name_previous_run(self):
        for mismatch in ["manifest", "quiescence", "containers", "infrastructure"]:
            with self.subTest(mismatch=mismatch), tempfile.TemporaryDirectory(prefix="ifm-backtest-fenced-") as directory:
                owner, old, successor = self.successor_fixture(directory)
                if mismatch == "manifest": successor.document.pop("PreviousRun")
                elif mismatch == "containers": old.document["Containers"]["ifm-backtest-nats"] = "foreign"
                elif mismatch == "infrastructure": old.infrastructure = Mock()
                else:
                    proof = json.loads(successor.quiescence_path.read_bytes()); proof.pop("RetiringRuns")
                    successor.quiescence_path.write_text(json.dumps(proof), encoding="utf-8")
                    owner.postgres.side_effect = None
                    owner.postgres.return_value.stdout = json.dumps({"stage": "Quiesced", "generation": 1,
                        "target": successor.digest, "evidence": hashlib.sha256(successor.quiescence_path.read_bytes()).hexdigest()})
                with self.assertRaises(ValueError): old.validate_retirement_authority(successor)

    def test_previous_target_must_be_explicit_bounded_and_different(self):
        for previous in [{}, {"RunId": self.run_id, "Generation": 1, "TargetSha256": "a" * 64},
                {"RunId": "10112233-4455-6677-8899-aabbccddeeff", "Generation": 1, "TargetSha256": "not-a-hash"}]:
            value = self.manifest(); value["PreviousRun"] = previous
            with self.assertRaises(ValueError): resources.validate_manifest(value, self.instance)

    def absent_fixture(self, directory):
        owner, old, successor = self.successor_fixture(directory)
        existing_queries = owner.postgres.side_effect
        owner.postgres.side_effect = lambda *args: Mock(stdout=json.dumps({"database": False, "runtime_role": False})) \
            if "json_build_object('database'" in args[-1] else existing_queries(*args)
        owner.cql.side_effect = lambda key, sql: Mock(stdout="keyspace_name\n-------------\n\n(0 rows)\n" if sql.startswith("SELECT")
            else "role | super | login\n-----+-------+------\nifm_backtest_admin | True | True\nifm_backtest_reset | False | True\nifm_backtest_runtime | False | True\n\n(3 rows)\n")
        inspect = owner.inspect.side_effect
        owner.inspect.side_effect = lambda name: {**inspect(name), "NetworkSettings": {"Ports": {"8222/tcp": [{"HostIp": "127.0.0.1", "HostPort": "18222"}]}}}
        (owner.state / "nats.conf").write_text(json.dumps({"server_name": "ifm-backtest-nats", "accounts": {"BACKTEST_CONTROL": {}}}), encoding="utf-8")
        return owner, old, successor

    def assert_read_only(self, owner):
        self.assertFalse(any(not call.args[-1].lstrip().startswith("SELECT ") for call in owner.postgres.call_args_list))
        self.assertFalse(any(not call.args[-1].lstrip().startswith(("SELECT ", "LIST ROLES;")) for call in owner.cql.call_args_list))
        owner.run.assert_not_called()

    def test_missing_metadata_retirement_requires_proven_absence_of_every_exact_target_and_retains_same_receipt(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-never-created-") as directory, patch.object(resources, "WORK_ROOT", Path(directory) / "work"), patch.object(resources, "urlopen") as monitor:
            monitor.return_value.__enter__.return_value.read.return_value = json.dumps({"server_id": "test-server", "accounts": ["BACKTEST_CONTROL"]}).encode()
            owner, old, successor = self.absent_fixture(directory)
            result = old.retire(successor)
            self.assertEqual("Retired", result["Status"]); self.assertTrue(result["AlreadyAbsent"])
            self.assertEqual(old.digest, result["TargetSha256"])
            retained = old.metadata_path.read_bytes(); record = json.loads(retained)
            self.assertEqual(old.marker, record["Owner"]); self.assertEqual("AlreadyAbsent", record["Retirement"]["Kind"])
            self.assertTrue(all(record["Retirement"]["Absence"].values()))
            repeated = old.retire(successor)
            self.assertTrue(repeated["AlreadyRetired"])
            self.assertEqual(result["AbsenceEvidenceSha256"], repeated["AbsenceEvidenceSha256"])
            self.assertEqual(retained, old.metadata_path.read_bytes())
            self.assert_read_only(owner)

    def test_missing_metadata_never_adopts_deletes_or_disables_any_present_resource(self):
        for present in ["database", "pg-role", "keyspace", "cql-role", "nats-config", "nats-live", "directory"]:
            with self.subTest(present=present), tempfile.TemporaryDirectory(prefix="ifm-backtest-unowned-") as directory, patch.object(resources, "WORK_ROOT", Path(directory) / "work"), patch.object(resources, "urlopen") as monitor:
                monitor.return_value.__enter__.return_value.read.return_value = json.dumps({"server_id": "test-server", "accounts": ["BACKTEST_CONTROL"]}).encode()
                owner, old, successor = self.absent_fixture(directory)
                if present in ["database", "pg-role"]:
                    original = owner.postgres.side_effect
                    owner.postgres.side_effect = lambda *args: Mock(stdout=json.dumps({"database": present == "database", "runtime_role": present == "pg-role"})) \
                        if "json_build_object('database'" in args[-1] else original(*args)
                elif present == "keyspace": owner.cql.side_effect = lambda *args: Mock(stdout="keyspace_name\n-----\n" + old.target["ScyllaKeyspace"] + "\n(1 rows)\n")
                elif present == "cql-role":
                    original = owner.cql.side_effect
                    owner.cql.side_effect = lambda *args: Mock(stdout=original(*args).stdout.replace("(3 rows)", old.target["RuntimePrincipal"] + " | False | True\n(4 rows)"))
                elif present == "nats-config":
                    path = owner.state / "nats.conf"; config = json.loads(path.read_text()); config["accounts"][old.target["NatsAccount"]] = {}; path.write_text(json.dumps(config))
                elif present == "nats-live": monitor.return_value.__enter__.return_value.read.return_value = json.dumps({"server_id": "test-server", "accounts": ["BACKTEST_CONTROL", old.target["NatsAccount"]]}).encode()
                else:
                    path = Path(old.target["MutableDirectory"]); path.mkdir(parents=True)
                    (path / ".ifm-backtesting-owner.json").write_text(old.marker)
                    (path / "original-history").write_text("preserve")
                with self.assertRaises(ValueError): old.retire(successor)
                self.assertFalse(old.metadata_path.exists()); self.assert_read_only(owner)
                if present == "directory": self.assertEqual("preserve", (path / "original-history").read_text())

    def test_absence_queries_and_monitor_must_be_qualified_not_merely_empty_or_unreachable(self):
        for invalid in ["pg-empty", "pg-types", "cql-empty", "roles-empty", "monitor-empty", "monitor-error", "monitor-binding"]:
            with self.subTest(invalid=invalid), tempfile.TemporaryDirectory(prefix="ifm-backtest-absence-fenced-") as directory, patch.object(resources, "WORK_ROOT", Path(directory) / "work"), patch.object(resources, "urlopen") as monitor:
                monitor.return_value.__enter__.return_value.read.return_value = json.dumps({"server_id": "test-server", "accounts": ["BACKTEST_CONTROL"]}).encode()
                owner, old, successor = self.absent_fixture(directory)
                if invalid.startswith("pg-"):
                    original = owner.postgres.side_effect
                    owner.postgres.side_effect = lambda *args: Mock(stdout="" if invalid == "pg-empty" else '{"database":"false","runtime_role":false}') \
                        if "json_build_object('database'" in args[-1] else original(*args)
                elif invalid in ["cql-empty", "roles-empty"]:
                    original = owner.cql.side_effect
                    owner.cql.side_effect = lambda *args: Mock(stdout="") if (args[-1].startswith("SELECT") == (invalid == "cql-empty")) else original(*args)
                elif invalid == "monitor-empty": monitor.return_value.__enter__.return_value.read.return_value = b"{}"
                elif invalid == "monitor-error": monitor.side_effect = TimeoutError("test monitor unavailable")
                else:
                    original = owner.inspect.side_effect
                    owner.inspect.side_effect = lambda name: {**original(name), "NetworkSettings": {"Ports": {}}}
                with self.assertRaises((ValueError, TimeoutError)): old.retire(successor)
                self.assertFalse(old.metadata_path.exists()); self.assert_read_only(owner)

    def test_missing_metadata_has_no_absence_only_retirement_without_successor(self):
        with tempfile.TemporaryDirectory(prefix="ifm-backtest-no-successor-") as directory, patch.object(resources, "WORK_ROOT", Path(directory) / "work"):
            owner, old, _ = self.absent_fixture(directory); old.validate_authority = Mock()
            with self.assertRaisesRegex(ValueError, "committed quiesced successor"): old.retire()
            self.assertFalse(old.metadata_path.exists()); owner.cql.assert_not_called()
