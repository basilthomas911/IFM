"""Case-specific acceptance after the standard run verifier and original-evidence collector. Read-only."""
import argparse
import hashlib
import json
from decimal import Decimal
from pathlib import Path

POLICY = 'ES.Daily.MorningBull.GuardedEntry.v1'
EXIT = 'PLAN.ES_DAILY.NATIVE_EXTENSION'

def require(condition, message):
    if not condition:
        raise ValueError(message)

def lower(value):
    if isinstance(value, dict):
        return {k.lower(): lower(v) for k, v in value.items()}
    if isinstance(value, list):
        return [lower(v) for v in value]
    return value

def read(path):
    return lower(json.loads(Path(path).read_text(encoding='utf-8-sig'), parse_float=Decimal))

def qualify(report, proof, ledger):
    return qualify_case(report,proof,ledger,'MorningBullProfit.SingleActor.v1')


def qualify_case(report, proof, ledger, case):
    profiles={'MorningBullProfit.SingleActor.v1':(EXIT,1,POLICY,1,50000),
        'MorningBullLoss.SingleActor.v1':('PLAN.ES_DAILY.TRAILING_STOP',-1,POLICY,1,50000),
        'MorningBearProfit.SingleActor.v1':(EXIT,1,'ES.Daily.MorningBear.ATR10.Drawdown2000.v1',-1,50000),
        'MorningBearLoss.SingleActor.v1':('PLAN.ES_DAILY.TRAILING_DRAWDOWN',-1,'ES.Daily.MorningBear.ATR10.Drawdown2000.v1',-1,50000),
        'AfternoonBullFadeProfit.SingleActor.v1':('PLAN.ES_DAILY.PRICE_TARGET',1,'ES.Daily.AfternoonBull.ExtensionFade.v1',-1,50000),
        'AfternoonBullFadeLoss.SingleActor.v1':('PLAN.ES_DAILY.TRAILING_STOP',-1,'ES.Daily.AfternoonBull.ExtensionFade.v1',-1,50000),
        'AfternoonBearExtensionProfit.SingleActor.v1':('PLAN.ES_DAILY.PRICE_TARGET',1,'ES.Daily.AfternoonBear.ExtensionShort.v1',-1,50000),
        'AfternoonBearExtensionLoss.SingleActor.v1':('PLAN.ES_DAILY.TRAILING_STOP',-1,'ES.Daily.AfternoonBear.ExtensionShort.v1',-1,50000)}
    for name,profile in list(profiles.items()):
        if name.startswith('Afternoon'):profiles[name.replace('.v1','.v2')]=profile
    require(case in profiles,'Unknown single-actor lifecycle case.')
    expected_exit,direction,policy,opening_side,initial_cash=profiles[case]
    require(report['result'] == 'Passed' and report['workerjoined'] is True, 'Standard joined qualification must pass first.')
    require(report['evidencekind'] == 'SyntheticControlled' and report['liveorders'] is False and report['paiddata'] is False, 'Controlled scope required.')
    financial = report['output']['results']['financial']
    require(financial['reconciled'] is True and financial['establishedtrades'] == financial['closedtrades'] == 1, 'Exactly one reconciled round trip required.')
    require(all(financial[k] == 0 for k in ['openpositions', 'heldcapacityrows', 'workingcapacityrows', 'positioncapacityrows']), 'Exposure or capacity remains.')
    require(len(financial['strategytrades']) == 1 and financial['strategytrades'][0]['policy'] == policy, 'Expected named strategy policy required.')
    require(proof['retired'] is True and proof['exitreason'] == expected_exit, 'Expected normal strategy exit and retired grant required; protection/EOF exits cannot pass.')
    grant = proof['grant']; broker = proof['broker']
    require(grant['portfolioid'] == 101, 'Portfolio differs.')
    require(grant['fundid'] == 701 and grant['exactcontract'] == 'ES20261218', 'Fund or contract differs.')
    require(proof['session']['scopeid'] == report['accepted']['runid'], 'Original execution scope differs.')
    require(grant['committedeventid'] > 0 and broker['ownerepoch'] > 0 and broker['account']['complete'] is True, 'Committed execution ownership required.')
    require(broker['accountalias'] == grant['accountalias'] == ledger['accountalias'] == 'IFM-BACKTEST-ESDAILY-QUALIFICATION', 'Account differs.')
    require(len(broker['orders']) == len(ledger['orders']) == 2 and not ledger['positions'] and not broker['account']['positions'], 'Exactly two terminal orders and flat account required.')
    require(all(x['filled'] is True and x['cancelled'] is False and x['filledunits'] == 1 for x in broker['orders']), 'Both orders must fill once.')
    require(sorted(x['request']['isclosing'] for x in broker['orders']) == [False, True], 'Opening and closing orders required.')
    fills = [x for x in broker['observations'] if x['kind'] == 2]
    fees = [x for x in broker['observations'] if x['kind'] == 3]
    require(len(fills) == len(fees) == 2 and sorted(x['signedquantity'] for x in fills) == [-1, 1], 'One opening and offsetting closing fill required.')
    require(all(x['commission'] == 1 for x in fees), 'Frozen one-dollar per-side commission differs.')
    opening = next(x for x in fills if x['signedquantity'] == opening_side)
    closing = next(x for x in fills if x['signedquantity'] == -opening_side)
    require(opening['occurredatutc'] < closing['occurredatutc'], 'Closing must follow opening.')
    gross = (closing['price'] - opening['price']) * opening_side * 50
    net = gross - sum(x['commission'] for x in fees)
    require(net*direction > 0 and financial['grosspnlusd'] == gross and financial['commissionsusd'] == 2 and financial['netpnlusd'] == net, 'Expected after-fee outcome does not reconcile.')
    require(ledger['cash'] == broker['account']['cashbalance'] == financial['ledgercashusd'] == financial['emulatorcashusd'] == initial_cash + net, 'Original cash differs.')
    accepted = [x for x in proof['sources'] if x['transition'] == 2]
    require(len(accepted) == 2 and all(x['eventid'] > 0 for x in accepted), 'Original accepted actor sources required.')
    require({x['intentid'] for x in accepted} == {x['request']['operationid'] for x in broker['orders']}, 'Actor acceptance does not cover both broker orders.')
    return dict(RunId=report['accepted']['runid'], Passed=True, Case=case,
                ExitReason=expected_exit, OpeningPrice=str(opening['price']), ClosingPrice=str(closing['price']),
                GrossPnlUsd=str(gross), CommissionsUsd='2', NetPnlUsd=str(net), FinalCashUsd=str(ledger['cash']),
                GrantRetired=True, ReadOnly=True, LiveOrders=False)

def main(qualifier=qualify):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--report', required=True); parser.add_argument('--originals', required=True); parser.add_argument('--output', required=True)
    args = parser.parse_args(); archive = Path(args.originals)
    manifest = read(archive/'original-artifacts-proof.json')
    require(manifest['allcopiesbyteidentical'] is True and manifest['originaldriverresult'] == 'Passed', 'Successful original collection required.')
    paths = [Path(args.report), archive/'mutable/single-actor-original-evidence.json', archive/'mutable/emulator-ledger.json']
    for path in paths[1:]:
        row = next(x for x in manifest['files'] if Path(x['copy']).resolve() == path.resolve())
        require(hashlib.sha256(path.read_bytes()).hexdigest() == row['sha256'], 'Collected original hash differs.')
    driver = next(x for x in manifest['files'] if Path(x['copy']).name == 'standard-driver-report.json')
    require(hashlib.sha256(paths[0].read_bytes()).hexdigest() == driver['sha256'], 'Standard driver report differs from collected original.')
    result = qualifier(*(read(p) for p in paths))
    require(result['RunId'] == manifest['runid'], 'Collected run differs.')
    Path(args.output).write_text(json.dumps(result, indent=2)+'\n', encoding='utf-8')
    print(json.dumps(result))

if __name__ == '__main__':
    main()
