"""W02c file-only demand mapping regressions; no application or controller starts."""
import copy
import importlib.util
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[3]
SPEC = importlib.util.spec_from_file_location("matrix_review", ROOT / "tools/backtesting/ValidateMatrixDemandReview.py")
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)
REVIEW = ROOT / "Documents/system/backtesting-inventories/2026-12-17/w02c-w03/matrix-demand-review.json"


class MatrixDemandReviewTests(unittest.TestCase):
    def setUp(self):
        self.review = json.loads(REVIEW.read_bytes())

    def test_eight_demands_bind_nineteen_schemas_without_claiming_eight_coverage(self):
        result = M.validate(self.review, ROOT)
        self.assertEqual(8, result["CasesDemandReviewed"])
        self.assertEqual(19, result["ImplementedSchemasBound"])
        self.assertEqual(7, result["RemainingCaseCoveragePending"])
        self.assertFalse(result["AllEightCoverageValidated"])
        self.assertFalse(result["TradingAuthorized"])

    def test_missing_duplicate_or_wrong_direction_exit_case_rejected(self):
        for fault in ["missing", "duplicate", "direction", "exit", "netSign", "policy"]:
            with self.subTest(fault=fault):
                review = copy.deepcopy(self.review)
                row = review["Cases"][3]
                if fault == "missing": review["Cases"].pop()
                elif fault == "duplicate": review["Cases"][7] = copy.deepcopy(row)
                elif fault == "direction": row["SignedOpeningContracts"] = 1
                elif fault == "exit": row["ExpectedNormalExitReason"] = "END_OF_FILE"
                elif fault == "netSign": row["ExpectedNetPnlSign"] = 1
                elif fault == "policy": row["Policy"] = "foreign"
                with self.assertRaises(ValueError): M.validate(review, ROOT)

    def test_coverage_scope_pressure_and_financial_roles_fail_closed(self):
        for fault in ["allCoverage", "trading", "runtimeOwnership", "otherCoverage", "pressureFallback", "pressureDemand", "margin", "multipleSessions", "options"]:
            with self.subTest(fault=fault):
                review = copy.deepcopy(self.review)
                row = review["Cases"][4]
                if fault == "allCoverage": review["FullCoverageValidated"] = True
                elif fault == "trading": review["TradingAuthorized"] = True
                elif fault == "runtimeOwnership": review["RuntimeBindingsAreOwnershipEvidence"] = True
                elif fault == "otherCoverage": row["CoverageValidated"] = True
                elif fault == "pressureFallback": row["NormalPressureFallbackAllowed"] = False
                elif fault == "pressureDemand": row["QualifiedPressureRequiredByTest"] = False
                elif fault == "margin": row["FinancialVariant"]["FundingMultiplier"] = "1"
                elif fault == "multipleSessions": review["MultiSessionPolicy"] = "Allow"
                elif fault == "options": review["OptionsExcluded"] = False
                with self.assertRaises(ValueError): M.validate(review, ROOT)

    def test_unknown_schema_owner_omitted_demand_or_drifted_source_rejected(self):
        for fault in ["schema", "owner", "demand", "caseDemand", "sourceHash"]:
            with self.subTest(fault=fault):
                review = copy.deepcopy(self.review)
                if fault == "schema": review["Union"][0]["SchemaIds"].append("Unknown.v1")
                elif fault == "owner": review["Union"][0]["AdapterIds"].append("UnknownOwner")
                elif fault == "demand": review["Union"].pop()
                elif fault == "caseDemand": review["Cases"][0]["RequiredDemands"].pop()
                elif fault == "sourceHash": review["NormalRuleSources"][0]["Sha256"] = "0" * 64
                with self.assertRaises(ValueError): M.validate(review, ROOT)


if __name__ == "__main__":
    unittest.main()
