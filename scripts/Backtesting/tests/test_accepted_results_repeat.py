"""Synthetic, hash-bound file-only repeat cases; no application/API/process calls."""
import copy
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest
import uuid
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[3]
spec = importlib.util.spec_from_file_location('accepted_repeat', ROOT/'scripts/Backtesting/Compare-BacktestingAcceptedResultsRepeat.py')
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
POLICY = 'ES.Daily.MorningBull.GuardedEntry.v1'
END = '2026-11-04T14:38:00Z'


def sha(value):
    return hashlib.sha256(value).hexdigest()


def uid(value):
    return str(uuid.UUID(int=value))


def encoded(value):
    return json.dumps(value, separators=(',', ':')).encode()


class Fixture:
    def __init__(self, root):
        self.root = root
        self.source = root/'source.json'; self.preset = root/'preset.json'
        self.source.write_bytes(encoded({'version': 1, 'businessStartUtc': '2026-11-04T14:25:00.1Z', 'businessExclusiveEndUtc': END}))
        self.settings = {'version': 1, 'commissionPerContractSideUsd': 1}
        self.preset.write_bytes(encoded(self.settings))
        self.runs = [self.make(1), self.make(2)]
        for i in range(2): self.seal(i)

    def make(self, seed):
        run = uid(seed); operation = uid(seed+10); target = sha(f'target{seed}'.encode()); request = sha(f'request{seed}'.encode())
        identity = {'runId': run, 'generation': seed, 'requestSha256': request, 'targetRegistrySha256': target}
        source = sha(self.source.read_bytes()); preset = sha(self.preset.read_bytes())
        inputs = {'operationId': operation, 'startDate': '2026-11-04', 'endDateInclusive': '2026-11-04',
                  'initialCapitalUsd': 50000, 'sourceManifestSha256': source, 'strategyPresetSha256': preset}
        def fill(n, quantity, price, at):
            return {'executionFillId': uid(seed*100+n), 'executionAttemptId': uid(seed*100+n+10),
                    'componentId': uid(seed*100+n+20), 'tradeLegId': uid(seed*100+30),
                    'externalExecutionId': f'fixture-{seed}-{n}', 'contractId': 'ES20261218',
                    'signedQuantity': quantity, 'price': price, 'commissionUsd': 1, 'filledAtUtc': at}
        indicator = {'availability': 'Available', 'ema20': '5997.125', 'ema50': '5993.375', 'ema200': '5974.25',
                     'atr': '2.5', 'barEndUtc': '2026-11-04T14:30:00Z', 'availableAtUtc': '2026-11-04T14:30:00.000001Z',
                     'emaEventLogId': seed*100+1, 'atrEventLogId': seed*100+2,
                     'evidenceIdentity': f'CommittedDecision/{seed}/1/{uid(seed+40)}', 'unavailableReason': None}
        unavailable = {'availability': 'Unavailable', 'unavailableReason': 'Not captured at accepted entry'}
        trade = {'positionId': f'position-{seed}', 'tradeId': f'trade-{seed}', 'openingExecutionAttemptId': uid(seed*100+11),
                 'decisionId': uid(seed+40), 'openingWorkflowId': uid(seed+50), 'policy': POLICY, 'detectorPolicy': 'ES.ITI.OriginalAsymmetric.v1',
                 'contractId': 'ES20261218', 'cashMultiplier': 50, 'entryValueDate': '2026-11-04',
                 'openingFills': [fill(1, 1, 6000, '2026-11-04T14:33:00.0000001Z')],
                 'closingFills': [fill(2, -1, 6005, '2026-11-04T14:34:00.0000001Z')],
                 'executionContext': {'version': 1, 'dcAtUtc': '2026-11-04T14:32:00Z', 'dcPrice': '5998',
                    'lockedThreshold': '10', 'atDc': indicator, 'atEntry': unavailable,
                    'exitReason': 'PLAN.ES_DAILY.NATIVE_EXTENSION', 'coverage': {'dcIndicators': 'Frozen committed receipt'},
                    'evidence': {'emaStateAtDc': 'StronglyBullish', 'decisionId': uid(seed+40),
                                 'sessionId': f'{uuid.UUID(run).hex}/2026-11-04/ES20261218/RawTrades.v1'}}}
        scope = dict(identity, sourceManifestSha256=source, strategyPresetSha256=preset, portfolioId=101, fundId=701,
                     revision='', throughLogicalUtc=END, observedAtUtc=END, financialRevision=4,
                     sourceReadStartedUtc=END, sourceReadEndedUtc=END, isTerminal=True,
                     consistencyBasis='DrainedReconciledFinancialAndVerifiedAcceptedFills.v1', coverage={'fixture': 'Synthetic only'})
        data = {'version': 1, 'scope': scope, 'sessions': [{'valueDate': '2026-11-04', 'startUtc': '2026-11-04T14:25:00.1Z',
                 'endExclusiveUtc': END, 'dailyReturnEligible': False}], 'trades': [trade], 'journals': [], 'dailyEquity': [], 'completeLedgerHistory': True}
        financial = {'reconciled': True, 'differences': [], 'financialRevision': 4, 'brokerFills': 2,
                     'establishedTrades': 1, 'closedTrades': 1, 'openPositions': 0, 'heldCapacityRows': 0,
                     'workingCapacityRows': 0, 'positionCapacityRows': 0, 'unrealizedPnlUsd': 0, 'marginHeldUsd': 0,
                     'cashFundingReservedUsd': 0, 'fundingAboveMarginUsd': 0, 'financialMarginReservedUsd': 0,
                     'emulatorLedgerSha256': sha(f'ledger-{seed}'.encode())}
        subs = {k: 0 for k in ['unknownAuthorities', 'activeBusinessLeases', 'pendingHandoffs', 'pendingProjectionEvents', 'rejectedProjectionEvents', 'pendingOutbox']}
        subs.update(version=1, reconciled=True, differences=[], observedBusinessAuthorities=3,
                    expectedWorkflows=1, expectedOrders=1, expectedPositions=1)
        required = {k: 0 for k in ['alreadyCompleted', 'superseded', 'missingDispositions', 'unresolvedDispositions',
                    'failedDispositions', 'identityMismatches', 'routingMismatches', 'unpublishedOutbox', 'unavailableProjectors', 'undecodableSources']}
        required.update(version=1, reconciled=True, differences=[], sourceFence=4, sourcesInspected=4,
                        requiredSources=2, completed=2, contractPlanSha256=sha(b'plan'))
        results = {'Replay': {'inputFrames': 12, 'timerFrames': 20, 'endedAtUtc': END, 'stopped': False},
                   'Financial': financial, 'Subscriptions': subs, 'RequiredProjections': required, 'ChartsEnabled': True,
                   'QuoteProjection': {'policy': 'Immediate.v1', 'capacity': 1, 'remaining': False, 'nativeAndInlineBrokerEveryRawRecord': True},
                   'Performance': {'wallMilliseconds': seed*10}}
        report = {'version': 1, 'scope': 'ActualPublicSyntheticControlledWorker_NotHistoricalReturns',
                  'evidenceKind': 'SyntheticControlled', 'result': 'Passed', 'paidData': False, 'liveOrders': False,
                  'operationId': operation, 'input': inputs, 'workerJoined': True, 'requiredClosedPolicies': [POLICY],
                  'accepted': dict(identity, operationId=operation), 'terminal': dict(identity, operationId=operation, stage='Completed', isTerminal=True),
                  'runtimePackages': {'version': 1, 'terminalVerified': True, 'files': [{'role': role, 'bytes': 42, 'sha256': sha(role.encode())}
                                      for role in sorted(C.common.REQUIRED_PACKAGES)]},
                  'output': {'run': dict(identity, operationId=operation, stage='Completed', isTerminal=True),
                             'effectiveInput': copy.deepcopy(inputs), 'effectiveSettings': copy.deepcopy(self.settings),
                             'readiness': dict(identity, feedsAndSeedsReady=True, capitalReady=True, replayAdmissionClosed=True),
                             'completion': dict(identity, operationId=str(C.replay_operation(run, seed, target)), outcome='Completed',
                                                admissionStopped=True, causalWorkDrained=True, financialReconciled=True),
                             'worker': None, 'failure': None, 'results': results}}
        return {'data': data, 'report': report, 'dataPath': self.root/f'data-{seed}.json', 'reportPath': self.root/f'report-{seed}.json'}

    def seal(self, index, sync=True):
        x = self.runs[index]; d, r = x['data'], x['report']; trade = d['trades'][0]
        if sync:
            fills = trade['openingFills']+trade['closingFills']
            gross = -sum(f['signedQuantity']*f['price'] for f in fills)*trade['cashMultiplier']
            fees = sum(f['commissionUsd'] for f in fills); cash = 50000+gross-fees
            financial = r['output']['results']['Financial']; financial.update(grossPnlUsd=gross, commissionsUsd=fees,
                netPnlUsd=gross-fees, ledgerCashUsd=cash, emulatorCashUsd=cash,
                capitalAudit={'verified': True, 'differences': [], 'journalCount': 3, 'capitalJournalCount': 1,
                              'capitalCashUsd': 50000, 'totalCashDeltaUsd': cash, 'journalEvidenceSha256': sha(x['reportPath'].name.encode())})
            def report_fills(group):
                return [{('commission' if k=='commissionUsd' else k):v for k,v in f.items()} for f in group]
            financial['strategyTrades'] = [{'tradeId': trade['tradeId'], 'policy': trade['policy'], 'detectorPolicy': trade['detectorPolicy'],
                'decisionId': trade['decisionId'], 'openingWorkflowId': trade['openingWorkflowId'], 'valueDate': trade['entryValueDate'],
                'status': 'Closed', 'closedAtUtc': trade['closingFills'][-1]['filledAtUtc'],
                'openingFills': report_fills(trade['openingFills']), 'closingFills': report_fills(trade['closingFills'])}]
            d['journals'] = [{'journalId': index*10+n+1, 'financialRevision': 4, 'valueDate': '2026-11-04', 'committedAtUtc': END,
                              'cashDeltaUsd': cash_delta, 'grossDeltaUsd': gross_delta, 'feeDeltaUsd': fee_delta, 'externalFlowUsd': 0}
                             for n,(cash_delta,gross_delta,fee_delta) in enumerate([(50000,0,0),(gross,gross,0),(-fees,0,fees)])]
        d['scope']['revision'] = ''; d['scope']['revision'] = sha(encoded(d)); raw = encoded(d)
        x['dataPath'].write_bytes(raw)
        descriptor = {'path': str(x['dataPath']), 'bytes': len(raw), 'sha256': sha(raw), 'revision': d['scope']['revision']}
        r['output']['completion']['resultsArchive'] = descriptor
        r['output']['results']['Results'] = {'availability': 'Ready', 'artifact': copy.deepcopy(descriptor)}
        x['reportPath'].write_bytes(encoded(r))

    def compare(self):
        a,b=self.runs
        return C.compare(a['reportPath'], b['reportPath'], a['dataPath'], b['dataPath'], self.source,self.preset,'SyntheticControlled')


class AcceptedResultsRepeatTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(); self.addCleanup(self.temp.cleanup)
        self.f=Fixture(Path(self.temp.name))

    def test_fresh_ids_and_physical_metrics_do_not_change_exact_economics(self):
        result=self.f.compare(); self.assertTrue(result['AcceptedRepeatability'], result)
        self.assertTrue(result['RuntimePackagesEqual']); self.assertTrue(result['Provenance']['NormalizedAuthorities']['Left'])

    def test_changed_fill_price_has_exact_field_differences(self):
        self.f.runs[1]['data']['trades'][0]['closingFills'][0]['price']+=1; self.f.seal(1)
        r=self.f.compare(); self.assertTrue(r['EvidenceValid']); self.assertFalse(r['AcceptedRepeatability'])
        self.assertTrue(any('price' in x['Path'].lower() for x in r['Differences']))

    def test_changed_commission_has_exact_field_differences(self):
        self.f.runs[1]['data']['trades'][0]['closingFills'][0]['commissionUsd']+=1; self.f.seal(1)
        r=self.f.compare(); self.assertTrue(r['EvidenceValid']); self.assertFalse(r['AcceptedRepeatability'])
        self.assertTrue(any('commission' in x['Path'].lower() for x in r['Differences']))

    def test_source_input_failure_and_unjoined_reports_are_rejected(self):
        for field,value in [('result','Failed'),('workerJoined',False),('evidenceKind','Historical')]:
            with self.subTest(field=field):
                before=copy.deepcopy(self.f.runs[1]['report']); self.f.runs[1]['report'][field]=value; self.f.seal(1)
                self.assertFalse(self.f.compare()['AcceptedRepeatability']); self.f.runs[1]['report']=before
        self.f.runs[1]['report']['input']['sourceManifestSha256']='0'*64
        self.f.runs[1]['report']['output']['effectiveInput']['sourceManifestSha256']='0'*64; self.f.seal(1)
        self.assertIn('Frozen source/preset', self.f.compare()['ValidationError'])

    def test_different_capital_cannot_hide_behind_equal_final_pnl(self):
        r=self.f.runs[1]['report']; r['input']['initialCapitalUsd']=60000; r['output']['effectiveInput']['initialCapitalUsd']=60000; self.f.seal(1)
        self.assertFalse(self.f.compare()['AcceptedRepeatability'])

    def test_changed_requested_date_range_is_an_exact_input_difference(self):
        r=self.f.runs[1]['report'];r['input']['endDateInclusive']='2026-11-05'
        r['output']['effectiveInput']['endDateInclusive']='2026-11-05';self.f.seal(1)
        result=self.f.compare();self.assertTrue(result['EvidenceValid'],result)
        self.assertFalse(result['AcceptedRepeatability'])
        self.assertTrue(any(x['Path']=='$.Inputs.enddateinclusive' for x in result['Differences']))

    def test_future_indicator_and_unmatched_fill_authority_are_rejected(self):
        self.f.runs[1]['data']['trades'][0]['executionContext']['atDc']['availableAtUtc']='2026-11-04T14:32:01Z'
        self.f.seal(1);self.assertIn('Future frozen',self.f.compare()['ValidationError'])
        self.f=Fixture(Path(self.temp.name))
        self.f.runs[1]['report']['output']['results']['Financial']['strategyTrades'][0]['openingFills'][0]['executionFillId']=uid(99999)
        self.f.seal(1,sync=False)
        self.assertIn('fill authorities',self.f.compare()['ValidationError'])

    def test_many_differences_remain_explicitly_incomplete_and_cannot_pass(self):
        left={str(i):0 for i in range(1200)};right={str(i):1 for i in range(1200)}
        rows,count=C.bounded_differences(left,right,'$.Fixture')
        self.assertEqual(1200,count);self.assertEqual(C.MAX_DIFFERENCES,len(rows))

    def test_future_fill_or_journal_cannot_hide_in_a_terminal_results_scope(self):
        self.f.runs[1]['data']['trades'][0]['closingFills'][0]['filledAtUtc']='2026-11-04T14:39:00Z'
        self.f.seal(1);self.assertIn('logical cutoff',self.f.compare()['ValidationError'])
        self.f=Fixture(Path(self.temp.name));self.f.runs[1]['data']['journals'][0]['committedAtUtc']='2026-11-04T14:39:00Z'
        self.f.seal(1,sync=False);self.assertIn('journal exceeds',self.f.compare()['ValidationError'])

    def test_stale_results_scope_hash_and_prefix_cannot_pass(self):
        self.f.runs[1]['data']['scope']['runId']=uid(999); self.f.seal(1)
        self.assertIn('Stale/foreign',self.f.compare()['ValidationError'])
        self.f.runs[1]['data']['scope']['runId']=uid(2); self.f.seal(1)
        self.f.runs[1]['dataPath'].write_bytes(self.f.runs[1]['dataPath'].read_bytes()+b' ')
        self.assertIn('byte/hash',self.f.compare()['ValidationError'])
        self.f.seal(1); self.f.runs[1]['report']['output']['completion']['resultsArchive']['qualifier']='LastQualifiedCommittedPrefix_NotFinalReconciliation'
        self.f.runs[1]['reportPath'].write_bytes(encoded(self.f.runs[1]['report']))
        self.assertIn('Qualified final',self.f.compare()['ValidationError'])

    def test_package_difference_is_not_same_binary_repeat_even_with_equal_economics(self):
        self.f.runs[1]['report']['runtimePackages']['files'][0]['sha256']='0'*64; self.f.seal(1)
        r=self.f.compare(); self.assertTrue(r['EconomicFactsEqual']); self.assertFalse(r['RuntimePackagesEqual'])
        self.assertFalse(r['AcceptedRepeatability']); self.assertTrue(r['RuntimePackageDifferences'])

    def test_source_disposition_counts_dc_context_and_exit_reason_are_compared(self):
        for edit in ['count','indicator','exit']:
            with self.subTest(edit=edit):
                self.f=Fixture(Path(self.temp.name))
                if edit=='count':
                    v=self.f.runs[1]['report']['output']['results']['RequiredProjections']; v['sourcesInspected']=5;v['sourceFence']=5
                elif edit=='indicator':self.f.runs[1]['data']['trades'][0]['executionContext']['atDc']['ema20']='5998.125'
                else:self.f.runs[1]['data']['trades'][0]['executionContext']['exitReason']='PLAN.SCHEDULED_FLATTEN'
                self.f.seal(1);r=self.f.compare();self.assertTrue(r['EvidenceValid'],r);self.assertFalse(r['EconomicFactsEqual'])

    def test_same_run_is_not_a_fresh_repeat(self):
        a=self.f.runs[0]
        r=C.compare(a['reportPath'],a['reportPath'],a['dataPath'],a['dataPath'],self.f.source,self.f.preset,'SyntheticControlled')
        self.assertFalse(r['AcceptedRepeatability']);self.assertIn('fresh distinct',r['ValidationError'])

    def test_cli_create_new_never_overwrites_evidence(self):
        a,b=self.f.runs;out=Path(self.temp.name)/'repeat.json'
        args=['compare',str(a['reportPath']),str(b['reportPath']),'--left-results',str(a['dataPath']),
              '--right-results',str(b['dataPath']),'--source-manifest',str(self.f.source),'--strategy-preset',str(self.f.preset),
              '--evidence-kind','SyntheticControlled','--output',str(out)]
        with patch.object(sys,'argv',args):self.assertEqual(C.main(),0)
        before=out.read_bytes()
        with patch.object(sys,'argv',args),self.assertRaises(FileExistsError):C.main()
        self.assertEqual(before,out.read_bytes())


if __name__=='__main__': unittest.main()
