"""Bounded offline regressions. Temporary fixture copies only; no runtime services."""
import contextlib, hashlib, importlib.util, io, json, shutil, tempfile, unittest
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location("f1",ROOT/"tools/backtesting/Prepare-F1MorningBullContract.py")
module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)

class ContractTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(prefix="ifm-f1-contract-")
        self.addCleanup(self.temp.cleanup)
        self.repo=Path(self.temp.name)
        for name in ("morning-bull-profit-v1","morning-bull-profit-v4"):
            rel=Path(".artifacts/sp12/lifecycle-fixtures")/name
            shutil.copytree(ROOT/rel,self.repo/rel)
        self.fixture=self.repo/".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4"
        self.output=self.repo/".artifacts/contract"
    def hashes(self):
        return {str(p.relative_to(self.repo)):hashlib.sha256(p.read_bytes()).hexdigest() for p in (self.repo/".artifacts/sp12").rglob("*") if p.is_file()}
    def run_prepare(self,out=None):
        with contextlib.redirect_stdout(io.StringIO()):
            module.prepare(self.repo,out or self.output)
    def reject_unchanged(self):
        before=self.hashes()
        with self.assertRaises(ValueError):self.run_prepare()
        self.assertEqual(before,self.hashes())
        self.assertFalse(self.output.exists())
    def test_corrupt_oracle_rejected_without_output_or_source_mutation(self):
        p=self.fixture/"assertions/independent-expected.json"
        p.write_bytes(p.read_bytes()+b" ")
        self.reject_unchanged()
    def test_causal_tape_mismatch_rejected_without_output_or_source_mutation(self):
        p=self.fixture/"sources/causal-release-plan.json"
        d=json.loads(p.read_text());d["records"][0]["originalRawOrdinal"]+=1
        p.write_text(json.dumps(d));self.reject_unchanged()
    def test_unknown_barrier_rejected(self):
        p=self.fixture/"sources/causal-release-plan.json"
        d=json.loads(p.read_text());d["records"][0]["requireAfter"]="Unknown"
        p.write_text(json.dumps(d));self.reject_unchanged()
    def test_funding_mismatch_rejected(self):
        p=self.fixture/"assertions/financial-funding-supplement.json"
        d=json.loads(p.read_text());d["endingCash"]+=1
        p.write_text(json.dumps(d));self.reject_unchanged()
    def test_fresh_repeat_deterministic_and_sources_unchanged(self):
        before=self.hashes();self.run_prepare()
        other=self.repo/".artifacts/repeat";self.run_prepare(other)
        self.assertEqual((self.output/"contract.json").read_bytes(),(other/"contract.json").read_bytes())
        self.assertEqual(before,self.hashes())
        d=json.loads((self.output/"contract.json").read_text())
        self.assertEqual("RequiredExplicitRuntimeBindingPin",d["economics"]["runtimeSlippagePolicy"])
        self.assertNotIn("additionalSlippageDeduction",d["economics"])
    def test_output_boundaries_rejected(self):
        self.output.mkdir()
        with self.assertRaises(ValueError):self.run_prepare()
        with self.assertRaises(ValueError):self.run_prepare(self.repo/"outside-artifacts")

if __name__=="__main__":unittest.main()
