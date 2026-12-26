"""Final read-only synthesis of independently verified, immutable corpus reviews.

Does not execute trading code or reread workflow streams. Strict field mismatch
verdicts remain failures even when economic/discrete evidence is exact.
"""
import argparse
import ast
import collections
import importlib.util
import json
import math
import statistics
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('verified_progress', Path(__file__).with_name('Summarize-ResearchVerifiedProgress.py'))
progress = importlib.util.module_from_spec(spec)
spec.loader.exec_module(progress)
load, pin, readpin, get = progress.load, progress.pin, progress.readpin, progress.get
VOCAB_SHA = '76e92a615a0280d8365f69c86969f264a5865c9c9f0c40a8cee9bafc9c831142'
STATS_SHA = '6e655e17848b4f8c5ed48225fa0b6ffb0397a84b52464ef931f5e72d3cb6e4b8'
COVERAGE_SHA = '7b060e16535e77d2c7f208f3b39148ef8610637fbc6f1dce292af2bfa53a1fa3'
REFERENCE_SHA = 'df99f04544e2c9b55e4f38431450705f987e7a3ecc904f6b14bfd128ba98f261'
DECISION_SHA = '68ed4ffce20aa850a7889736870656843d779d76ad15852fbbdb298bc12c7288'
PROFILE_SHA = '11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a'
CONTROLLERS = {'full499-current-workflow-v31d-v1': ('cf04670d947595c1b5849cc93eeef303634a647a38ae901599c438210bb15861', 77),
               'full499-current-workflow-v31d-12-v2': ('68a93434365aeafba34f65c7159cbcc47bb6e1aca9330e0f3a6584c1ec6d655e', 422)}
BRANCHES = {'MorningBull': 'MorningBull', 'MorningBearATR10DD2000': 'MorningBear', 'AfternoonBull': 'AfternoonBullFade', 'AfternoonBearExtension': 'AfternoonBearExtension', 'EarlyBearExtension': 'AfternoonBearExtension', 'LateBearExtension': 'AfternoonBearExtension'}


def require_membership(reviews, inputs):
    key = lambda r: (r['PlanKey'], r['Date'], r['FuturesContract'])
    expected = {(get(s, 'PlanKey'), get(s, 'ValueDate'), get(s, 'Contract')): s for s in inputs}
    keys = [key(r) for r in reviews]
    assert len(expected) == len(inputs) == len(keys) == len(set(keys)) == 499
    assert set(keys) == set(expected)
    for r in reviews:
        assert get(r['RawSource'], 'sha256') == get(get(expected[key(r)], 'Raw12'), 'sha256')
        assert get(r['RawSource'], 'bytes') == get(get(expected[key(r)], 'Raw12'), 'bytes')


def original_stats():
    path = ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/iti-dynamic-entry-geometry-v1/common.py'
    assert pin(path)['sha256'] == STATS_SHA
    tree = ast.parse(path.read_text())
    function = next(n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == 'stats')
    namespace = dict(collections=collections, statistics=statistics, math=math)
    exec(compile(ast.Module(body=[function], type_ignores=[]), str(path), 'exec'), namespace)
    return namespace['stats'], pin(path)


def require_vocabulary(path):
    assert pin(path)['sha256'] == VOCAB_SHA, 'Vocabulary must be the exact source-qualified v2 artifact.'
    return load(path)


def anchored(path, expected_sha):
    assert pin(path)['sha256'] == expected_sha, 'Prequalified reference anchor changed.'
    return load(path)


def catalog_key(value):
    return str(Path(get(value, 'path')).resolve()).lower()


def require_retained_catalog(receipt, review):
    catalog = {catalog_key(x): x for x in receipt['files']}
    assert len(catalog) == len(receipt['files']), 'Duplicate sealed artifact identity.'
    for item in catalog.values():
        path = Path(get(item, 'path'))
        assert path.is_file() and path.stat().st_size == get(item, 'bytes'), 'Sealed output missing or truncated.'
    evidence = [review['Execution'], review['RawHealth'], review['SessionInput'], review['Actual']['TypedCanonicalReadinessProof']]
    candidate = readpin(review['CandidateReport'])
    for name in ['ActualWorkflow', 'ActualSourceState', 'ActualSourceEvents', 'ActualDispatchTimeline']:
        if name in candidate['Inputs']:
            evidence.append(candidate['Inputs'][name])
    for item in evidence:
        actual = catalog[catalog_key(item)]
        assert get(actual, 'sha256') == get(item, 'sha256') and get(actual, 'bytes') == get(item, 'bytes'), 'Sealed receipt conflicts with independent review pin.'
    return len(catalog)


def require_execution_shape(actual, execution):
    assert actual['AllFiveExplained'] and actual['CompleteFlat']
    assert actual['MaximumInFlight'] == (1 if actual['Groups'] else 0)
    assert actual['Snapshots'] == actual['Groups'] * 4 and actual['OperatorRecords'] == actual['Snapshots'] * 5
    if not actual['Groups']:
        assert execution['trades'] == [], 'A zero-evaluation source cannot contain a modeled trade.'


def observed_trade(t, scope, vocab):
    assert t['reason'] in vocab, 'Unknown exit reason; never guess an alias.'
    return dict(Date=t['date'], EntryRow=t['entryRow'], ExitRow=t['exitRow'], SignalRow=t['signalRow'],
                Gross=t['gross'], Costs=t['costs'], Net=t['net'], Min=t['min'], Max=t['max'],
                LocalDrawdown=t['localDrawdown'], Reason=vocab[t['reason']], Fraction=t['entryFraction'],
                Strategy=t['strategyCode'], CoverageScope=scope)


def periods(stats, trades, days):
    result = {}
    for size, kind in [(4, 'Annual'), (7, 'Monthly')]:
        result[kind] = {period: stats([t for t in trades if t['Date'].startswith(period)], [d for d in days if d.startswith(period)])
                        for period in sorted({d[:size] for d in days})}
    return result


def study_periods(stats, trades, days):
    return {name: stats([t for t in trades if start <= t['Date'] <= end], [d for d in days if start <= d <= end])
            for name, start, end in [('Dec2024-Nov2025', '2024-12-01', '2025-11-30'),
                                     ('Dec2025-Nov2026', '2025-12-01', '2026-11-30'),
                                     ('Both', '2024-12-01', '2026-11-30')]}


def require_roster(expected, matched):
    identities = {f"{t['Clock']}:{t['Branch']}:{t['Date']}:{t['DCRow']}:{t['SignalRow']}" for t in expected}
    assert len(identities) == len(expected) == 428
    assert identities == {x['OfferId'] for x in matched} and len(matched) == 428


def aggregate(status_path):
    status = load(status_path)
    assert status['Reviewed'] == 499 and not status['UnexpectedFailureDates'] and not status['Active']
    summary = progress.summarize(status_path)
    reviews = [readpin(e['OriginalReview']) for e in status['Sessions'].values()]
    coverage_path = ROOT / '.artifacts/research-parity/full499-original-study-coverage-v1.json'
    coverage = anchored(coverage_path, COVERAGE_SHA)
    manifest = readpin(coverage['Manifest'])
    require_membership(reviews, get(manifest, 'Sessions'))
    by_key = {(get(x, 'PlanKey'), get(x, 'ValueDate'), get(x, 'Contract')): x for x in get(manifest, 'Sessions')}
    days = sorted(r['Date'] for r in reviews)
    eligible = sorted(x['Date'] for x in coverage['Sessions'] if x['EffectiveLegacyStudyEligible'])
    excluded = sorted(set(days) - set(eligible))
    assert len(eligible) == 482 and len(excluded) == 17
    coverage_by_date = {x['Date']: x for x in coverage['Sessions']}
    assert len(coverage_by_date) == 499
    vocab_path = ROOT / '.artifacts/research-parity/legacy-reason-vocabulary-v2/reason-vocabulary.json'
    vocabulary = require_vocabulary(vocab_path)
    for value in vocabulary.values():
        if isinstance(value, dict) and any(k.lower() == 'sha256' for k in value):
            # Source/past vocabulary/branch code are small immutable evidence.
            path = Path(get(value, 'path'))
            assert pin(path)['sha256'] == get(value, 'sha256')
    reference_path = ROOT / '.artifacts/sp14-reproduction/legacy-v1/tree/.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/trades.json'
    expected = anchored(reference_path, REFERENCE_SHA)['PlusMorningBear']
    assert len(expected) == 428 and not any(t['Date'] in excluded for t in expected)
    assert summary['OriginalTradesVerifiedEconomicDiscrete'] == 428
    require_roster(expected, summary['Matched'])
    observed, semantic_closures, receipt_pins = [], set(), []
    root_counts = collections.Counter(); retained_files = 0
    unavailable = raw_technical = groups = snapshots = decisions = 0
    for r in reviews:
        entry = status['Sessions'][r['Date']]
        receipt_path = entry['controllerReceipt']
        receipt = load(receipt_path)
        receipt_root = Path(receipt_path).parent.parent
        assert receipt_root.name in CONTROLLERS
        expected_controller_sha, _ = CONTROLLERS[receipt_root.name]
        assert pin(receipt_root / 'controller-binding.json')['sha256'] == expected_controller_sha
        assert receipt['bindingSha256'] == expected_controller_sha
        assert Path(receipt_path).name == r['Date'] + '.json'
        root_counts[receipt_root.name] += 1
        assert receipt['exitCode'] == 0 and receipt['date'] == r['Date']
        assert receipt['summary']['input']['contract'] == r['FuturesContract']
        assert receipt['summary']['input']['planKey'] == r['PlanKey']
        assert get(receipt['summary']['input']['raw12'], 'sha256') == get(r['RawSource'], 'sha256')
        original_input = by_key[(r['PlanKey'], r['Date'], r['FuturesContract'])]
        actual_input = readpin(r['SessionInput'])
        assert actual_input == receipt['summary']['input']
        classification = r['LegacyComparisonCoverage']
        assert get(classification['Coverage'], 'sha256') == COVERAGE_SHA
        assert get(classification['Decision'], 'sha256') == DECISION_SHA
        decision = readpin(classification['Decision'])
        assert get(decision['Coverage'], 'Sha256') == COVERAGE_SHA
        assert classification['Evidence'] == coverage_by_date[r['Date']]
        assert classification['Scope'] == ('LegacyEligibleSubset' if r['Date'] in eligible else 'LegacyStudyExcluded')
        assert get(r['Actual']['SourceReadinessProfile'], 'sha256') == PROFILE_SHA
        retained_files += require_retained_catalog(receipt, r)
        for name in ['Raw12', 'WarmupCsv', 'TradeCsv', 'Volume16']:
            left_input, right_input = get(original_input, name), get(actual_input, name)
            if left_input is None:
                assert right_input is None
            else:
                assert right_input is not None
                assert get(left_input, 'sha256') == get(right_input, 'sha256')
                assert get(left_input, 'bytes') == get(right_input, 'bytes')
        for name in ['Version', 'PlanKey', 'ValueDate', 'Contract', 'Shortened', 'RthOpenNs', 'RthEndNs', 'FlattenNs']:
            assert get(original_input, name) == get(actual_input, name)
        binding_pin = next(x for x in receipt['files'] if Path(get(x, 'path')).name == 'run-bindings.json')
        binding = readpin(binding_pin)
        # Receipt was sealed after whole-output checks. Reuse those checks and
        # existing independent readback proofs; do not stream hundreds of GB twice.
        semantic_closures.add(json.dumps(binding, sort_keys=True))
        assert binding['capitalStatePolicy'] == 'FreshIndependentDailySessions.v1.NotContinuousCorpusAccount'
        assert binding['sourceReadinessProfile']['sha256'] == '11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a'
        assert len(binding['modules']) == 9
        assert all('corpus-runner-readiness-v31d' in x['path'] for x in binding['modules'])
        a = r['Actual']
        execution = readpin(r['Execution'])
        require_execution_shape(a, execution)
        assert a['UnexpectedTechnicalStops'] == 0
        assert a['RawTechnicalStops'] == a['ExpectedSourceUnavailableRecords']
        assert r['NoFinancialEffects'] and not receipt['summary']['financialActionsPerformed']
        unavailable += a['ExpectedSourceUnavailableRecords']; raw_technical += a['RawTechnicalStops']
        groups += a['Groups']; snapshots += a['Snapshots']; decisions += a['OperatorRecords']
        observed += [observed_trade(t, r['LegacyComparisonCoverage']['Scope'], vocabulary['Pairs']) for t in execution['trades']]
        receipt_pins.append(pin(receipt_path))
    assert len(semantic_closures) == 1, 'Semantic module/input/profile closure differs across roots.'
    assert dict(root_counts) == {name: count for name, (_, count) in CONTROLLERS.items()}
    semantic_closure = json.loads(next(iter(semantic_closures)))
    for item in semantic_closure['modules']:
        assert pin(item['path'])['sha256'] == item['sha256']
        assert pin(item['path'])['bytes'] == item['bytes']
    for name in ['manifest', 'baseModel', 'creationSupplement', 'authenticDefinitions', 'sourceReadinessProfile']:
        assert pin(semantic_closure[name]['path'])['sha256'] == semantic_closure[name]['sha256']
    legacy_actual = [t for t in observed if t['Date'] in eligible]
    excluded_actual = [t for t in observed if t['Date'] in excluded]
    assert len(legacy_actual) == 428
    stats, source = original_stats()
    left, right = stats(expected, eligible), stats(legacy_actual, eligible)
    assert left == right, 'Original chronological cents/extrema/cash statistics differ.'
    strategies = sorted(set(BRANCHES.values()))
    per_strategy = {}
    for strategy in strategies:
        original = [t for t in expected if BRANCHES[t['Branch']] == strategy]
        actual = [t for t in legacy_actual if t['Strategy'] == strategy]
        assert stats(original, eligible) == stats(actual, eligible)
        per_strategy[strategy] = dict(Original=stats(original, eligible), ComparableCurrent=stats(actual, eligible),
            All499Current=stats([t for t in observed if t['Strategy'] == strategy], days),
            OriginalPeriods=periods(stats, original, eligible), ComparablePeriods=periods(stats, actual, eligible),
            All499Periods=periods(stats, [t for t in observed if t['Strategy'] == strategy], days))
        assert per_strategy[strategy]['OriginalPeriods'] == per_strategy[strategy]['ComparablePeriods']
    published_path = reference_path.with_name('results.json')
    published = load(published_path)
    original_study = study_periods(stats, expected, eligible)
    current_study = study_periods(stats, legacy_actual, eligible)
    assert original_study == current_study
    for row in published['Annual']:
        if row['Portfolio'] == 'PlusMorningBear':
            assert {k: v for k, v in row.items() if k not in ['Portfolio', 'Period']} == original_study[row['Period']]
    numeric = [dict(Date=d, **item) for d, e in status['Sessions'].items() for item in e['RecordedNumericDifferences']]
    assert len(numeric) == status['StrictFailedNumericFields']
    return dict(Contract='ResearchFull499VerifiedSynthesis.v1', All499CurrentExecutionVerified=True,
        SessionCount=499, LegacyComparableSessionCount=482, LegacyExcludedSessionCount=17,
        Legacy428RosterAndEconomicDiscreteFieldsExact=True,
        StrictEligibleFieldParity=not numeric, StrictNumericNonpassCases=summary['NumericDifferenceCases'],
        StrictFailedNumericFields=len(numeric), StrictNumericDifferences=numeric, ToleranceApplied=False,
        OriginalTrades=428, ComparableCurrentTrades=len(legacy_actual), All499CurrentTrades=len(observed),
        OriginalStatistics=left, ComparableCurrentStatistics=right, All499CurrentStatistics=stats(observed, days),
        ExcludedCurrentStatistics=stats(excluded_actual, excluded), ExcludedCurrentTrades=excluded_actual,
        ExcludedDates=excluded, PerStrategy=per_strategy,
        OriginalPeriods=periods(stats, expected, eligible), ComparablePeriods=periods(stats, legacy_actual, eligible),
        OriginalStudyPeriods=original_study, ComparableStudyPeriods=current_study,
        All499Periods=periods(stats, observed, days),
        ExcludedCurrentPeriods=periods(stats, excluded_actual, excluded),
        SourceUnavailableRecords=unavailable, RawTechnicalStops=raw_technical, UnexpectedTechnicalStops=0,
        Groups=groups, Snapshots=snapshots, AllFiveOperatorDecisions=decisions,
        FullPipelineLegacyParity='NotQualifiedForScope: original complete intermediate traces absent',
        FinancialLifecycleQualified=False, ContinuousCorpusFinancialStateQualified=False,
        StatisticsSource=source, Reference=pin(reference_path), PublishedResults=pin(published_path), Coverage=pin(coverage_path), ReasonVocabulary=pin(vocab_path),
        SemanticClosure=semantic_closure,
        Status=pin(status_path), Reviews=summary['SessionReviews'], ControllerReceipts=receipt_pins,
        RetainedSealedArtifactsSizeChecked=retained_files,
        ControllerReceiptPinCapture='Final synthesis, independently cross-bound to prior reviewed artifact pins; no historical receipt pin invented',
        WholeStreamHashes='Previously qualified independent complete-stream readback reused; no contemporaneous full-stream rehash',
        Source=pin(__file__), ProgressSource=pin(progress.__file__))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('status'); parser.add_argument('new_output')
    args = parser.parse_args()
    result = aggregate(args.status)
    path = Path(args.new_output)
    assert not path.exists(), 'Final output must be fresh.'
    path.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({k: result[k] for k in ['SessionCount', 'Legacy428RosterAndEconomicDiscreteFieldsExact', 'StrictEligibleFieldParity', 'All499CurrentTrades']}))
