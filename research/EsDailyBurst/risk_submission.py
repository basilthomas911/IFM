"""Causal risk-to-submit timing; nested SQL/actor spans are never added as disjoint time."""
import json,pathlib,collections,xml.etree.ElementTree as ET,hashlib,datetime
ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.test-results/es-risk-submission-latency-20261212'

def union(intervals):
    merged=[]
    for lo,hi in sorted(intervals):
        if hi<=lo:continue
        if merged and lo<=merged[-1][1]:merged[-1][1]=max(merged[-1][1],hi)
        else:merged.append([lo,hi])
    return sum(hi-lo for lo,hi in merged)

def analyze(folder):
    result=[]
    for path in sorted(folder.glob('*-Target-*.json')):
        if path.name.endswith(('.trace.json','.meters.json')):continue
        a=json.loads(path.read_text());tp=path.with_suffix('.trace.json')
        if not tp.exists():continue
        spans=json.loads(tp.read_text());freq=a['StopwatchFrequency'];scale=1000/freq
        end=a['Orders'][0]['Saved'];order=a['Orders'][0]['Id']
        broker=next(s for s in spans if s['Operation']=='broker.emulator.place' and s['Tags'].get('ifm.broker.order_id')==order)
        assert broker['Tags']['ifm.broker.dispatch_outcome']=='AcceptedForDispatch'
        risk=next(s for s in spans if s['Operation']=='risk.portfolio.evaluate' and s['Stopped']<broker['Started'])
        entity=risk['Tags']['ifm.workflow.entity']
        dispatch=next(s for s in spans if s['Operation']=='execution.authorized_dispatch' and s['Tags'].get('ifm.workflow.entity')==entity)
        assert risk['Started']<risk['Stopped']<=dispatch['Started']<=broker['Started']<=end<=broker['Stopped']
        def ms(lo,hi):return (hi-lo)*scale
        boundaries={'RiskApiCallMs':ms(risk['Started'],risk['Stopped']),
            'AuthorizationReplyToCommittedDispatchMs':ms(risk['Stopped'],dispatch['Started']),
            'CommittedDispatchToBrokerCallMs':ms(dispatch['Started'],broker['Started']),
            'AuthorizationReplyToBrokerCallMs':ms(risk['Stopped'],broker['Started']),
            'BrokerCallToDurableAcceptanceMs':ms(broker['Started'],end),
            'BrokerAdapterCallMs':ms(broker['Started'],broker['Stopped']),
            'AuthorizationReplyToDurableAcceptanceMs':ms(risk['Stopped'],end),
            'RiskApiStartToDurableAcceptanceMs':ms(risk['Started'],end),
            'EmulatorLedgerSaveMs':a['Orders'][0]['LedgerSaveMs'],
            'SignalToDurableOpeningOrderMs':a['EventToOpeningOrderMilliseconds']}
        assert abs(boundaries['RiskApiStartToDurableAcceptanceMs']-sum(boundaries[k] for k in [
            'RiskApiCallMs','AuthorizationReplyToCommittedDispatchMs','CommittedDispatchToBrokerCallMs','BrokerCallToDurableAcceptanceMs']))<1e-5
        causal={risk['TraceId'],dispatch['TraceId'],broker['TraceId']}
        actors=[s for s in spans if s['Operation']=='actor.process' and s['TraceId'] in causal and s['Started']<broker['Started'] and s['Stopped']>risk['Stopped']]
        def actor(name,verb):
            return next((s for s in actors if s['Tags'].get('ifm.actor.name')==name and s['Tags'].get('ifm.actor.verb')==verb),None)
        endpoints=[('Authorization reply -> committed workflow dispatch',risk['Stopped']),
            ('Committed workflow -> execution handoff starts',dispatch['Started'])]
        stages=[('StrategyExecutionHandoffCommand','Begin','Execution handoff admission/transitions'),
            ('PortfolioFundCommand','RegisterStrategyFundOrder','Register fund order'),
            ('TradeOrderCommand','CreateTradeOrder','Create trade order + handoff'),
            ('TradeOrderCommand','ApproveTradeOrder','Approve trade order + handoff'),
            ('TradeOrderCommand','ReadyTradeOrder','Ready trade order + handoff'),
            ('TradeOrderCommand','BindTradeOrderExecution','Bind execution + handoff'),
            ('OrderExecutionCommand','StartOrderExecution','Record/start order execution + handoff'),
            ('BrokerOrderCommand','CreateBrokerOrder','Create broker order + dispatch')]
        for name,verb,label in stages:
            s=actor(name,verb)
            if s is not None:endpoints.append((label,s['Started']))
        endpoints.append(('Broker adapter call -> durable emulator acceptance',broker['Started']))
        phases=[]
        for (label,lo),(_,hi) in zip(endpoints,endpoints[1:]):
            assert hi>=lo,(a['Label'],label)
            phases.append({'Phase':label,'Milliseconds':ms(lo,hi)})
        phases.append({'Phase':endpoints[-1][0],'Milliseconds':ms(broker['Started'],end)})
        assert abs(sum(p['Milliseconds'] for p in phases)-boundaries['AuthorizationReplyToDurableAcceptanceMs'])<1e-5
        # Measured provider elapsed time is overlapping evidence, not server CPU or exclusive actor overhead.
        db=[s for s in spans if (s['Source'].startswith('Npgsql') or s['Source']=='TomasAI.IFM.Storage.Postgres') and s['TraceId'] in causal
            and s['Started']<broker['Started'] and s['Stopped']>risk['Stopped']]
        clip=lambda s:(max(risk['Stopped'],s['Started']),min(broker['Started'],s['Stopped']))
        operations=collections.defaultdict(list)
        for s in db:operations[s['Source']+' / '+s['Operation']].append(s)
        dbdetail=[{'Operation':k,'Count':len(rows),'UnionMs':union([clip(s) for s in rows])*scale} for k,rows in operations.items()]
        commits=[s for s in db if s['Operation']=='postgresql.transaction.commit']
        fingerprints=collections.Counter(s['Tags'].get('sql.fingerprint') or s['Operation'] for s in db if s['Source'].startswith('Npgsql'))
        # Meter queue samples lack command identity and are outside actor trace context.
        # Never charge global warmup/other-actor queue waits to this order.
        dbstats={'ProviderBoundaryUnionMs':union([clip(s) for s in db])*scale,
            'NpgsqlSpanCount':sum(s['Source'].startswith('Npgsql') for s in db),
            'CommitCount':len(commits),'DistinctTransactionIds':len({s['Tags'].get('ifm.transaction.id') for s in commits}),
            'CommitUnionMs':union([clip(s) for s in commits])*scale,
            'Operations':sorted(dbdetail,key=lambda x:-x['UnionMs']),'TopSqlFingerprints':fingerprints.most_common(12)}
        timeline=[{'Actor':s['Tags'].get('ifm.actor.name'),'Verb':s['Tags'].get('ifm.actor.verb'),
            'StartFromAuthorizationReplyMs':ms(risk['Stopped'],s['Started']),
            'ElapsedClippedMs':ms(*clip(s)),'TraceId':s['TraceId'],'SpanId':s['SpanId']}
            for s in sorted(actors,key=lambda s:s['Started'])]
        result.append({'Label':a['Label'],'Boundary':'Real portfolio risk API reply -> broker adapter PlaceAsync entry -> durable emulator acceptance; not fill latency',
            **boundaries,'Phases':phases,'Database':dbstats,'ActorProcessingSpans':len(actors),
            'DistinctActors':len({s['Tags'].get('ifm.actor.name') for s in actors}),'ActorTimeline':timeline,
            'QueueAttribution':'Transition rows include transport, queue, actor processing and commits. Existing mailbox meter has no per-command identity; no pure queue total is inferred.',
            'Status':'Passed'})
    return result

traced=analyze(OUT/'traced');light=analyze(OUT/'boundaries')
tests={}
for name in ['risk-submission-traced.trx','risk-submission-boundaries.trx','broker-regression.trx']:
    if (OUT/name).exists():
        counters=ET.parse(OUT/name).find('.//{*}Counters').attrib
        tests[name]={k:int(counters[k]) for k in ['total','passed','failed','notExecuted']}
expected={'MorningBull-Target-False','MorningBear-Target-False','AfternoonBullFade-Target-False',
    'AfternoonBearExtension-Target-False','AfternoonBearExtension-Target-True'}
complete=len(traced)==len(light)==5 and len(tests)==3
if complete:
    assert {c['Label'] for c in traced}=={c['Label'] for c in light}==expected
    assert all(t['failed']==0 and t['passed']==t['total'] and t['total']>0 for t in tests.values())
report={'Status':'Passed' if complete else 'Incomplete','Traced':traced,'BoundaryOnly':light,'RegressionTests':tests,
    'NoLiveOrders':True,'NoPaidData':True,'ProductionLogicUnchanged':True}
if complete:
    files=['global.json','TomasAI.IFM.Application.TradeBroker/InteractiveBrokersEmulatorTradeBroker.cs',
        'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RiskManager/Realtime/ExecuteRiskManagement.cs',
        'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/EventProjector/IntrinsicTimeStrategyWorkflowEventProjector.cs',
        'TomasAI.IFM.Domain.Trade.IntegratedTests/Strategy/Workflow/IntrinsicTime/EsDailyLatencyProbe.cs']
    report['Provenance']={'CreatedUtc':datetime.datetime.now(datetime.timezone.utc).isoformat(),
        'Configuration':'Release/.NET 11, isolated integration infrastructure, labelled synthetic execution prerequisites',
        'SourceSha256':{p:hashlib.sha256((ROOT/p).read_bytes()).hexdigest() for p in files}}
(OUT/'analysis.json').write_text(json.dumps(report,indent=2))
for label,cases in [('Traced',traced),('Boundary only',light)]:
    print(label)
    for c in cases:print(c['Label'],{k:round(c[k],3) for k in ['RiskApiCallMs','AuthorizationReplyToBrokerCallMs','BrokerCallToDurableAcceptanceMs','AuthorizationReplyToDurableAcceptanceMs']})
lines=['# Risk authorization → broker submission measurements — 12 December 2026','',
'Release/.NET 11 isolated published ES/Daily actor/emulator round trips. All four strategies, plus the late-afternoon bearish window. No Development restart, backtesting controller, paid data or live orders. Synthetic reference/financial prerequisites remain labelled; no risk rule or durability check was bypassed.',
'',
'The start boundary is the real portfolio order-composition/risk API reply after its financial outcome has committed. The second boundary is the durable workflow projector observing that authorization and initiating execution handoff. The submission boundary is entry into `ITradeBroker.PlaceAsync`. The endpoint is completion of the emulator opening order’s durable ledger save. **None of these endpoints is a fill.**','',
'## Low-overhead boundary confirmation','',
'Only the three named boundary activities are sampled; actor/SQL tracing and meters are disabled. Values are elapsed wall time, not calculation CPU time. Five controlled cases are not production latency percentiles.','',
'| Case | Risk API call | Authorization reply → broker call | Broker call → durable acceptance | Authorization reply → durable acceptance |',
'| --- | ---: | ---: | ---: | ---: |']
for c in light:lines.append('| '+c['Label']+' | '+' | '.join(f"{c[k]:,.2f} ms" for k in ['RiskApiCallMs','AuthorizationReplyToBrokerCallMs','BrokerCallToDurableAcceptanceMs','AuthorizationReplyToDurableAcceptanceMs'])+' |')
lines+=['','## Fully traced path','',
'Chronological transition rows sum to authorization reply → durable emulator acceptance. Each includes its actor work, persistence, transport and waits until the next named boundary; the rows are not pure computation or pure mailbox overhead.','']
if traced:
    names=list(dict.fromkeys(p['Phase'] for c in traced for p in c['Phases']))
    lines+=['| Phase | '+' | '.join(c['Label'] for c in traced)+' |','| --- |'+' ---: |'*len(traced)]
    for n in names:lines.append('| '+n+' | '+' | '.join(f"{next((p['Milliseconds'] for p in c['Phases'] if p['Phase']==n),0):,.2f} ms" for c in traced)+' |')
    lines.append('| **Total** | '+' | '.join(f"**{c['AuthorizationReplyToDurableAcceptanceMs']:,.2f} ms**" for c in traced)+' |')
    lines+=['','## Overlapping supporting evidence','',
        '| Case | Actor-processing spans / distinct actors | Npgsql spans | DB-provider interval union | Commit count / interval union |',
        '| --- | ---: | ---: | ---: | ---: |']
    for c in traced:
        d=c['Database'];lines.append(f"| {c['Label']} | {c['ActorProcessingSpans']} / {c['DistinctActors']} | {d['NpgsqlSpanCount']} | {d['ProviderBoundaryUnionMs']:,.2f} ms | {d['CommitCount']} / {d['CommitUnionMs']:,.2f} ms |")
lines+=['','Provider spans include client SQL, connection/pool operations and explicit transaction-commit waits. Nested intervals are merged before calculating union time. DB and actor elapsed intervals overlap the chronological phase budget and must not be added to it. They do not isolate SQL-server CPU or network time.',
'','The existing mailbox wait meter has actor type but lacks per-command identity and is recorded before the processing activity starts. Global mailbox meter sums would include unrelated work. Consequently this report shows **correlated handoff/transition elapsed time**, and explicitly leaves pure per-command mailbox queue time unquantified. No residual is assigned wholesale to GC, actors or SQL.',
'','## Evidence','',
'Raw boundary timings, all full OTEL spans, transaction IDs, redacted SQL fingerprints, actor timelines and metrics are retained under `.test-results/es-risk-submission-latency-20261212`. `analysis.json` contains every case and the additive-boundary checks. `risk-submission-traced.trx` and `risk-submission-boundaries.trx` verify genuine automatic opening, full closing, financial reconciliation and ownership handoff. The test’s manual fixture preparation lookup is deferred until after automatic opening-order acceptance so it cannot create the measured order or race that path.',
'',
'Telemetry changes add only the risk API, committed-authorization dispatch and emulator adapter call spans, plus an opt-in boundary-only test listener. No production ordering, authorization, durability or trading rules were changed.']
lines+=['','## Reproduce','',
'Build `TomasAI.IFM.Domain.Trade.IntegratedTests` in Release using the existing artifact directory. Run the existing round-trip theory with `FullyQualifiedName~EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract&DisplayName~Target`.',
'',
'For full tracing set `IFM_ES_DAILY_LATENCY_OUTPUT` to the absolute `traced` directory, `IFM_ES_DAILY_LATENCY_TRACE=1`, and `IFM_ES_DAILY_LATENCY_DEFER_FIXTURE=1`. For the confirmation use the `boundaries` directory, `IFM_ES_DAILY_LATENCY_TRACE=0`, `IFM_ES_DAILY_LATENCY_BOUNDARIES=1`, and keep `IFM_ES_DAILY_LATENCY_DEFER_FIXTURE=1`. Run these passes sequentially, with no compiler or competing benchmark in their measured intervals. Use the TRX filenames listed above. Run the broker regression filter `FullyQualifiedName~BrokerCapabilityTests|FullyQualifiedName~ManualOrderEmulatorTests|FullyQualifiedName~DevelopmentEmulatorQuoteSafetyTests` with TRX filename `broker-regression.trx`.',
'',
'Then run `research/EsDailyBurst/risk_submission.py` with the installed research Python interpreter from the repository root. It verifies chronology, accepted broker outcome, phase sum equality, expected strategy/window labels and successful TRX counters before reporting complete.']
(ROOT/'research/EsDailyBurst/Risk-Submission-2026-12-12.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
