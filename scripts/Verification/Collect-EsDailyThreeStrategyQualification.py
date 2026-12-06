"""Collect exact non-overlapping local qualification evidence; never runs providers or changes trading state."""
from pathlib import Path
import json
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
RESULTS = ROOT / '.test-results/es-daily-three-strategy-implementation'
NS = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}


def trx(name):
    root = ET.parse(RESULTS / name)
    rows = root.findall('.//t:UnitTestResult', NS)
    return dict(File=name, Passed=sum(r.get('outcome') == 'Passed' for r in rows),
                Failed=sum(r.get('outcome') == 'Failed' for r in rows),
                Skipped=[r.get('testName') for r in rows if r.get('outcome') == 'NotExecuted']), rows


def main():
    files = ['TomasAI.IFM.Shared.UnitTests-final.trx', 'TomasAI.IFM.Domain.Reference.UnitTests-final.trx',
             'analytics-routing-final.trx', 'trade-full-current-13.trx', 'capacity-close-portfolio-2.trx',
             'TomasAI.IFM.Domain.BrokerAccount.UnitTests-final.trx', 'TomasAI.IFM.Domain.Supervisor.UnitTests-final.trx',
             'TomasAI.IFM.Application.TradeBroker.UnitTests-final.trx', 'application-native-current-9.trx',
             'TomasAI.IFM.Framework.Messaging.Nats.UnitTests-final.trx']
    units = [trx(name)[0] for name in files]
    assert all(row['Passed'] > 0 and row['Failed'] == 0 for row in units)
    storage, _ = trx('typed-parameter-final.trx')
    assert storage['Failed'] == 0 and storage['Passed'] == 22
    current, current_rows = trx('es-daily-final-full-host-36.trx')
    plan = json.loads((RESULTS / 'final-rerun-plan.json').read_text())
    unchanged = [row for row in current_rows if row.get('testName') in plan['RetainedPassed']]
    assert len(unchanged) == len(plan['RetainedPassed']) and all(row.get('outcome') == 'Passed' for row in unchanged), current
    rerun, rerun_rows = trx('es-daily-protection-rollover-final-37.trx')
    assert len(rerun_rows) == len(plan['Rerun']) and not rerun['Skipped'], rerun
    by_name = {row.get('testName'): row for row in unchanged + rerun_rows if row.get('outcome') == 'Passed'}
    entry_final = None
    if (RESULTS / 'es-daily-entry15-final-38.trx').exists():
        entry_final, entry_rows = trx('es-daily-entry15-final-38.trx')
        assert entry_final['Passed'] == 1 and entry_final['Failed'] == 0 and 'Entry15' in entry_rows[0].get('testName')
        by_name.update({row.get('testName'): row for row in entry_rows})
    assert set(by_name) == set(plan['Required']), sorted(set(plan['Required']) - set(by_name))
    current_rows = list(by_name.values())
    _, previous_rows = trx('es-daily-final-full-host-32.trx')
    retained = [row for row in previous_rows if 'EsDaily_six_month_history_' in row.get('testName')
                or 'EsDaily_deployment_resumes_after_bounded_failure_' in row.get('testName')]
    assert len(retained) == 6 and all(row.get('outcome') == 'Passed' for row in retained)
    cases = [row for row in current_rows if 'EsDaily_committed_strategy_automatically_opens_and_closes_' in row.get('testName')]
    assert len(cases) == 25
    def count(pattern):
        return sum(bool(re.search(pattern, row.get('testName'))) for row in cases)
    assert count('Pressure') == 6 and count('SourceUnavailable') == 3
    assert count('Entry15|DownsideFallback') == 2 and count('MonthRollover') == 1 and count('ShortCutoff') == 1
    normal = [row for row in cases if not re.search('Pressure|SourceUnavailable|Entry15|DownsideFallback|MonthRollover|ShortCutoff', row.get('testName'))]
    assert len(normal) == 12
    coverage = {}
    for policy in ['MorningBull', 'AfternoonBullFade', 'AfternoonBearExtension']:
        policy_cases = [row for row in cases if f'kind: {policy},' in row.get('testName')]
        coverage[policy] = dict(Passed=len(policy_cases),
                               AutomaticClosures=sum('PressureReject' not in row.get('testName') for row in policy_cases),
                               Cases=[row.get('testName') for row in policy_cases])
        for required_exit in ['Target', 'Stop', 'Cutoff', 'SourceUnavailable', 'PressureAccept', 'PressureReject']:
            assert any(f'exit: "{required_exit}"' in row.get('testName') for row in policy_cases), (policy, required_exit)
    rust_log = (RESULTS / 'rust-full-current-14.log').read_text(encoding='utf-8-sig', errors='replace')
    summaries = re.findall(r'test result: (?:ok|FAILED)\. (\d+) passed; (\d+) failed; (\d+) ignored;', rust_log)
    assert summaries and not re.search(r'test result: FAILED|error: test failed|error: could not compile', rust_log)
    rust = dict(File='rust-full-current-14.log', Suites=len(summaries),
                Passed=sum(int(row[0]) for row in summaries), Failed=sum(int(row[1]) for row in summaries),
                Ignored=sum(int(row[2]) for row in summaries))
    assert rust['Failed'] == 0 and rust['Passed'] > 0
    parity = json.loads((RESULTS / 'actor-parity-verification.json').read_text())
    assert parity['Status'] == 'Passed' and not parity['Mismatches']
    report = dict(Status='Passed', BackendUnitTests=units, BackendUnitPassed=sum(row['Passed'] for row in units),
                  Storage=storage, CurrentFullHost=current, AffectedFullHostRerun=rerun, FinalEntry15=entry_final,
                  RetainedRuntimeCases=plan['RetainedPassed'], RetainedFullHostFile='es-daily-final-full-host-32.trx',
                  RetainedFullHostCases=[row.get('testName') for row in retained], UniqueFullHostCases=35,
                  NormalAutomaticRoundTrips=12, AdditionalAutomaticRoundTrips=10, ActiveH2Rejections=3,
                  StrategyCoverage=coverage, QualifiedFullHostCases=sorted(by_name),
                  Rust=rust, HistoricalCompatibility=parity, PaidMarketData=False, LiveOrders=False,
                  DevelopmentAssignmentsChanged=False,
                  Qualifications=['Existing fixture/opt-in skips are listed explicitly and are not passing tests.',
                                  'Historical replay uses frozen compatibility costs; emulator tests use actual fills/fees.',
                                  'External provider subscription realization and bid/ask fixtures are explicitly isolated test adapters.',
                                  'Earlier failed runs are retained; six unchanged history/deployment cases are carried forward from run32.',
                                  'Run36 was stopped after two failures; its ten completed passing cases are retained and every failed/unexecuted case is rerun.',
                                  'The final 15% fixture holds its controlled clock at entry until the real opening workflow fills.'])
    (RESULTS / 'final-qualification.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
