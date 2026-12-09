"""Fail-closed P0 admission checks; no services, stores or providers are started."""
import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("preflight", Path(__file__).parents[1] / "Inspect-BacktestingPrerequisites.py")
preflight = importlib.util.module_from_spec(spec)
spec.loader.exec_module(preflight)


class StorageBoundaryTests(unittest.TestCase):
    def test_cql_rows_preserve_unquoted_setting_values(self):
        rows = '\n'.join(f'{k} | {v}' for k, v in {
            "authenticator": "org.apache.cassandra.auth.AllowAllAuthenticator",
            "authorizer": "org.apache.cassandra.auth.AllowAllAuthorizer"}.items())
        with patch.object(preflight, "command", return_value=rows):
            result = preflight.read_storage_boundary("unused-test")
        self.assertEqual("org.apache.cassandra.auth.AllowAllAuthenticator", result["Authenticator"])
        self.assertEqual("org.apache.cassandra.auth.AllowAllAuthorizer", result["Authorizer"])
        self.assertEqual("Blocked", result["Status"])

    def test_actual_quoted_cql_setting_strings_are_read_without_changing_identity(self):
        rows = '\n'.join(f'{k} | "{v}"' for k, v in {
            "authenticator": "org.apache.cassandra.auth.AllowAllAuthenticator",
            "authorizer": "org.apache.cassandra.auth.AllowAllAuthorizer"}.items())
        with patch.object(preflight, "command", return_value=rows):
            result = preflight.read_storage_boundary("unused-test")
        self.assertEqual("org.apache.cassandra.auth.AllowAllAuthenticator", result["Authenticator"])
        self.assertFalse(result["CanAdmitDestructiveReset"])

    def test_anonymous_shared_server_cannot_admit_reset(self):
        result = preflight.storage_boundary("org.apache.cassandra.auth.AllowAllAuthenticator", "org.apache.cassandra.auth.AllowAllAuthorizer")
        self.assertEqual("Blocked", result["Status"])
        self.assertEqual(2, len(result["BlockingFacts"]))
        self.assertFalse(result["CanAdmitDestructiveReset"])

    def test_passwords_without_authorization_do_not_protect_development(self):
        result = preflight.storage_boundary("org.apache.cassandra.auth.PasswordAuthenticator", "org.apache.cassandra.auth.AllowAllAuthorizer")
        self.assertEqual("Blocked", result["Status"])
        self.assertIn("authorizer", result["BlockingFacts"][0])

    def test_authorization_without_authenticated_identity_is_insufficient(self):
        result = preflight.storage_boundary("org.apache.cassandra.auth.AllowAllAuthenticator", "org.apache.cassandra.auth.CassandraAuthorizer")
        self.assertEqual("Blocked", result["Status"])
        self.assertFalse(result["CanAdmitDestructiveReset"])

    def test_missing_metadata_is_not_assumed_safe(self):
        result = preflight.storage_boundary(None, None)
        self.assertEqual("Blocked", result["Status"])
        self.assertFalse(result["CanAdmitDestructiveReset"])

    def test_configured_auth_is_not_misrepresented_as_a_restricted_role_proof(self):
        result = preflight.storage_boundary("org.apache.cassandra.auth.PasswordAuthenticator", "org.apache.cassandra.auth.CassandraAuthorizer")
        self.assertEqual("PermissionProofRequired", result["Status"])
        self.assertFalse(result["CanAdmitDestructiveReset"])
        self.assertIn("NotRun", result["RestrictedCredentialProbe"])


if __name__ == "__main__":
    unittest.main()
