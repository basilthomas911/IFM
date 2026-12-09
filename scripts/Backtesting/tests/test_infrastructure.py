"""Admission and error-handling regressions; actual service probes run separately."""
import importlib.util
import json
from pathlib import Path
import subprocess
import unittest
from unittest.mock import Mock, patch

spec = importlib.util.spec_from_file_location("infra", Path(__file__).parents[1] / "Initialize-BacktestingInfrastructure.py")
infra = importlib.util.module_from_spec(spec)
spec.loader.exec_module(infra)


class InfrastructureSafetyTests(unittest.TestCase):
    def owner(self):
        owner = infra.Infrastructure.__new__(infra.Infrastructure)
        owner.credentials = {"instance": "a" * 32, "scylla-runtime": "secret-value"}
        owner.env = {}
        return owner

    def test_repo_cannot_be_used_for_credentials(self):
        with self.assertRaisesRegex(ValueError, "outside the repository"):
            infra.Infrastructure(infra.ROOT / "should-not-exist", infra.ROOT / ".artifacts")
        self.assertFalse((infra.ROOT / "should-not-exist").exists())

    def test_development_database_rejected_before_any_client_launch(self):
        owner = self.owner()
        owner.run = Mock()
        with self.assertRaisesRegex(ValueError, "outside the explicit Backtesting"):
            owner.postgres("ifm_backtest_runtime", "pg-runtime", "ifm_application_development", "SELECT 1")
        owner.run.assert_not_called()

    def test_shell_text_cannot_enter_database_argument(self):
        owner = self.owner()
        owner.run = Mock()
        with self.assertRaises(ValueError):
            owner.postgres("ifm_backtest_runtime", "pg-runtime", "ifm_backtest_x; echo unsafe", "SELECT 1")
        owner.run.assert_not_called()

    def test_unowned_data_volume_refused_before_compose_or_secret_writes(self):
        owner = self.owner()
        owner.run = Mock(return_value=subprocess.CompletedProcess([], 0, json.dumps([{"Labels": {}}]), ""))
        with self.assertRaisesRegex(ValueError, "unowned Backtesting volume"):
            owner.prepare()
        self.assertFalse(any("compose" in call.args for call in owner.run.call_args_list))

    def test_cql_stdin_error_cannot_be_counted_as_success_from_exit_zero(self):
        owner = self.owner()
        owner.run = Mock(return_value=subprocess.CompletedProcess([], 0, "", "Unauthorized: Error from server: access denied"))
        self.assertEqual(2, owner.cql("scylla-runtime", "SELECT 1", check=False).returncode)

    def test_cql_error_redacts_credentials(self):
        owner = self.owner()
        owner.run = Mock(return_value=subprocess.CompletedProcess([], 0, "", "Error from server: secret-value"))
        with self.assertRaises(RuntimeError) as failure:
            owner.cql("scylla-runtime", "SELECT 1")
        self.assertNotIn("secret-value", str(failure.exception))
        self.assertIn("[redacted]", str(failure.exception))

    def test_failed_docker_operation_never_echoes_secrets(self):
        owner = self.owner()
        with patch.object(subprocess, "run", return_value=subprocess.CompletedProcess([], 1, "secret-value", "failure")):
            with self.assertRaises(RuntimeError) as failure:
                owner.run("docker", "operation")
        self.assertNotIn("secret-value", str(failure.exception))


if __name__ == "__main__":
    unittest.main()
