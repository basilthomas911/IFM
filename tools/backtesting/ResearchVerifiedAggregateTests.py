import copy
import importlib.util
import unittest
import tempfile
from pathlib import Path

path = Path(__file__).with_name('Aggregate-ResearchVerifiedCorpus.py')
spec = importlib.util.spec_from_file_location('aggregate_verified', path)
a = importlib.util.module_from_spec(spec)
spec.loader.exec_module(a)


class AggregateQualification(unittest.TestCase):
    def test_empty_and_positive_group_boundary(self):
        empty = dict(AllFiveExplained=True, CompleteFlat=True, Groups=0, Snapshots=0, OperatorRecords=0, MaximumInFlight=0)
        a.require_execution_shape(empty, dict(trades=[]))
        active = dict(empty, Groups=1, Snapshots=4, OperatorRecords=20, MaximumInFlight=1)
        a.require_execution_shape(active, dict(trades=[]))
        for key, value in [('MaximumInFlight', 1), ('Snapshots', 4), ('OperatorRecords', 20), ('AllFiveExplained', False), ('CompleteFlat', False)]:
            with self.subTest(key=key):
                with self.assertRaises(AssertionError): a.require_execution_shape(dict(empty, **{key: value}), dict(trades=[]))
        with self.assertRaises(AssertionError): a.require_execution_shape(empty, dict(trades=[dict(unexpected=True)]))
        with self.assertRaises(AssertionError): a.require_execution_shape(dict(active, MaximumInFlight=0), dict(trades=[]))
    def test_case_membership_exact_and_negative_missing_duplicate_source(self):
        inputs = [dict(PlanKey=str(i), ValueDate=str(i), Contract='ES', Raw12=dict(sha256=str(i), bytes=i)) for i in range(499)]
        reviews = [dict(PlanKey=str(i), Date=str(i), FuturesContract='ES', RawSource=dict(sha256=str(i), bytes=i)) for i in range(499)]
        a.require_membership(reviews, inputs)
        for bad in [reviews[:-1], reviews[:-1] + [reviews[0]]]:
            with self.assertRaises(AssertionError): a.require_membership(bad, inputs)
        bad = copy.deepcopy(reviews); bad[-1]['RawSource']['sha256'] = 'wrong'
        with self.assertRaises(AssertionError): a.require_membership(bad, inputs)

    def test_original428_roster_missing_expected_trade(self):
        trades = a.load(a.ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json')['PlusMorningBear']
        matched = [dict(OfferId=f"{t['Clock']}:{t['Branch']}:{t['Date']}:{t['DCRow']}:{t['SignalRow']}") for t in trades]
        a.require_roster(trades, matched)
        for bad in [matched[:-1], matched[:-1] + [dict(OfferId='unexpected')], matched[:-1] + [matched[0]]]:
            with self.assertRaises(AssertionError): a.require_roster(trades, bad)

    def test_real_trade_readback_cash_and_numeric_nonpass(self):
        status = a.load('D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1/audit-rolling-v5/status.json')
        entry = status['Sessions']['2025-02-03']
        review = a.readpin(entry['OriginalReview'])
        trade = a.readpin(review['TradeReport'])['result']['trades'][0]
        self.assertFalse(a.progress.validate_pair(trade, entry['RecordedNumericDifferences']))
        with self.assertRaises((KeyError, AssertionError)): a.progress.validate_pair(trade, [])
        bad = copy.deepcopy(trade)
        cash = next(d for d in bad['differences'] if d['field'] == 'FillsAndCosts.Net')
        cash['actual'] = '0'; cash['verdict'] = 'UnexplainedMismatch'
        with self.assertRaises(AssertionError): a.progress.validate_pair(bad, entry['RecordedNumericDifferences'])
        bad = copy.deepcopy(trade)
        threshold = next(d for d in bad['differences'] if d['field'] == 'Opportunity.LockedThreshold')
        threshold['actual'] = '99'
        with self.assertRaises(AssertionError): a.progress.validate_pair(bad, entry['RecordedNumericDifferences'])

    def test_cash_statistics_original_and_mutation(self):
        stats, _ = a.original_stats()
        trades = a.load(a.ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json')['PlusMorningBear']
        coverage = a.load(a.ROOT / '.artifacts/research-parity/full499-original-study-coverage-v1.json')
        days = sorted(x['Date'] for x in coverage['Sessions'] if x['EffectiveLegacyStudyEligible'])
        result = stats(trades, days)
        self.assertEqual(result['Net'], 38951.06)
        changed = copy.deepcopy(trades); changed[0]['Net'] += 1
        with self.assertRaises(AssertionError): stats(changed, days)
        periods = a.study_periods(stats, trades, days)
        published = a.load(a.ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/results.json')
        for row in published['Annual']:
            if row['Portfolio'] == 'PlusMorningBear':
                self.assertEqual({k: v for k, v in row.items() if k not in ['Portfolio', 'Period']}, periods[row['Period']])

    def test_unknown_reason_never_mapped(self):
        actual = dict(date='2025-01-01', entryRow=1, exitRow=2, signalRow=1, gross=1, costs=0, net=1,
                      min=0, max=1, localDrawdown=0, reason='unknown', entryFraction=.25, strategyCode='MorningBull')
        with self.assertRaises(AssertionError): a.observed_trade(actual, 'LegacyEligibleSubset', {})

    def test_wrong_vocabulary_pin(self):
        original = a.ROOT / '.artifacts/research-parity/legacy-reason-vocabulary-v2/reason-vocabulary.json'
        self.assertEqual(a.require_vocabulary(original)['Pairs']['PLAN.ES_DAILY.TRAILING_DRAWDOWN'], 'Drawdown')
        altered = a.load(original); altered['Pairs']['PLAN.ES_DAILY.TRAILING_DRAWDOWN'] = 'Stop'
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'wrong-vocabulary.json'
            path.write_text(a.json.dumps(altered))
            with self.assertRaises(AssertionError): a.require_vocabulary(path)

    def test_prequalified_anchor_tamper_rejected(self):
        original = a.ROOT / '.artifacts/research-parity/full499-original-study-coverage-v1.json'
        a.anchored(original, a.COVERAGE_SHA)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'changed-coverage.json'
            changed = a.load(original); changed['Sessions'][0]['EffectiveLegacyStudyEligible'] = True
            path.write_text(a.json.dumps(changed))
            with self.assertRaises(AssertionError): a.anchored(path, a.COVERAGE_SHA)
            reference = a.ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json'
            changed = a.load(reference); changed['PlusMorningBear'][0]['Net'] += 1
            path.write_text(a.json.dumps(changed))
            with self.assertRaises(AssertionError): a.anchored(path, a.REFERENCE_SHA)

    def test_status_counter_tamper_rejected(self):
        status = a.load('D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1/audit-rolling-v7/status.json')
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'status.json'
            for key in ['NumericDifferenceCases', 'StrictQualified', 'LegacyStudyExcluded', 'StrictFailedNumericFields']:
                changed = copy.deepcopy(status); changed[key] += 1
                path.write_text(a.json.dumps(changed))
                with self.assertRaises(AssertionError): a.progress.summarize(path)

    def test_sealed_receipt_catalog_conflict_and_retention_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            evidence = {}
            for name in ['Execution', 'RawHealth', 'SessionInput', 'TypedCanonicalReadinessProof', 'ActualWorkflow', 'ActualSourceState']:
                path = root / (name + '.json'); path.write_text('{}'); evidence[name] = a.pin(path)
            candidate = root / 'candidate.json'; candidate.write_text(a.json.dumps(dict(Inputs={k: evidence[k] for k in ['ActualWorkflow', 'ActualSourceState']})))
            review = {k: evidence[k] for k in ['Execution', 'RawHealth', 'SessionInput']}
            review.update(Actual=dict(TypedCanonicalReadinessProof=evidence['TypedCanonicalReadinessProof']), CandidateReport=a.pin(candidate))
            receipt = dict(files=list(evidence.values()))
            self.assertEqual(a.require_retained_catalog(receipt, review), 6)
            wrong = copy.deepcopy(receipt); wrong['files'][4]['sha256'] = '0' * 64
            with self.assertRaises(AssertionError): a.require_retained_catalog(wrong, review)
            path = Path(evidence['ActualWorkflow']['path']); path.write_text('')
            with self.assertRaises(AssertionError): a.require_retained_catalog(receipt, review)
            path.unlink()
            with self.assertRaises(AssertionError): a.require_retained_catalog(receipt, review)


if __name__ == '__main__': unittest.main()
