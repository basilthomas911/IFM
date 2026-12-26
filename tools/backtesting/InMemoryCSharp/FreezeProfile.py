"""Freeze IM00 inputs independently of subsequent actual case output; no application start."""
import argparse
import hashlib
import json
from pathlib import Path


def pin(path):
    path = Path(path).resolve(strict=True)
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return {'path': str(path), 'bytes': path.stat().st_size, 'sha256': digest.hexdigest()}


def freeze(output):
    components = Path(r'D:\IFM\Backtesting\B3-Candidate-Components')
    package = Path(r'D:\IFM\Backtesting\B3-Candidate-Packages\b5-morning-bear-loss-v33\parent')
    cases = []
    for name in ('profit', 'loss'):
        root = components / f'morning-bull-exp050-{name}-v1'
        final = root / 'final-case-v1'
        expected = root / 'source-fixture-v1/assertions/expected.json'
        cases.append({'name': f'MorningBull-{name}', 'classification': 'SyntheticControlled',
                      'case': pin(final / 'case.json'), 'oracle': pin(expected),
                      'expected': json.loads(expected.read_text(encoding='utf-8-sig')),
                      'preparedInputs': [pin(p) for p in sorted((final / 'sources').iterdir()) if p.is_file()]})
    modules = ['TomasAI.IFM.Application.Api.Server.Core.dll', 'TomasAI.IFM.Application.Contracts.Trade.dll',
               'TomasAI.IFM.Domain.Trade.dll', 'TomasAI.IFM.Domain.Portfolio.dll',
               'TomasAI.IFM.Application.TradeBroker.dll', 'TomasAI.IFM.Framework.TradeBroker.dll',
               'TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.dll',
               'SnapshotFinancialNormalRoot.dll', 'SnapshotFinancialComposition.dll']
    result = {'schema': 'IFM.InMemoryCSharp.FrozenProfile.v1', 'milestone': 'IM00',
              'scope': 'Minimum supplied-wave C# application proof; isolated paper/emulator only',
              'developmentAllowed': False, 'liveBrokerAllowed': False,
              'sourceCode': pin(Path(__file__).with_name('README.md')),
              'referenceModules': [pin(package / module) for module in modules],
              'cases': cases,
              'noTrade': {'classification': 'SyntheticControlled', 'expectedReason': 'RD.WAVE_NOT_YET_OBSERVED',
                          'expectedSubmissions': 0, 'expectedExposure': 0,
                          'recipe': 'Normal certified first continuous RTH observation before a Bull DC; all other input owners ready'},
              'limits': {'preparedContextBytes': 64 * 1024**2, 'waveBytes': 8 * 1024**2,
                         'evidenceBytes': 16 * 1024**2, 'incrementalCaseBytes': 128 * 1024**2,
                         'caseSeconds': 120},
              'financialCompatibilityWork': ['Shared bounded journal reader factory',
                  'Genuine postcommit event publication into cache',
                  'Explicit candidate package qualification; no fake native lifetime'],
              'acceptance': 'Composition and independent inputs frozen; no lifecycle or performance result claimed'}
    with Path(output).open('x', encoding='utf-8', newline='\n') as stream:
        json.dump(result, stream, indent=2)
        stream.write('\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--new-output', required=True)
    freeze(parser.parse_args().new_output)
