"""File-only Application/research day review. Never final acceptance or a trading action.

Requires the frozen baseline hash, original Passed/joined Historical Verify report,
and its exact hash-bound immutable terminal Results. Prices/PnL are never normalized.
"""
import argparse
from collections import Counter, defaultdict
from decimal import Decimal, ROUND_CEILING, ROUND_FLOOR
import hashlib
import importlib.util
import json
from pathlib import Path

spec=importlib.util.spec_from_file_location('research_day_accepted',Path(__file__).with_name('Compare-BacktestingAcceptedResultsRepeat.py'))
accepted=importlib.util.module_from_spec(spec);spec.loader.exec_module(accepted)
require=accepted.require
D=accepted.number
PREDECLARED_NOV4_SHA256='64de2b0d7d05a9ae995a432353bc0c63e731c005cfda1e5b84d3959879264fde'
TOLERANCE=Decimal('0.10')
MAX_TRADES=8192


def money(value):
    text=format(D(value),'f')
    return '0'if D(value)==0 else text.rstrip('0').rstrip('.')if '.'in text else text


def same_settings(left,right):
    if isinstance(left,bool)or isinstance(right,bool):return type(left)is type(right)and left==right
    if isinstance(left,dict)and isinstance(right,dict):return left.keys()==right.keys()and all(same_settings(left[k],right[k])for k in left)
    if isinstance(left,list)and isinstance(right,list):return len(left)==len(right)and all(same_settings(a,b)for a,b in zip(left,right))
    return left==right


def ticks(value):
    if value is None:return None
    result=accepted.instant(value)*10_000_000
    require(result==result.to_integral_value(),'Timestamp exceeds .NET100ns precision')
    return int(result)


def research_ticks(value):
    if value is None:return None
    require(type(value)is int and value>0,'Research DC nanoseconds must be a positive integer')
    return value//100


def closed_drawdown(trades,time_key):
    current=peak=drawdown=Decimal(0)
    for trade in sorted(trades,key=lambda x:(x[time_key],x['Index'])):
        current+=trade['NetUsd'];peak=max(peak,current);drawdown=max(drawdown,peak-current)
    return drawdown


def summary(trades,time_key,policies):
    gross=sum((x['GrossUsd']for x in trades),Decimal(0));fees=sum((x['FeesUsd']for x in trades),Decimal(0))
    slip=sum((x.get('SeparateSlippageUsd',Decimal(0))for x in trades),Decimal(0));net=sum((x['NetUsd']for x in trades),Decimal(0))
    require(gross-fees-slip==net,'Independent trade gross/fees/slippage/net identity differs')
    count=Counter(x['Policy']for x in trades)
    return dict(Trades=len(trades),WinsNetOfCosts=sum(x['NetUsd']>0 for x in trades),LossesNetOfCosts=sum(x['NetUsd']<0 for x in trades),Breakevens=sum(x['NetUsd']==0 for x in trades),
        GrossPnlUsd=money(gross),CommissionUsd=money(fees),SeparateModeledSlippageUsd=money(slip),NetPnlUsd=money(net),ClosedEquityDrawdownUsd=money(closed_drawdown(trades,time_key)),
        PolicyTradeCounts={key:count[key]for key in sorted(set(policies)|count.keys())})


def count_gate(expected,actual):
    require(type(expected)is int and expected>=0 and type(actual)is int and actual>=0,'Nonnegative integer counts required')
    low=int((Decimal(expected)*(1-TOLERANCE)).to_integral_value(rounding=ROUND_CEILING))
    high=int((Decimal(expected)*(1+TOLERANCE)).to_integral_value(rounding=ROUND_FLOOR))
    return dict(Research=expected,Actual=actual,InclusiveMinimum=low,InclusiveMaximum=high,Passed=low<=actual<=high,
        ExactIntegerRequired=low==high,ZeroExpectedBasis='Require exactlyzero; no invented percentage denominator'if expected==0 else None)


def numeric_gates(expected,actual):
    reference=D(expected['NetPnlUsd']);net=D(actual['NetPnlUsd']);delta=net-reference;band=abs(reference)*TOLERANCE
    net_gate=dict(Applicable=reference!=0,Passed=abs(delta)<=band if reference!=0 else None,ResearchNetUsd=money(reference),ActualNetUsd=money(net),
        ActualMinusResearchUsd=money(delta),AbsoluteToleranceUsd=money(band)if reference!=0 else None,DirectionCrossing=reference*net<0,
        Formula='abs(actualNet-researchNet)<=0.10*abs(frozenResearchNet)',ZeroExpectedBasis='NotApplicable; no denominator substitution'if reference==0 else None)
    counts={key:count_gate(expected[key],actual[key])for key in ['Trades','WinsNetOfCosts','LossesNetOfCosts','Breakevens']}
    for policy in sorted(expected['PolicyTradeCounts'].keys()|actual['PolicyTradeCounts'].keys()):
        counts['Policy/'+policy]=count_gate(expected['PolicyTradeCounts'].get(policy,0),actual['PolicyTradeCounts'].get(policy,0))
    return net_gate,counts


def expected_trades(baseline,source):
    rows=baseline['expectedtrades'];require(isinstance(rows,list)and 0<len(rows)<=MAX_TRADES,'Bounded nonempty frozen research trades required')
    result=[]
    for i,row in enumerate(rows):
        direction=row['direction'];quantity=row['quantity'];require(type(direction)is int and direction in [-1,1]and type(quantity)is int and quantity==1,'Frozen reference must use oneES')
        require(row['date']==baseline['predeclaredvaluedate']and row['contract']==source['contract']and row['policy']in baseline['policies']and D(row['multiplier'])==50,'Frozen trade date/policy/contract/multiplier differs')
        entry=D(row['entryprice']);exit=D(row['exitprice']);gross=(exit-entry)*direction*50;fees=D(row['researchcommissionusd']);slip=D(row['researchmodeledslippageusd']);net=gross-fees-slip
        require(entry>0 and exit>0 and fees>=0 and slip>=0 and gross==D(row['gross'])and fees+slip==D(row['costs'])and net==D(row['net']),'Frozen research arithmetic differs')
        for key in ['entryns','exitns']:require(type(row[key])is int and row[key]>0,'Original research event nanoseconds required')
        require(row['exitns']>=row['entryns'],'Frozen research close precedes entry')
        if row.get('dcns')is not None:require(row['dcns']<=row.get('signalns',row['entryns'])<=row['entryns'],'Frozen research DC/signal exceeds entry')
        dc=research_ticks(row.get('dcns'));signal=research_ticks(row.get('signalns'))
        result.append(dict(Index=i+1,ResearchOfferId=row.get('offerid'),Policy=row['policy'],Contract=row['contract'],Direction=direction,Quantity=1,
            DcAnchorTicks=dc,DcRawNanoseconds=row.get('dcns'),SignalTicks=signal,SignalRawNanoseconds=row.get('signalns'),
            EntryTicks=row['entryns']//100,EntryRawNanoseconds=row['entryns'],ExitTicks=row['exitns']//100,ExitRawNanoseconds=row['exitns'],EntryPrice=entry,ExitPrice=exit,GrossUsd=gross,FeesUsd=fees,SeparateSlippageUsd=slip,NetUsd=net,
            ExitReason=row.get('reason'),Threshold=row.get('threshold'),EntryFraction=row.get('fraction'),TrailDistance=row.get('distance')))
    chronological=sorted(result,key=lambda x:(x['EntryRawNanoseconds'],x['Index']))
    require(all(b['EntryRawNanoseconds']>=a['ExitRawNanoseconds']for a,b in zip(chronological,chronological[1:])),'Frozen reference global oneES overlap')
    calculated=summary(result,'ExitRawNanoseconds',baseline['policies']);declared=baseline['expectedsummary']
    for key in ['Trades','WinsNetOfCosts','LossesNetOfCosts','Breakevens','GrossPnlUsd','CommissionUsd','NetPnlUsd','ClosedEquityDrawdownUsd']:
        require(D(calculated[key])==D(declared[key.lower()]),'Frozen summary differs from its original trades: '+key)
    require(D(calculated['SeparateModeledSlippageUsd'])==D(declared['modeledslippageusd']),'Frozen slippage total differs')
    return result,calculated


def actual_trades(bundle,baseline,source,preset):
    data=bundle['Data'];financial=bundle['Report']['output']['results']['financial'];through=ticks(data['scope']['throughlogicalutc']);rows=[];positions=set();tradeids=set()
    side_fee=D(preset['commissionpercontractsideusd']);require(side_fee>=0 and D(preset['slippageticks'])==0,'Predeclared actual BBO execution has zero additional modeled slippage')
    recipe=preset['financialrecipe'];require(data['scope']['portfolioid']==recipe['portfolioid']and data['scope']['fundid']==recipe['fundid'],'Frozen portfolio/fund scope differs')
    for i,trade in enumerate(data['trades']):
        require(all(isinstance(trade[k],str)and 0<len(trade[k])<=1024 for k in ['positionid','tradeid']),'Nonempty typed accepted position/trade IDs required')
        require(trade['positionid']not in positions and trade['tradeid']not in tradeids,'Duplicate accepted trade/position identity');positions.add(trade['positionid']);tradeids.add(trade['tradeid'])
        require(trade['contractid']==source['contract']and D(trade['cashmultiplier'])==50,'Actual source contract/multiplier differs')
        opening=trade['openingfills'];closing=trade['closingfills'];quantity=sum(x['signedquantity']for x in opening);direction=1 if quantity>0 else -1
        require(abs(quantity)==1 and sum(abs(x['signedquantity'])for x in opening)==1 and sum(abs(x['signedquantity'])for x in closing)==1,'Actual oneES position violated')
        for fill in opening+closing:
            require(isinstance(fill['externalexecutionid'],str)and 0<len(fill['externalexecutionid'])<=1024,'Nonempty typed external execution ID required')
            require(D(fill['commissionusd'])==abs(fill['signedquantity'])*side_fee,'Actual accepted commission differs from frozen per-side setting')
        entry=sum((D(x['price'])*abs(x['signedquantity'])for x in opening),Decimal(0));exit=sum((D(x['price'])*abs(x['signedquantity'])for x in closing),Decimal(0))
        gross=(exit-entry)*direction*50;fees=sum((D(x['commissionusd'])for x in opening+closing),Decimal(0));net=gross-fees;context=trade['executioncontext']
        # Optional adapter accounting values, if published, must agree with accepted fills.
        for key,want in [('entryprice',entry),('exitprice',exit),('grossusd',gross),('feesusd',fees),('netusd',net)]:
            if context.get(key)is not None:require(D(context[key])==want,'Published execution context accounting differs: '+key)
        if context.get('outcome')is not None:require(context['outcome']==('Win'if net>0 else 'Loss'if net<0 else 'Breakeven'),'Published outcome differs')
        dc=ticks(context.get('dcatutc'));signal=ticks(context.get('signalatutc'));entry_tick=min(ticks(x['filledatutc'])for x in opening);exit_tick=max(ticks(x['filledatutc'])for x in closing)
        require(entry_tick<=exit_tick<=through,'Accepted position exceeds selected cutoff')
        require(dc is None or dc<=entry_tick,'Future frozen DC anchor exceeds first accepted entry')
        require(signal is None or signal<=entry_tick and (dc is None or dc<=signal),'Frozen signal chronology exceeds accepted entry')
        evidence=context.get('evidence',{})
        if evidence.get('decisionid')is not None:require(accepted.guid(evidence['decisionid'])==accepted.guid(trade['decisionid']),'Frozen context decision linkage differs')
        if evidence.get('sessionid')is not None:
            parts=evidence['sessionid'].split('/');require(len(parts)>=3 and parts[0]==accepted.guid(bundle['Report']['accepted']['runid']).hex and parts[1]==baseline['predeclaredvaluedate']and parts[2]==source['contract'],'Foreign frozen session context')
        rows.append(dict(Index=i+1,TradeId=trade['tradeid'],PositionId=trade['positionid'],DecisionId=trade['decisionid'],OpeningWorkflowId=trade['openingworkflowid'],Policy=trade['policy'],Contract=trade['contractid'],Direction=direction,Quantity=1,
            DcAnchorTicks=dc,DcAtUtc=context.get('dcatutc'),SignalTicks=signal,SignalAtUtc=context.get('signalatutc'),EntryTicks=entry_tick,ExitTicks=exit_tick,
            EntryAtUtc=min(opening,key=lambda x:ticks(x['filledatutc']))['filledatutc'],ExitAtUtc=max(closing,key=lambda x:ticks(x['filledatutc']))['filledatutc'],EntryPrice=entry,ExitPrice=exit,GrossUsd=gross,FeesUsd=fees,SeparateSlippageUsd=Decimal(0),NetUsd=net,
            ExitReason=context['exitreason'],Threshold=context.get('lockedthreshold'),EntryFraction=context.get('entryfraction'),TrailDistance=context.get('traildistance'),ExecutionContext=context,
            OpeningFillIds=[x['executionfillid']for x in opening],ClosingFillIds=[x['executionfillid']for x in closing]))
    chronological=sorted(rows,key=lambda x:(x['EntryTicks'],x['Index']))
    require(all(b['EntryTicks']>=a['ExitTicks']for a,b in zip(chronological,chronological[1:])),'Actual global oneES nonoverlap differs')
    calculated=summary(rows,'ExitTicks',baseline['policies'])
    require(D(calculated['NetPnlUsd'])==D(financial['netpnlusd']),'Actual net total differs')
    return rows,calculated


def anchor(trade):
    return (trade['Policy'],trade['Contract'],trade['DcAnchorTicks'])if trade['DcAnchorTicks']is not None else None


def trade_comparison(reference,actual):
    differences=[]
    for key in ['Direction','Quantity','SignalTicks','EntryTicks','ExitTicks','EntryPrice','ExitPrice','GrossUsd','FeesUsd','SeparateSlippageUsd','NetUsd','ExitReason','Threshold','EntryFraction','TrailDistance']:
        left=reference.get(key);right=actual.get(key)
        if key in ['Threshold','EntryFraction','TrailDistance']and left is not None and right is not None:equal=D(left)==D(right)
        else:equal=left==right
        if not equal:differences.append(dict(Field=key,Research=left,Actual=right))
    gross=actual['GrossUsd']-reference['GrossUsd'];fee=actual['FeesUsd']-reference['FeesUsd'];recovered_slippage=reference['SeparateSlippageUsd'];delta=actual['NetUsd']-reference['NetUsd']
    require(gross-fee+recovered_slippage==delta,'Matched trade cost bridge differs')
    return dict(Match='UniquePolicyContractDc100nsAnchor',Anchor=dict(Policy=reference['Policy'],Contract=reference['Contract'],DcTicks=reference['DcAnchorTicks']),Research=reference,Actual=actual,Differences=differences,
        CostBridge=dict(ActualMinusResearchGrossUsd=gross,ActualMinusResearchFeesUsd=fee,ResearchSeparateSlippageNotChargedToActualBboUsd=recovered_slippage,ActualMinusResearchNetUsd=delta,Identity='netDelta=grossDelta-feeDelta+researchSeparateSlippage; actualPnL is not adjusted'),
        ExitReasonBasis='Research raw exit label and Application committed monitoring intent are preserved; enum spelling/independent closing-order causation equivalence is not inferred')


def match_trades(research,actual):
    groups=[defaultdict(list),defaultdict(list)]
    for target,rows in zip(groups,[research,actual]):
        for trade in rows:target[anchor(trade)].append(trade)
    pairs=[];unmatched=[]
    for key in sorted(groups[0].keys()|groups[1].keys(),key=lambda x:str(x)):
        left,right=groups[0].get(key,[]),groups[1].get(key,[])
        if key is not None and len(left)==len(right)==1:pairs.append(trade_comparison(left[0],right[0]));continue
        reason='MissingDcAnchor'if key is None else 'NonuniqueAnchor'if len(left)>1 or len(right)>1 else 'NoExactOtherSideAnchor'
        for side,rows in [('Research',left),('Actual',right)]:
            for trade in rows:unmatched.append(dict(Side=side,Reason=reason,Trade=trade))
    return pairs,unmatched


def pinned_reference(ref):
    raw,value=accepted.read(ref['path']);require(type(ref['bytes'])is int and len(raw)==ref['bytes']and hashlib.sha256(raw).hexdigest()==ref['sha256'],'Frozen source/preset descriptor differs')
    return value,accepted.file_ref(ref['path'],raw)


def compare(baseline_path,report_path,data_path,expected_baseline_sha256=PREDECLARED_NOV4_SHA256):
    baseline_raw,baseline=accepted.read(baseline_path);baseline_hash=hashlib.sha256(baseline_raw).hexdigest();require(baseline_hash==expected_baseline_sha256,'Predeclared frozen baseline hash differs')
    require(baseline['scope']=='PredeclaredGenuineFullDayResearchInitialManualReview_NotFinalAcceptance'and baseline['paiddata']is False and baseline['liveorders']is False,'Frozen offline initial-review scope required')
    require(len(baseline['policies'])==len(set(baseline['policies']))==3,'Frozen three-policy portfolio required')
    source,source_ref=pinned_reference(baseline['fullsource']);preset,preset_ref=pinned_reference(baseline['predeclaredbackendexecution']['preset'])
    day=baseline['predeclaredvaluedate'];require(source['valuedate']==day,'Source value-date differs')
    bundle=accepted.validate(report_path,data_path,'Historical',baseline['fullsource']['sha256'],baseline['predeclaredbackendexecution']['preset']['sha256'],preset)
    require(same_settings(bundle['Report']['output']['effectivesettings'],preset),'Effective preset types/values differ from immutable settings')
    financial=bundle['Report']['output']['results']['financial']
    require(type(financial['capitalaudit']['capitaljournalcount'])is int and financial['capitalaudit']['capitaljournalcount']==1,'Exactlyone integer capital grant count required')
    require(all(type(financial[k])is int and financial[k]>=0 for k in ['establishedtrades','closedtrades','brokerfills','openpositions','heldcapacityrows','workingcapacityrows','positioncapacityrows']),'Typed integer trade/fill/exposure counts required')
    require(bundle['Report']['output']['run']['stage']=='Completed'and bundle['Report']['output']['run']['isterminal']is True and bundle['Report']['output']['failure']is None,'Current owning run is not a clean terminal completion')
    inputs=bundle['Inputs'];require(inputs['startdate']==inputs['enddateinclusive']==day and D(inputs['initialcapitalusd'])==D(baseline['predeclaredbackendexecution']['initialcapitalusdsuppliedatstartonly']),'Frozen single-day/capital differs')
    data=bundle['Data'];results=bundle['Report']['output']['results'];replay=results['replay']
    require(len(data['sessions'])==1 and data['sessions'][0]['valuedate']==day and accepted.instant(data['sessions'][0]['startutc'])==accepted.instant(source['businessstartutc'])and accepted.instant(data['sessions'][0]['endexclusiveutc'])==accepted.instant(source['businessexclusiveendutc']),'Complete immutable business session interval differs')
    require(accepted.instant(replay['endedatutc'])==accepted.instant(source['businessexclusiveendutc'])and type(replay['inputframes'])is int and replay['inputframes']>0,'Full declared source EOF/clock completion required')
    research,expected=expected_trades(baseline,source);actual,observed=actual_trades(bundle,baseline,source,preset);pairs,unmatched=match_trades(research,actual)
    net_gate,count_gates=numeric_gates(expected,observed);numeric_pass=net_gate['Passed']is True and all(x['Passed']for x in count_gates.values())
    delta=D(observed['NetPnlUsd'])-D(expected['NetPnlUsd']);gross_delta=D(observed['GrossPnlUsd'])-D(expected['GrossPnlUsd']);fee_delta=D(observed['CommissionUsd'])-D(expected['CommissionUsd']);slip=D(expected['SeparateModeledSlippageUsd'])
    require(gross_delta-fee_delta+slip==delta,'Whole-day cost bridge differs')
    return dict(Version=1,Scope='FileOnlyApplicationResearchFullDayInitialManualReview_NotFinalAcceptance',EvidenceValid=True,ValueDate=day,RunId=bundle['Report']['accepted']['runid'],Generation=bundle['Report']['accepted']['generation'],
        BaselineSha256=baseline_hash,IsPredeclaredNov4Baseline=baseline_hash==PREDECLARED_NOV4_SHA256,EvidenceReadyForReview=True,ManualReviewReady=numeric_pass and not unmatched,Research=expected,Actual=observed,ActualCashUsd=money(results['financial']['ledgercashusd']),
        InitialNetGate=net_gate,IntegerCountGates=count_gates,ManualReviewReadiness=dict(EvidenceReadyForReview=True,ManualReviewReady=numeric_pass and not unmatched,Status='ReadyForUserRequestedManualReview'if numeric_pass and not unmatched else 'DiagnosticEvidenceOnly_OutsideNumericGateOrIncompleteMatching',InitialNumericGatePassed=numeric_pass,ExactAnchorMatchingComplete=not unmatched,ContextOrExitDifferencesNeedAttention=any(x['Differences']for x in pairs),AttentionRequired=bool(unmatched)or not numeric_pass or any(x['Differences']for x in pairs),FinalAcceptanceQualified=False),
        Matching=dict(Basis='Exact(policy,contract,DC UTC100ns anchor); research positive nanoseconds integer-dividedby100, .NET timestamps kept at full7digits. No nearesttime/ordinal pairing.',MatchedPairs=len(pairs),ResearchTrades=len(research),ActualTrades=len(actual),UnmatchedTrades=len(unmatched)),TradeByTrade=pairs,Unmatched=unmatched,
        CostBridge=dict(ActualMinusResearchGrossUsd=money(gross_delta),ActualMinusResearchFeesUsd=money(fee_delta),ResearchSeparateSlippageNotChargedToActualBboUsd=money(slip),ActualSeparateModeledSlippageUsd='0',ActualMinusResearchNetUsd=money(delta),Identity='actualNet-researchNet=(actualGross-researchGross)-(actualFees-researchFees)+researchSeparateSlippage',Attribution='Gross delta can include fill/timing/selection/unmatched trades; not identified as pure slippage.'),
        ExecutionModels=dict(Application='Actual accepted passiveBBO/TTL fills +actual commissions, zero extra modeledslippage per exactpreset',Research=baseline.get('researchexecution'),PriceNormalizationApplied=False,CostsChargedOnce=True),
        DrawdownBasis=dict(ClosedEquity='Chronological finalacceptedclose-fill realizedroundtrip netPnL; initialnetequity0, feesonce; reference uses originaltradeexitns order.',ActualIntratradeMarkedDrawdownUsd=None,UnavailableReason='Full authoritative intratrade equity path is not present in immutable Results; chart samples are not substituted',ResearchPublishedMarkedDrawdownUsd=baseline['expectedsummary'].get('researchmarkedintratradedrawdownusd')),
        ContextCoverage=dict(Actual='Frozen committed DC/execution context preserved per matched/unmatched trade; entry indicators remain explicitUnavailable when not captured',H2='Particular actual failure-filter pressure branch is not projected by this Results contract; not inferred from acceptance'),
        SourceCompletion=dict(ReportedInputFrames=replay['inputframes'],ReportedTimerFrames=replay.get('timerframes'),ThroughLogicalUtc=data['scope']['throughlogicalutc'],IndependentRawArchiveCardinalityScan=False),
        Provenance=dict(Baseline=accepted.file_ref(baseline_path,baseline_raw),SourceManifest=source_ref,StrategyPreset=preset_ref,Application=bundle['Provenance'],RuntimePackages=bundle['Packages']),
        Limitations=baseline.get('inputandstateparitylimitations',[])+['Initialnumericreviewandmatchedanchors do not establish final causalinput/model parity or resetrepeatability.','Missing/nonunique DC anchors remainunmatched; no forced nearestpairing.','Current Results lacks independent closing-order causation, completepositiontransitions/per-positionjournal links andcapturedentryindicators; missing coverage stays unavailable.'],
        FinalAcceptanceQualified=False,NoRuntimeActions=True,NoDatabaseActions=True,NoUiArithmetic=True,NoTraining=True,NoPaidData=True,NoLiveOrders=True)


def json_default(value):
    if isinstance(value,Decimal):return format(value,'f')
    raise TypeError(type(value).__name__)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ['baseline','backend-report','results-data','report']:parser.add_argument('--'+name,type=Path,required=True)
    parser.add_argument('--expected-baseline-sha256',default=PREDECLARED_NOV4_SHA256)
    args=parser.parse_args();require(not args.report.exists(),'CreateNew comparison report required')
    require(args.expected_baseline_sha256==PREDECLARED_NOV4_SHA256,'CLI is pinned to the approved frozen Nov4 baseline; no retuned baseline override')
    result=compare(args.baseline,args.backend_report,args.results_data,args.expected_baseline_sha256)
    with args.report.open('x',encoding='utf8')as file:json.dump(result,file,indent=2,default=json_default)
    print(json.dumps(dict(EvidenceValid=True,EvidenceReadyForReview=result['EvidenceReadyForReview'],ManualReviewReady=result['ManualReviewReady'],ManualReviewReadiness=result['ManualReviewReadiness'],InitialNetGate=result['InitialNetGate'],FinalAcceptanceQualified=False)))

if __name__=='__main__':main()
