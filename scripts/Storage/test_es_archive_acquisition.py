"""Focused offline acquisition tests. No provider, credentials, database or API server."""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("es_acquisition", Path(__file__).with_name("EsArchiveAcquisition.py"))
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class Response(io.BytesIO):
    def __init__(self, body, length=None):
        super().__init__(body)
        self.headers = {"Content-Length": str(len(body) if length is None else length)}


class Provider:
    def __init__(self, costs=("0",), body=b"complete-test-dbn", fail=False, length=None):
        self.costs = list(costs); self.body = body; self.fail = fail; self.calls = []; self.length = length

    def __call__(self, method, fields, post=False):
        self.calls.append((method, dict(fields), post))
        if method == "metadata.get_cost":
            return Response((self.costs.pop(0) if self.costs else "0").encode())
        if self.fail:
            raise OSError("Injected lost paid HTTP response")
        return Response(self.body, self.length)

    @property
    def downloads(self):
        return sum(method == "timeseries.get_range" for method, _, _ in self.calls)


class AcquisitionTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="ifm-sf04-")
        self.parent = Path(self.tmp.name); self.root = self.parent / "new-archives"
        self.request = M.make_request("ESH6", "ES20260320", "mbp-1",
            M.ns("2025-12-23T14:25:00Z"), M.ns("2025-12-23T14:27:00Z"))

    def tearDown(self):
        self.tmp.cleanup()

    def plan(self, request=None, root=None, manifests=(), validator=None):
        return M.build_plan(request or self.request, "ES20260320", root or self.root, manifests, validator)

    def metadata(self, path=None, request=None, records=2):
        r = request or self.request
        return dict(Dataset=r["dataset"], Schema=r["schema"], StartNs=M.ns(r["start"]), EndNs=M.ns(r["end"]),
                    Symbols=[r["symbols"]], Partial=[], NotFound=[], Limit=None, Records=records, Version=3)

    def local(self, request=None, name="original", legacy=False):
        r = request or self.request; folder = self.parent / name; folder.mkdir()
        data = folder / "original.dbn.zst"; data.write_bytes(b"original-stable-binary")
        receipt = data.with_name(data.name + ".receipt.json")
        if legacy:
            M.atomic_json(receipt, dict(Path=str(data), Bytes=data.stat().st_size, Sha256=M.sha(data), Parameters=r,
                ActualDbnVersion=3, ActualMetadataSchema=M.SCHEMAS[r["schema"]], CompletedAtUtc="2026-12-30T00:00:00Z"))
        else:
            M.publish_receipt(receipt, data, r, self.metadata(request=r), "0")
        return data, receipt

    def test_month_and_ad_hoc_ranges_split_only_at_utc_day_boundaries(self):
        request = dict(self.request, start="2025-12-23T23:59:59.123456789Z", end="2025-12-25T00:00:00Z")
        parts = self.plan(request)["missing"]
        self.assertEqual(2, len(parts))
        self.assertEqual("2025-12-23T23:59:59.123456789Z", parts[0]["start"])
        self.assertEqual(M.ns(parts[0]["end"]), M.ns(parts[1]["start"]))
        self.assertEqual(M.ns(request["end"]), M.ns(parts[1]["end"]))
        self.assertFalse(self.root.exists())

    def test_local_legacy_receipt_reuse_requires_no_provider_database_or_root_write(self):
        data, receipt = self.local(legacy=True)
        original = (data.read_bytes(), receipt.read_bytes())
        plan = self.plan(manifests=[receipt])
        self.assertFalse(plan["missing"])
        denied = lambda *a, **k: self.fail("Provider must not be called")
        M.acquire(plan, request_fn=denied)
        self.assertFalse(self.root.exists())
        self.assertEqual(original, (data.read_bytes(), receipt.read_bytes()))

    def test_only_missing_intervals_are_planned_and_actual_schema_is_preserved(self):
        covered = dict(self.request, start="2025-12-23T14:25:30Z", end="2025-12-23T14:26:00Z", schema="mbp-10")
        _, receipt = self.local(covered)
        plan = self.plan(manifests=[receipt])
        self.assertEqual(2, len(plan["missing"]))
        reused = next(row for row in plan["selections"] if row["kind"] == "Reuse")
        self.assertEqual("mbp-10", reused["source"]["actualSchema"])
        self.assertEqual(M.ns(covered["start"]), M.ns(plan["missing"][0]["end"]))

    def test_trades_cannot_claim_quote_coverage_but_mbp1_can_supply_trades(self):
        _, trades = self.local(dict(self.request, schema="trades"), name="trades")
        self.assertTrue(self.plan(manifests=[trades])["missing"])
        _, quotes = self.local(name="quotes")
        plan = self.plan(dict(self.request, schema="trades"), manifests=[quotes])
        self.assertFalse(plan["missing"])
        self.assertEqual("mbp-1", plan["selections"][0]["source"]["actualSchema"])

    def test_unrelated_archives_are_not_hashed_or_decoded(self):
        _, receipt = self.local(dict(self.request, start="2025-11-01T00:00:00Z", end="2025-11-02T00:00:00Z"))
        with patch.object(M, "sha", side_effect=AssertionError("Unrelated file hashed")):
            self.assertTrue(self.plan(manifests=[receipt])["missing"])

    def test_default_zero_cap_and_missing_validator_block_before_download(self):
        provider = Provider(("0.01",))
        with self.assertRaises(ValueError):
            M.acquire(self.plan(), validator=self.metadata, request_fn=provider)
        self.assertEqual(0, provider.downloads)
        provider = Provider()
        with self.assertRaises(ValueError):
            M.acquire(self.plan(), validator=None, request_fn=provider)
        self.assertFalse(provider.calls)

    def test_invalid_nonfinite_or_negative_money_is_rejected(self):
        for value in ("NaN", "Infinity", "-1", "garbage"):
            with self.assertRaises(ValueError):
                M.money(value)

    def test_fresh_costs_are_cumulative_across_piece_and_resume(self):
        request = dict(self.request, start="2025-12-23T23:59:59Z", end="2025-12-24T00:00:01Z")
        provider = Provider(("0.60", "0.60"))
        validator = lambda p: self.metadata(p, request=request)
        with self.assertRaises(ValueError):
            M.acquire(self.plan(request), "1.00", validator, provider)
        self.assertEqual(1, provider.downloads)
        provider = Provider(("0.40",))
        result = M.acquire(self.plan(request), "1.00", validator, provider)
        self.assertEqual("1.00", result["reservedCostUsd"])
        self.assertEqual(1, provider.downloads)
        self.assertFalse(self.plan(request)["missing"])

    def test_lost_paid_response_blocks_retry_even_under_narrowed_plan(self):
        provider = Provider(("0.50",), fail=True)
        with self.assertRaises(OSError):
            M.acquire(self.plan(), "1", self.metadata, provider)
        denied = Provider(("0.10",))
        with self.assertRaises(ValueError):
            M.acquire(self.plan(), "1", self.metadata, denied)
        narrowed = dict(self.request, start="2025-12-23T14:25:30Z")
        with self.assertRaises(ValueError):
            M.acquire(self.plan(narrowed), "1", self.metadata, denied)
        self.assertFalse(denied.calls)

    def test_zero_cost_valid_empty_archive_publishes_and_repeats_without_download(self):
        provider = Provider()
        result = M.acquire(self.plan(), validator=lambda p: self.metadata(p, records=0), request_fn=provider)
        self.assertEqual(1, provider.downloads)
        self.assertEqual(0, result["publications"][0]["actualMetadata"]["Records"])
        denied = lambda *a, **k: self.fail("Repeated completed source downloaded")
        M.acquire(self.plan(), request_fn=denied)

    def test_incomplete_body_or_wrong_metadata_never_publishes(self):
        for provider, validator in ((Provider(length=9999), self.metadata),
                                    (Provider(), lambda p: dict(self.metadata(p), Schema="trades"))):
            with self.assertRaises(ValueError):
                M.acquire(self.plan(), validator=validator, request_fn=provider)
            self.assertFalse(list(self.root.rglob("*.publication.json")))
            self.assertFalse(list(self.root.rglob("*.dbn.zst")))

    def test_interrupted_receipt_publication_recovers_without_second_charge(self):
        provider = Provider(("0.25",))
        with patch.object(M, "publish_receipt", side_effect=OSError("Injected publication interruption")):
            with self.assertRaises(OSError):
                M.acquire(self.plan(), "0.50", self.metadata, provider)
        self.assertEqual(1, provider.downloads)
        denied = lambda *a, **k: self.fail("Completed download charged again")
        result = M.acquire(self.plan(), "0.50", self.metadata, denied)
        self.assertEqual("0.25", result["reservedCostUsd"])
        self.assertFalse(self.plan()["missing"])

    def test_root_lock_prevents_concurrent_requests(self):
        M.own_root(self.root)
        with M.root_lease(self.root):
            provider = Provider()
            with self.assertRaises(ValueError):
                M.acquire(self.plan(), validator=self.metadata, request_fn=provider)
            self.assertFalse(provider.calls)

    def test_new_root_and_legacy_source_relocation_preserve_readability(self):
        M.acquire(self.plan(), validator=self.metadata, request_fn=Provider())
        moved = self.parent / "moved-archives"
        self.root.rename(moved)
        self.assertFalse(self.plan(root=moved)["missing"])
        data, receipt = self.local(name="legacy", legacy=True)
        relocated = self.parent / "copied-original"
        data.parent.rename(relocated)
        self.assertFalse(self.plan(manifests=[relocated / receipt.name])["missing"])

    def test_existing_research_directory_is_not_made_into_an_acquisition_target(self):
        self.root.mkdir(); original = self.root / "baseline.bin"; original.write_bytes(b"unchanged")
        with self.assertRaises(ValueError):
            M.acquire(self.plan(), validator=self.metadata, request_fn=Provider())
        self.assertEqual(b"unchanged", original.read_bytes())

    def test_unusable_existing_validator_fails_before_any_provider_request(self):
        executable = self.parent / "existing-inspector.exe"; executable.write_bytes(b"fixture")
        for capabilities in ({"Protocol": "wrong", "Offline": True, "Schemas": list(M.SCHEMAS)},
                             {"Protocol": "IFM.ES.ArchiveValidator.v1", "Offline": True, "Schemas": ["mbp-1"]}):
            result = SimpleNamespace(returncode=0, stdout=json.dumps(capabilities).encode())
            with patch.object(M.subprocess, "run", return_value=result), patch.object(M, "provider_request") as provider:
                with self.assertRaises(ValueError):
                    M.main(["acquire", "--symbol", "ESH6", "--contract", "ES20260320", "--start", self.request["start"],
                            "--end", self.request["end"], "--root", str(self.root), "--validator", str(executable)])
                provider.assert_not_called()

    def test_month_cli_plans_completed_leap_month_without_network(self):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), patch.object(M, "provider_request") as provider:
            self.assertEqual(0, M.main(["plan", "--symbol", "ESH4", "--contract", "ES20240315", "--schema", "trades",
                                      "--month", "2024-02", "--root", str(self.root)]))
            provider.assert_not_called()
        parts = json.loads(output.getvalue())["missing"]
        self.assertEqual(29, len(parts))
        self.assertEqual(M.ns("2024-02-01T00:00:00Z"), M.ns(parts[0]["start"]))
        self.assertEqual(M.ns("2024-03-01T00:00:00Z"), M.ns(parts[-1]["end"]))

    def test_saved_reuse_acquisition_and_plan_roundtrip_as_manifests_with_requested_schema(self):
        _, receipt = self.local()
        request = dict(self.request, schema="trades")
        plan = self.plan(request, manifests=[receipt])
        result = M.acquire(plan, request_fn=lambda *a, **k: self.fail("No provider request expected"))
        self.assertEqual("trades", result["request"]["schema"])
        self.assertEqual("ES20260320", result["contract"])
        self.assertEqual("mbp-1", result["reusedSources"][0]["source"]["actualSchema"])
        for name, value in (("result.json", result), ("plan.json", plan)):
            path = self.parent / name; M.atomic_json(path, value)
            repeated = self.plan(request, manifests=[path])
            self.assertFalse(repeated["missing"])
            self.assertEqual("mbp-1", repeated["selections"][0]["source"]["actualSchema"])


if __name__ == "__main__":
    unittest.main()
