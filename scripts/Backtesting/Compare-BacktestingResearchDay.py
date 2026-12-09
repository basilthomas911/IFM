"""Offline initial full-day research review, never final strategy acceptance.
Requires actual completed financial/subscription reconciliation and accepted fills.
"""
import argparse
from decimal import Decimal
import hashlib
import importlib.util
import json
from pathlib import Path
import uuid

spec=importlib.util.spec_from_file_location('research_day_collector',Path(__file__).with_name('Measure-BacktestingTechnicalPrefix.py'))
c=importlib.util.module_from_spec(spec);spec.loader.exec_module(c)
require=c.require
D=lambda value:Decimal(str(value))


def reference(ref):
    raw,value=c.prefix.read(ref['Path'])
    require(len(raw)==ref['Bytes'] and hashlib.sha256(raw).hexdigest()==ref['Sha256'],'Frozen comparison bytes changed')
    return value


def compare(baseline,report):
    require(baseline['Scope']=='PredeclaredGenuineFullDayResearchInitialManualReview_NotFinalAcceptance','Predeclared research scope required')
    source=reference(baseline['FullSource']);preset=reference(baseline['PredeclaredBackendExecution']['Preset'])
    day=baseline['PredeclaredValueDate'];expected=baseline['ExpectedSummary'];capital=D(baseline['PredeclaredBackendExecution']['InitialCapitalUsdSuppliedAtStartOnly'])
    r=c.lower(report);out=r['output'];accepted=r['accepted'];run=out['run'];completion=out['completion'];value=out['effectiveinput']
    require(r.get('evidencekind')=='Historical'and r.get('workerjoined')is True and r.get('paiddata')is False and r.get('liveorders')is False,'Actual joined historical backend report required')
    require(run['stage']=='Completed'and run['isterminal']is True and completion['outcome']=='Completed'and out.get('worker')is None and out.get('failure')is None,'Complete successful owning run required')
    for key in ['runid','generation','requestsha256','targetregistrysha256']:
        require(run[key]==accepted[key]and completion[key]==accepted[key],'Run identity changed')
    require(run['operationid']==accepted['operationid']==value['operationid'],'Start operation identity changed')
    replay_operation=c.module('research_day_zero_identity','Read-BacktestingTechnicalZeroOrders.py').replay_operation_id(accepted['runid'],accepted['generation'],accepted['targetregistrysha256'])
    require(completion['operationid']==replay_operation,'Replay effect operation identity changed')
    require(all(completion.get(k)is True for k in ['admissionstopped','causalworkdrained','financialreconciled']),'Causal and financial drain required')
    require(value['startdate']==value['enddateinclusive']==day and D(value['initialcapitalusd'])==capital
            and value['sourcemanifestsha256']==baseline['FullSource']['Sha256']
            and value['strategypresetsha256']==baseline['PredeclaredBackendExecution']['Preset']['Sha256'],'Predeclared input/settings changed')
    require(out['effectivesettings']==c.lower(preset),'Actual execution settings changed')
    results=out['results'];replay=results['replay'];financial=results['financial'];subscriptions=results['subscriptions']
    require(replay['stopped']is False and c.prefix.ticks(replay['endedatutc'])==c.prefix.ticks(source['BusinessExclusiveEndUtc'])and type(replay['inputframes'])is int and replay['inputframes']>0,'Complete declared full source range required')
    require(financial['reconciled']is True and financial['differences']==[] and subscriptions['reconciled']is True and subscriptions['differences']==[],'Financial/subscription reconciliation failed')
    for key in ['unknownauthorities','activebusinessleases','pendinghandoffs','pendingprojectionevents','rejectedprojectionevents','pendingoutbox']:
        require(type(subscriptions.get(key))is int and subscriptions[key]==0,'Pending/rejected ownership or delivery work remains')
    for key in ['openpositions','heldcapacityrows','workingcapacityrows','positioncapacityrows']:
        require(type(financial.get(key))is int and financial[key]==0,'Final exposure/capacity remains')
    for key in ['unrealizedpnlusd','marginheldusd','cashfundingreservedusd','fundingabovemarginusd','financialmarginreservedusd']:
        require(D(financial[key])==0,'Final funding or mark remains')
    audit=financial['capitalaudit'];require(audit['verified']is True and audit['capitaljournalcount']==1 and D(audit['capitalcashusd'])==capital,'Exactly one original capital grant required')
    trades=[];ids=set();external=set();fillids=set()
    for trade in financial['strategytrades']:
        require(trade['valuedate']==day and trade['policy']in baseline['Policies']and trade['status']=='Closed'and trade['closedatutc'],'Wrong policy/day or unclosed trade')
        require(trade['tradeid']not in ids and c.guid(trade['decisionid'])and c.guid(trade['openingworkflowid']),'Missing/duplicate verified trade provenance');ids.add(trade['tradeid'])
        opening=trade['openingfills'];closing=trade['closingfills'];require(opening and closing,'Actual opening/closing fills required')
        direction=1 if D(opening[0]['signedquantity'])>0 else -1
        require(sum(abs(D(f['signedquantity']))for f in opening)==1 and all(D(f['signedquantity'])*direction>0 for f in opening)
                and sum(D(f['signedquantity'])for f in closing)==-direction and all(D(f['signedquantity'])*direction<0 for f in closing),'Exact one-contract closed fill shape required')
        for fill in opening+closing:
            require(fill['contractid']=='ES20261218'and c.guid(fill['executionfillid'])and fill['executionfillid']not in fillids
                    and fill['externalexecutionid']and fill['externalexecutionid']not in external,'Wrong/duplicate accepted fill identity')
            require(D(fill['price'])>0 and D(fill['commission'])==abs(D(fill['signedquantity']))*D(preset['CommissionPerContractSideUsd']),'Actual fill price/commission differs')
            c.prefix.ticks(fill['filledatutc']);fillids.add(fill['executionfillid']);external.add(fill['externalexecutionid'])
        open_time=max(c.prefix.ticks(f['filledatutc'])for f in opening);close_time=max(c.prefix.ticks(f['filledatutc'])for f in closing)
        require(min(c.prefix.ticks(f['filledatutc'])for f in closing)>=open_time and c.prefix.ticks(trade['closedatutc'])>=close_time,'Closing fill precedes opening')
        gross=-sum(D(f['signedquantity'])*D(f['price'])*50 for f in opening+closing);fees=sum(D(f['commission'])for f in opening+closing)
        trades.append({'TradeId':trade['tradeid'],'Policy':trade['policy'],'DecisionId':trade['decisionid'],'OpeningWorkflowId':trade['openingworkflowid'],
            'EntryAtUtc':min(opening,key=lambda f:c.prefix.ticks(f['filledatutc']))['filledatutc'],'ClosedAtUtc':trade['closedatutc'],
            'OpeningFills':opening,'ClosingFills':closing,'GrossPnlUsd':float(gross),'CommissionUsd':float(fees),'NetPnlUsd':float(gross-fees),'_CloseTicks':close_time})
    require(len(trades)==financial['establishedtrades']==financial['closedtrades']and len(fillids)==financial['brokerfills'],'Actual trade/fill totals differ')
    gross=sum(D(t['GrossPnlUsd'])for t in trades);fees=sum(D(t['CommissionUsd'])for t in trades);net=gross-fees
    require(gross==D(financial['grosspnlusd'])and fees==D(financial['commissionsusd'])and net==D(financial['netpnlusd'])
            and capital+net==D(financial['ledgercashusd'])==D(financial['emulatorcashusd']),'Offline accepted-fill totals disagree with owning reconciled economics')
    cash=peak=drawdown=Decimal(0)
    for trade in sorted(trades,key=lambda t:(t['_CloseTicks'],t['TradeId'])):
        cash+=D(trade['NetPnlUsd']);peak=max(peak,cash);drawdown=max(drawdown,peak-cash)
    for trade in trades:del trade['_CloseTicks']
    trades.sort(key=lambda t:(c.prefix.ticks(t['EntryAtUtc']),t['TradeId']))
    for previous,current in zip(trades,trades[1:]):
        require(c.prefix.ticks(current['EntryAtUtc'])>=c.prefix.ticks(previous['ClosedAtUtc']),'Global one-ES non-overlap changed')
    actual={'Trades':len(trades),'WinsNetOfCosts':sum(D(t['NetPnlUsd'])>0 for t in trades),'LossesNetOfCosts':sum(D(t['NetPnlUsd'])<0 for t in trades),
        'Breakevens':sum(D(t['NetPnlUsd'])==0 for t in trades),'GrossPnlUsd':float(gross),'CommissionUsd':float(fees),'NetPnlUsd':float(net),'ClosedEquityDrawdownUsd':float(drawdown)}
    expected_net=D(expected['NetPnlUsd']);delta=net-expected_net;tolerance=abs(expected_net)*Decimal('0.10');applicable=expected_net!=0
    comparisons=[]
    for i in range(max(len(trades),len(baseline['ExpectedTrades']))):
        a=trades[i]if i<len(trades)else None;b=baseline['ExpectedTrades'][i]if i<len(baseline['ExpectedTrades'])else None
        comparisons.append({'Index':i+1,'Research':b,'Actual':a,'Alignment':'Chronological presentation only; not a claimed decision identity match',
            'NetDeltaUsd':float(D(a['NetPnlUsd'])-D(b['Net']))if a and b else None})
    return {'Version':1,'Scope':'InitialFullDayResearchManualReview_NotFinalAcceptance','ValueDate':day,'RunId':run['runid'],'Generation':run['generation'],
        'BackendDriverResult':r.get('result'),'BackendFinancialAndSubscriptionSafetyQualified':True,'Expected':expected,'Actual':actual,
        'InitialNetGate':{'Applicable':applicable,'Passed':abs(delta)<=tolerance if applicable else None,'AbsoluteToleranceUsd':float(tolerance)if applicable else None,
            'ActualMinusResearchUsd':float(delta),'DirectionCrossing':net*expected_net<0,'Formula':'abs(actualNet-researchNet)<=0.10*abs(researchNet)'},
        'TradeByTrade':comparisons,'Differences':{key:{'Research':value,'Actual':actual.get(key)}for key,value in expected.items()if key in actual and D(value)!=D(actual[key])},
        'ResearchModeledSlippageUsd':expected['ModeledSlippageUsd'],'BackendSlippageModel':{'SlippageTicks':preset['SlippageTicks'],'Execution':'Actual BBO fills; difference from fixed research outcome deduction remains explicit'},
        'Limitations':baseline.get('InputAndStateParityLimitations',[])+['Closed-equity drawdown from chronological verified accepted close fills net of actual commissions; not sampled chart or intratrade drawdown.',
            'Trade-count/win/loss/fees/DD differences remain visible even if net is within10percent. No production tuning or final acceptance implied.'],
        'FinalAcceptanceQualified':False,'LifecycleActions':False,'DatabaseWrites':False,'PaidData':False,'LiveOrders':False}


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for key in ['baseline','expected-baseline-sha256','backend-report','report']:p.add_argument('--'+key,required=True)
    a=p.parse_args();raw,baseline=c.prefix.read(a.baseline);require(hashlib.sha256(raw).hexdigest()==a.expected_baseline_sha256,'Frozen baseline identity differs')
    backend_raw,backend=c.prefix.read(a.backend_report);result=compare(baseline,backend)
    result['BaselineSha256']=hashlib.sha256(raw).hexdigest();result['BackendReportSha256']=hashlib.sha256(backend_raw).hexdigest()
    with Path(a.report).open('x')as f:json.dump(result,f,indent=2)
    print(json.dumps({'InitialNetGate':result['InitialNetGate'],'FinalAcceptanceQualified':False}))
