"""Reject misleading exit evidence while retaining accepted-fill validation."""
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from test_accepted_results_repeat import Fixture, POLICY

spec = importlib.util.spec_from_file_location('controlled_exit', Path(__file__).resolve().parents[1] / 'Verify-BacktestingControlledExit.py')
C = importlib.util.module_from_spec(spec)
spec.loader.exec_module(C)


class ControlledExitTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.f = Fixture(self.root)
        source = json.loads(self.f.source.read_text())
        source['contract'] = 'ES20261218'
        self.f.source.write_text(json.dumps(source), encoding='utf-8')
        self.run = self.f.runs[0]
        self.run['report']['input']['sourceManifestSha256'] = hashlib.sha256(self.f.source.read_bytes()).hexdigest()
        self.run['report']['output']['effectiveInput']['sourceManifestSha256'] = hashlib.sha256(self.f.source.read_bytes()).hexdigest()
        self.run['data']['scope']['sourceManifestSha256'] = hashlib.sha256(self.f.source.read_bytes()).hexdigest()
        self.run['data']['trades'][0]['executionContext']['exitReason'] = 'PLAN.ES_DAILY.TRAILING_STOP'
        self.run['data']['trades'][0]['executionContext']['exitReasonAtUtc'] = '2026-11-04T14:34:00.0000001Z'
        self.f.seal(0)
        self.matrix = self.root / 'matrix.json'
        self.case = dict(scenario='morning-bull-stop', evidenceKind='SyntheticControlled',
            expectedExitReason='PLAN.ES_DAILY.TRAILING_STOP', requiredClosedPolicy=POLICY,
            expectedExitUtc='2026-11-04T14:34:00.0000001Z',
            source=dict(path=str(self.f.source), sha256=hashlib.sha256(self.f.source.read_bytes()).hexdigest()),
            preset=dict(path=str(self.f.preset), sha256=hashlib.sha256(self.f.preset.read_bytes()).hexdigest()))

    def verify(self):
        self.matrix.write_text(json.dumps(dict(ExitCases=[self.case])), encoding='utf-8')
        return C.verify(self.matrix, hashlib.sha256(self.matrix.read_bytes()).hexdigest(),
            'morning-bull-stop', self.run['reportPath'], self.run['dataPath'])

    def test_actual_hash_bound_accepted_exit_passes(self):
        self.assertEqual('Passed', self.verify()['Result'])

    def test_target_manual_or_eof_exit_cannot_substitute_for_stop(self):
        for reason in ('PLAN.ES_DAILY.PRICE_TARGET', 'ManualStop', 'EOF'):
            self.run['data']['trades'][0]['executionContext']['exitReason'] = reason
            self.f.seal(0)
            with self.assertRaisesRegex(ValueError, 'exit reason differs'):
                self.verify()

    def test_wrong_policy_or_subtick_exit_instant_rejected(self):
        for field, value in (('requiredClosedPolicy', 'ES.Daily.AfternoonBull.ExtensionFade.v1'),
                             ('expectedExitUtc', '2026-11-04T14:34:00Z')):
            previous = self.case[field]
            self.case[field] = value
            with self.assertRaises(ValueError):
                self.verify()
            self.case[field] = previous

    def test_causal_fill_after_exact_trigger_passes(self):
        self.case['expectedExitUtc'] = '2026-11-04T14:34:00Z'
        self.run['data']['trades'][0]['executionContext']['exitReasonAtUtc'] = self.case['expectedExitUtc']
        self.f.seal(0)
        self.assertEqual('Passed', self.verify()['Result'])

    def test_fill_before_trigger_rejected_even_if_financials_reconcile(self):
        self.run['data']['trades'][0]['closingFills'][0]['filledAtUtc'] = '2026-11-04T14:33:59Z'
        self.f.seal(0)
        with self.assertRaisesRegex(ValueError, 'precedes its exit intent'):
            self.verify()

    def test_failed_unjoined_execution_remains_rejected(self):
        self.run['report']['workerJoined'] = False
        self.f.seal(0)
        with self.assertRaises(ValueError):
            self.verify()

    def test_stale_monitor_exit_instant_rejected(self):
        self.run['data']['trades'][0]['executionContext']['exitReasonAtUtc'] = '2026-11-04T14:33:59Z'
        self.f.seal(0)
        with self.assertRaisesRegex(ValueError, 'monitor exit instant differs'):
            self.verify()

    def test_wrong_es_multiplier_rejected_even_if_financials_reconcile(self):
        self.run['data']['trades'][0]['cashMultiplier'] = 1
        self.f.seal(0)
        with self.assertRaisesRegex(ValueError, 'contract or multiplier differs'):
            self.verify()

    def test_matrix_source_and_original_results_tampering_rejected(self):
        self.case['source']['sha256'] = '0' * 64
        with self.assertRaisesRegex(ValueError, 'source bytes differ'):
            self.verify()
        self.case['source']['sha256'] = hashlib.sha256(self.f.source.read_bytes()).hexdigest()
        self.run['dataPath'].write_bytes(self.run['dataPath'].read_bytes() + b' ')
        with self.assertRaisesRegex(ValueError, 'byte/hash mismatch'):
            self.verify()


if __name__ == '__main__':
    unittest.main()
