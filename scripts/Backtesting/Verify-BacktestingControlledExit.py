"""File-only controlled exit qualification using original accepted fills.

Never starts/stops a worker or turns an EOF/manual stop into a strategy exit.
The scenario matrix must be pinned before execution. This is mechanics evidence,
not historical returns or full-day acceptance.
"""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import re

spec = importlib.util.spec_from_file_location('controlled_exit_accepted', Path(__file__).with_name('Compare-BacktestingAcceptedResultsRepeat.py'))
accepted = importlib.util.module_from_spec(spec)
spec.loader.exec_module(accepted)


def verify(matrix_path, matrix_sha, scenario, execution, results):
    raw, matrix = accepted.read(matrix_path)
    accepted.require(hashlib.sha256(raw).hexdigest() == matrix_sha, 'Predeclared matrix bytes differ')
    cases = [x for x in matrix['exitcases'] if x['scenario'] == scenario]
    accepted.require(len(cases) == 1, 'Exactly one declared exit case required')
    case = cases[0]
    accepted.require(case['evidencekind'] == 'SyntheticControlled', 'Controlled evidence kind required')
    expected = case['expectedexitreason']
    accepted.require(expected in ('PLAN.ES_DAILY.TRAILING_STOP', 'PLAN.ES_DAILY.SESSION_FLATTEN'), 'Explicit stop/flatten reason required')
    source_raw, source = accepted.read(case['source']['path'])
    preset_raw, preset = accepted.read(case['preset']['path'])
    accepted.require(hashlib.sha256(source_raw).hexdigest() == case['source']['sha256'], 'Declared source bytes differ')
    accepted.require(hashlib.sha256(preset_raw).hexdigest() == case['preset']['sha256'], 'Declared preset bytes differ')
    bundle = accepted.validate(execution, results, 'SyntheticControlled', case['source']['sha256'], case['preset']['sha256'], preset)
    trades = bundle['DerivedAcceptedTrades']
    accepted.require(len(trades) == 1, 'Controlled case requires exactly one fully accepted closed position')
    trade = trades[0]
    original = bundle['Data']['trades'][0]
    accepted.require(re.fullmatch(r'ES\d{8}', source.get('contract', '')) is not None
        and trade['Contract'] == source['contract'] and accepted.number(original['cashmultiplier']) == 50,
        'Controlled ES contract or multiplier differs')
    accepted.require(trade['Policy'] == case['requiredclosedpolicy'], 'Wrong strategy closed the controlled position')
    accepted.require(trade['ExitReason'] == expected, 'Committed strategy exit reason differs')
    context = bundle['Data']['trades'][0]['executioncontext']
    trigger = accepted.instant(context.get('exitreasonatutc'))
    accepted.require(trigger == accepted.instant(case['expectedexitutc']), 'Committed monitor exit instant differs from declared trigger')
    accepted.require(all(trigger <= accepted.instant(fill['filledatutc']) < accepted.instant(source['businessexclusiveendutc'])
        for fill in original['closingfills']),
        'Accepted closing fill precedes its exit intent or exceeds the declared source interval')
    accepted.require(trade['OpeningQuantity'] == trade['ClosingQuantity'] == 1, 'Controlled case requires one ES contract')
    return dict(Version=1, Result='Passed', Scope='ControlledAutomaticExitMechanics_NotHistoricalReturns',
        Scenario=scenario, MatrixSha256=matrix_sha, ExpectedExitReason=expected,
        VerifierSha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        ActualExitReason=trade['ExitReason'], AutomaticAcceptedOpeningAndClosing=True,
        ExitTriggerAtUtc=context['exitreasonatutc'],
        ExitTriggerBasis='Exact declared monitor intent; accepted closing fills follow causal order processing within the original source interval.',
        AcceptedTrade=trade, Provenance=bundle['Provenance'], NoRuntimeActions=True,
        FullDayAcceptance=False, PaidData=False, LiveOrders=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('matrix', 'matrix-sha256', 'scenario', 'execution', 'results', 'report'):
        parser.add_argument('--' + name, required=True)
    args = parser.parse_args()
    result = verify(args.matrix, args.matrix_sha256, args.scenario, args.execution, args.results)
    with Path(args.report).open('x', encoding='utf-8') as output:
        json.dump(result, output, indent=2, default=str)
        output.write('\n')
    print(json.dumps({'Result': result['Result'], 'Scenario': args.scenario}))


if __name__ == '__main__':
    main()
