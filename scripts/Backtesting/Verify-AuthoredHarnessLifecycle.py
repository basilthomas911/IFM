"""Read-only, data-driven lifecycle oracle. Labels never select policies or expected outcomes.

Requires the standard joined driver and its financial durability verification first;
then checks original broker/actor/ledger evidence against the separately pinned case.
"""
import argparse
import hashlib
import json
from decimal import Decimal
from pathlib import Path

def require(value, reason):
    if not value:
        raise ValueError(reason)

def lower(value):
    if isinstance(value, dict):
        return {key.lower(): lower(item) for key,item in value.items()}
    if isinstance(value, list):
        return [lower(item) for item in value]
    return value

def read(path):
    return lower(json.loads(Path(path).read_text(encoding='utf-8-sig'), parse_float=Decimal))

def qualify_recovery(report, proof, ledger, recovery):
    """A separate joined process must reread/recover the same financial owners; old in-memory results cannot pass."""
    require(recovery['runid']==report['accepted']['runid'] and recovery['accountalias']==ledger['accountalias'], 'Recovered financial scope differs.')
    require(recovery['originalworkerjoined'] is True and recovery['recoveryworkerjoined'] is True, 'Both financial owner processes must be joined.')
    require(recovery['originalprocessid']>0 and recovery['recoveryprocessid']>0 and recovery['originalprocessid']!=recovery['recoveryprocessid'], 'Financial recovery must use a separate observed process.')
    require(recovery['duplicatefinancialposts']==0, 'Recovery duplicated a material financial posting.')
    require(recovery['recoveredorders']==proof['broker']['orders'], 'Recovered immutable orders differ from original financial orders.')
    require(recovery['recoveredledger']['cash']==ledger['cash'] and recovery['recoveredledger']['orders']==ledger['orders'] and not recovery['recoveredledger']['positions'], 'Recovered durable ledger differs.')
    require(recovery['recoveredaccount']['cashbalance']==proof['broker']['account']['cashbalance'] and not recovery['recoveredaccount']['positions'] and recovery['recoveredaccount']['complete'] is True, 'Recovered complete account differs.')

def qualify(case, oracle, report, proof, ledger):
    lifecycle=case['lifecycle']; funding=case['funding']
    require(oracle['strategypolicy']==lifecycle['strategypolicy'] and oracle['exitreason']==lifecycle['exitreason'], 'Oracle and case intent differ.')
    require(report['result']=='Passed' and report['workerjoined'] is True, 'Standard joined financial/durability verifier must pass first.')
    require(report['evidencekind']=='SyntheticControlled' and report['liveorders'] is False and report['paiddata'] is False, 'Controlled scope differs.')
    financial=report['output']['results']['financial']
    require(financial['reconciled'] is True and financial['establishedtrades']==financial['closedtrades']==1, 'Exactly one reconciled round trip required.')
    require(all(financial[key]==0 for key in ['openpositions','heldcapacityrows','workingcapacityrows','positioncapacityrows']), 'Exposure or capacity remains.')
    require(len(financial['strategytrades'])==1 and financial['strategytrades'][0]['policy']==lifecycle['strategypolicy'], 'Strategy policy differs.')
    require(proof['retired'] is True and proof['exitreason']==lifecycle['exitreason'], 'Normal strategy exit and retired grant required.')
    grant=proof['grant']; broker=proof['broker']; route=case['workflowassignments'][0]
    require(grant['exactcontract']==oracle['contract'] and broker['accountalias']==oracle['accountalias'], 'Authored contract or account differs.')
    require(grant['portfolioid']==route['portfolioid'] and grant['fundid']==route['fundid'], 'Financial owner differs.')
    require(proof['session']['scopeid']==report['accepted']['runid'] and grant['committedeventid']>0 and broker['ownerepoch']>0, 'Committed actor scope differs.')
    require(broker['accountalias']==grant['accountalias']==ledger['accountalias'] and broker['account']['complete'] is True, 'Original complete account differs.')
    require(len(broker['orders'])==len(ledger['orders'])==2 and not ledger['positions'] and not broker['account']['positions'], 'Two terminal orders and flat account required.')
    quantity=lifecycle['signedquantity']; require(quantity==oracle['openingquantity'] and -quantity==oracle['closingquantity'], 'Quantity intent differs.')
    require(all(order['filled'] is True and order['cancelled'] is False and order['filledunits']==abs(quantity) for order in broker['orders']), 'Each order must fill exactly once.')
    require(sorted(order['request']['isclosing'] for order in broker['orders'])==[False,True], 'Opening and closing orders required.')
    fills=[item for item in broker['observations'] if item['kind']==2]; fees=[item for item in broker['observations'] if item['kind']==3]
    require(len(fills)==len(fees)==2 and sorted(item['signedquantity'] for item in fills)==sorted([quantity,-quantity]), 'Exact offsetting fills and fees required.')
    opening=next(item for item in fills if item['signedquantity']==quantity); closing=next(item for item in fills if item['signedquantity']==-quantity)
    require(opening['occurredatutc']<closing['occurredatutc'], 'Closing must follow opening.')
    gross=(closing['price']-opening['price'])*quantity*oracle['pointvalueusd']; commissions=sum(item['commission'] for item in fees); net=gross-commissions
    require(all(item['commission']==oracle['commissionpercontractsideusd']*abs(quantity) for item in fees), 'Frozen commissions differ.')
    require((net>0 if lifecycle['pnlsign']=='Profit' else net<0), 'Authored P&L sign differs.')
    require(financial['grosspnlusd']==gross and financial['commissionsusd']==commissions and financial['netpnlusd']==net, 'Financial result differs from original fills.')
    require(ledger['cash']==broker['account']['cashbalance']==financial['ledgercashusd']==financial['emulatorcashusd']==funding['initialcapitalusd']+net, 'Original cash does not reconcile.')
    accepted=[item for item in proof['sources'] if item['transition']==2]
    require(len(accepted)==2 and all(item['eventid']>0 for item in accepted), 'Original accepted actor events required.')
    require({item['intentid'] for item in accepted}=={order['request']['operationid'] for order in broker['orders']}, 'Actor acceptance does not cover broker orders.')
    return dict(Passed=True,Case=case['id'],RunId=report['accepted']['runid'],GrossPnlUsd=str(gross),CommissionsUsd=str(commissions),NetPnlUsd=str(net),ReadOnly=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--case',required=True); parser.add_argument('--oracle',required=True); parser.add_argument('--prepared-case',required=True)
    parser.add_argument('--report',required=True); parser.add_argument('--originals',required=True); parser.add_argument('--output',required=True)
    parser.add_argument('--recovery',required=True,help='Hash-collected proof from a separate joined normal financial recovery process')
    args=parser.parse_args(); prepared=read(args.prepared_case); manifest=read(Path(args.originals)/'original-artifacts-proof.json')
    require(hashlib.sha256(Path(args.oracle).read_bytes()).hexdigest()==prepared['oracle']['sha256'], 'Independent oracle hash differs.')
    require(hashlib.sha256(Path(args.case).read_bytes()).hexdigest()==prepared['case']['sha256'], 'Authored case hash differs.')
    require(manifest['allcopiesbyteidentical'] is True and manifest['originaldriverresult']=='Passed', 'Original collection is not qualified.')
    paths=[Path(args.report),Path(args.originals)/'mutable/single-actor-original-evidence.json',Path(args.originals)/'mutable/emulator-ledger.json',Path(args.recovery)]
    for path in paths:
        row=next(item for item in manifest['files'] if Path(item['copy']).resolve()==path.resolve() or path==paths[0] and Path(item['copy']).name=='standard-driver-report.json')
        require(hashlib.sha256(path.read_bytes()).hexdigest()==row['sha256'], 'Collected original hash differs.')
    report=read(paths[0]);case=read(args.case)
    require(report['input']['sourcemanifestsha256']==prepared['source']['sha256'] and report['input']['strategypresetsha256']==prepared['preset']['sha256'], 'Driver did not execute this exact prepared case.')
    require(report['input']['initialcapitalusd']==case['funding']['initialcapitalusd'], 'Accepted funding differs.')
    proof,ledger,recovery=(read(path) for path in paths[1:]);result=qualify(case,read(args.oracle),report,proof,ledger)
    qualify_recovery(report,proof,ledger,recovery)
    result['FinancialRecoveryVerified']=True
    require(result['RunId']==manifest['runid'],'Collected run differs.')
    Path(args.output).write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
