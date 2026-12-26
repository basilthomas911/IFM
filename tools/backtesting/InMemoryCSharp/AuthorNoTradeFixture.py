"""Author independent IM06 input/oracle before execution; never imports or runs application code."""
import argparse
import hashlib
import json
from pathlib import Path


def author(directory):
    root=Path(directory).resolve()
    if root.exists(): raise FileExistsError('A new fixture directory is required')
    root.mkdir(parents=True)
    fixture=dict(schema='IFM.InMemoryCSharp.MorningBullNoTrade.v1',caseId='IM06.MorningBull.CompletePrefixNoWave.v1',
        classification='SyntheticControlled',triggerClassification='ExplicitSuppliedIntent.NoObservedNativeItiClaim',
        contract='ES20261218',session='2026-11-04',publisherId=1,instrumentId=1234,
        preparationAvailableUtc='2026-11-04T14:29:58Z',rthOpenUtc='2026-11-04T14:30:00Z',
        rthEndUtc='2026-11-04T21:00:00Z',flattenUtc='2026-11-04T20:55:00Z',
        bid=6000,ask=6000.25,bidSize=10,askSize=10,calendarPolicy='FMP.CalendarCoverage.v1',
        cohorts=[dict(id='IM06.Synthetic.Completed1425',barEndUtc='2026-11-04T14:25:00Z',publishedUtc='2026-11-04T14:25:00.500Z',availableUtc='2026-11-04T14:25:00.500Z',atr14=10,ema20=6002,ema50=6001,ema200=6000),
                 dict(id='IM06.Synthetic.Completed1430',barEndUtc='2026-11-04T14:30:00Z',publishedUtc='2026-11-04T14:30:00.500Z',availableUtc='2026-11-04T14:30:00.500Z',atr14=10,ema20=6002,ema50=6001,ema200=6000)],
        rows=[dict(ordinal=1,eventUtc='2026-11-04T14:29:59Z',availableUtc='2026-11-04T14:29:59.001Z',price=6000,size=10,cohortId='IM06.Synthetic.Completed1425'),
              dict(ordinal=2,eventUtc='2026-11-04T14:30:01Z',availableUtc='2026-11-04T14:30:01.001Z',price=6000,size=10,cohortId='IM06.Synthetic.Completed1430')],
        triggerOrdinal=2,financialExecutionAllowed=False,liveBrokerAllowed=False)
    def write(name,value):
        path=root/name
        raw=(json.dumps(value,indent=2)+'\n').encode()
        with path.open('xb') as stream: stream.write(raw)
        return dict(path=str(path),bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest())
    fixture_pin=write('input.json',fixture)
    expected={}
    for strategy in ['MorningBull','MorningBear','AfternoonBullFade','AfternoonBearExtension']:
        morning=strategy.startswith('Morning')
        expected[strategy]=dict(RegimeDiscovery=dict(executionStatus='Evaluated',businessDecision='NotEligible' if morning else 'NotApplicable',
            reasonCode='RD.WAVE_NOT_YET_OBSERVED' if morning else 'RD.OUTSIDE_ENTRY_WINDOW'),
            MarketCondition=dict(executionStatus='Evaluated',businessDecision='BlockedByUpstream',reasonCode='PIPELINE.UPSTREAM_BLOCKED'),
            TradeSelection=dict(executionStatus='Evaluated',businessDecision='BlockedByUpstream',reasonCode='TS.BLOCKED_BY_UPSTREAM'),
            OrderComposition=dict(executionStatus='Evaluated',businessDecision='BlockedByUpstream',reasonCode='PIPELINE.UPSTREAM_BLOCKED'),
            RiskManagement=dict(executionStatus='Evaluated',businessDecision='BlockedByUpstream',reasonCode='PIPELINE.UPSTREAM_BLOCKED'))
    oracle=write('expected.json',dict(schema='IFM.InMemoryCSharp.NoTradeOracle.v1',caseId=fixture['caseId'],fixture=fixture_pin,
        authoredBeforeExecution=True,classification='SyntheticControlled',executed=False,
        reasoning='Two unchanged-price original source observations straddle RTH; the normal fact-only detector sees no directional change. A complete prefix certifies no target wave. No output-derived price, decision or fill is an input.',
        sourceRows=2,triggerCount=1,snapshotCount=4,decisionCount=20,expected=expected,
        acceptedLegacyDecisions=0,financialHandoffRoutes=0,financialSubmissionAttempts=0,exposureMutationRoutes=0,
        accountUnchangedByCapabilityAbsence=True,financialBalanceReadbackClaimed=False,financialDurabilityClaimed=False,
        maximumCasePhysicalSeconds=120,releaseAfter='IM04 profit and IM05 loss passed',
        nativeItiPublicationClaimed=False,sourceClassification='Independent synthetic fixed-price source, not a retimestamped V33 source or an observed live ITI event',
        baselinePreservation=dict(originalProfitCaseSha256='013efef376304c9d6859e0d2ba3ecd1da557863cdbc39b10751a9dce6d7cb8cd',originalLossCaseSha256='8ade1137596f7302bc8e9773d0d4931aab6b2184584769fc25e2c9cc618c3c44',modified=False)))
    receipt=write('authoring-receipt.json',dict(schema='IFM.InMemoryCSharp.NoTradeAuthoring.v1',fixture=fixture_pin,oracle=oracle,
        executionPerformed=False,developmentStarted=False,financialExecutionAllowed=False,liveBrokerAllowed=False))
    print(json.dumps(receipt))


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--new-directory',required=True)
    author(parser.parse_args().new_directory)
