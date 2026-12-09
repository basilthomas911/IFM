import importlib.util
from pathlib import Path
import unittest
import json

spec = importlib.util.spec_from_file_location("capabilities", Path(__file__).parents[1] / "Classify-MarketDataCapabilities.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class CapabilityTests(unittest.TestCase):
    def contract(self):
        # Use the actual reflected surface, including property kinds, complete
        # parameter types and overloads. A name-only synthetic contract cannot
        # qualify the exact-signature fail-closed register.
        root = Path(__file__).resolve().parents[3]
        return json.loads((root / "Documents/system/backtesting-inventories/2026-12-07/market-data-contract-reflection.json").read_text())

    def test_every_explicit_disposition_has_an_unqualified_behavior(self):
        rows = module.classify(self.contract())
        self.assertTrue(all(row["BehaviorQualification"] == "SourceReviewed_NotBehaviorallyCertified" for row in rows))
        self.assertTrue(all(row["RequiredBehavior"] for row in rows))

    def test_new_api_cannot_silently_inherit_live_behavior(self):
        contract = self.contract()
        contract["Members"].append({"Kind": "Method", "Name": "NewLiveOperation"})
        with self.assertRaisesRegex(ValueError, "Exact-signature.*NewLiveOperation"):
            module.classify(contract)

    def test_removed_api_invalidates_stale_disposition(self):
        contract = self.contract()
        contract["Members"].pop()
        with self.assertRaisesRegex(ValueError, "Exact-signature contract drift"):
            module.classify(contract)

    def test_overloads_are_individually_retained(self):
        contract = self.contract()
        rows = module.classify(contract)
        self.assertEqual(len(contract["Members"]) + len(contract["Properties"]), len(rows))
        overloads = [row for row in rows if row["Signature"].startswith("StartStreamingFuturesTickDataAsync(")]
        self.assertEqual(2, len(overloads))
        self.assertEqual({"ImplementedEsDaily", "FailClosedNoCoverage"}, {row["ImplementationStatus"] for row in overloads})
