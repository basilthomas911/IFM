using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Projection/lifetime fixtures only, not financial execution or durability qualification.</summary>
public sealed class BacktestingResidentCurrentFinancialProjectionTests
{
    [Fact]public void Qualified_exit_is_a_separate_zero_operator_event_and_missing_exit_evidence_never_creates_one()
    {
        var risk=Guid.NewGuid();var output=Output(risk);var opening=Guid.NewGuid();var closing=Guid.NewGuid();
        var open=new BacktestingResidentFinancialReceipt(risk,1,"OpeningOrderFilled","open",null,opening,"open-order",1,6000,1,new(2026,11,4,14,30,3,DateTimeKind.Utc)){WorkflowDecisionId=risk};
        var close=new BacktestingResidentFinancialReceipt(Guid.NewGuid(),1,"ClosingOrderFilled","close",null,closing,"close-order",-1,6005,1,new(2026,11,4,14,30,7,DateTimeKind.Utc)){WorkflowDecisionId=risk,ExitReason="Actual monitor reason",ExitObservedNs=1793802607000000000,ExitSourceOrdinal=8,ExitOrdinalCoordinate="OwnerMonitorDeliveryOrdinal"};
        var accepted=open with{Effect="AcceptedForDispatch"};output=output with{FinancialView=output.FinancialView! with{Receipts=[accepted,open,close]}};
        var page=Wire(BacktestingResidentDisplayProjection.Display(output));Assert.Single(page.GetProperty("rows").EnumerateArray());var financial=Assert.Single(page.GetProperty("financialEvents").EnumerateArray());Assert.Equal(closing.ToString("D"),financial.GetProperty("rowId").GetString());
        var shared=page.GetProperty("snapshot").GetProperty("rows").EnumerateArray().Single(r=>r.GetProperty("id").GetString()==closing.ToString("D"));Assert.Equal("MorningBull-Close",shared.GetProperty("signal").GetString());Assert.Empty(shared.GetProperty("actors").EnumerateArray());
        var detail=Wire(BacktestingResidentDisplayProjection.Workflow(output,closing,null));Assert.Equal("StrategyExit",detail.GetProperty("eventKind").GetString());Assert.Equal(output.Run.Revision,detail.GetProperty("revision").GetInt64());Assert.Empty(detail.GetProperty("operators").EnumerateArray());Assert.Equal(3,detail.GetProperty("roots").GetArrayLength());Assert.Equal("",shared.GetProperty("futuresPrice").GetString());
        var incomplete=output with{FinancialView=output.FinancialView with{Receipts=[accepted,open,close with{ExitObservedNs=null}]}};Assert.Empty(Wire(BacktestingResidentDisplayProjection.Display(incomplete)).GetProperty("financialEvents").EnumerateArray());
        var partial=output with{FinancialView=output.FinancialView with{Receipts=[accepted,open with{SignedQuantity=2},close]}};Assert.Empty(Wire(BacktestingResidentDisplayProjection.Display(partial)).GetProperty("financialEvents").EnumerateArray());
    }
    [Fact]public void Explicit_financial_handoff_sentence_is_not_rewritten()
    {
        var output=Output(Guid.NewGuid());var batch=output.View!.Batches[0];var body="Observed  open position; required Flat.\nA second entry was not admitted.";output=output with{FinancialView=output.FinancialView! with{Receipts=[]},View=output.View with{Batches=[batch with{FinancialHandoff=new("Rejected",Guid.NewGuid(),body)}]}};
        var row=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("rows")[0];Assert.Equal(body,row.GetProperty("terminalExplanation").GetString());Assert.Equal(body,row.GetProperty("financialEffects").GetProperty("explanation").GetString());Assert.Equal("RiskApproved",row.GetProperty("operators")[4].GetProperty("businessDecision").GetString());
    }
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    static JsonElement Wire(object value)=>JsonSerializer.SerializeToElement(value,Json);
    static BacktestingResidentFinancialView View(Guid run,Guid epoch,Guid decision,long sequence=1)=>new(run,epoch,sequence,4,12,
        new(2026,11,4,14,30,0,DateTimeKind.Utc),"isolated","USD",100000,100100,"Flat",0,true,true,
        [new(decision,701,"ClosingOrderFilled","actual-order","actual-operation",Guid.NewGuid(),"actual-order")]);
    static BacktestingResidentOutput Output(Guid decision)
    {
        var run=Guid.NewGuid();var epoch=Guid.NewGuid();var at=DateTimeOffset.UtcNow;
        var identity=new EsDailyIdentity(new("EsDailyStrategySnapshot"),run.ToString("N"),run.ToString("N"),Guid.NewGuid(),"evaluation","snapshot","group",EsDailyStrategyCode.MorningBull,"Daily","UnitOnly");
        var snapshot=new EsDailyStrategySnapshot{Identity=identity,ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){GeneratedNs=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","UnitOnly",ExactText:"1793802603000000000"))})};
        var decisions=Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyOperatorResult{Identity=identity,SnapshotHash=new('a',64),DecisionId=op==EsDailyOperator.RiskManagement?decision.ToString("D"):Guid.NewGuid().ToString("D"),Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=op switch{EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,EsDailyOperator.RiskManagement=>EsDailyBusinessDecision.RiskApproved,_=>EsDailyBusinessDecision.Eligible},ReasonCode="UnitOnly",Explanation="Captured strategy outcome",EvaluatorVersion="UnitOnly"}).ToImmutableArray();
        var receipt=new BacktestingRunReceipt(run,1,1,Guid.NewGuid(),"Completed",new('a',64),"","","UnitOnly",at,at,true);
        return new(receipt,Guid.NewGuid(),1,["MorningBull"],"Completed","NotRequested",null,null,
            new(run,1,1,epoch,0,[new(1,[snapshot],decisions)],false),SessionDate:new(2026,11,4),SourceEpoch:epoch)
            {FinancialView=View(run,epoch,decision),FinancialStatus=new(run,epoch,"Joined",true,true,true,true)};
    }
    [Fact] public void Receipts_link_only_to_matching_risk_decision_without_rewriting_operator_outcome()
    {
        var output=Output(Guid.NewGuid());var row=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("rows")[0];
        Assert.Equal("Pending",row.GetProperty("terminalState").GetString());
        Assert.Equal("Closed",row.GetProperty("financialEffects").GetProperty("status").GetString());
        Assert.Equal("actual-order",row.GetProperty("financialEffects").GetProperty("receipts")[0].GetProperty("receiptId").GetString());
        var foreign=output with{FinancialView=output.FinancialView! with{Receipts=[output.FinancialView!.Receipts[0] with{DecisionId=Guid.NewGuid()}]}};
        Assert.Equal("NotObserved",Wire(BacktestingResidentDisplayProjection.Display(foreign)).GetProperty("rows")[0].GetProperty("financialEffects").GetProperty("status").GetString());
    }
    [Fact] public void Foreign_run_or_source_financial_evidence_is_rejected()
    {
        var output=Output(Guid.NewGuid());
        Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Display(output with{FinancialView=output.FinancialView! with{RunId=Guid.NewGuid()}}));
        Assert.Throws<BacktestingControlFailure>(()=>BacktestingResidentDisplayProjection.Charts(output with{FinancialView=output.FinancialView! with{SourceEpoch=Guid.NewGuid()}},null));
    }
    [Fact] public void Explicit_committed_workflow_mapping_links_distinct_close_identity_and_never_falls_back_on_a_foreign_mapping()
    {
        var workflow=Guid.NewGuid();var technicalClose=Guid.NewGuid();var output=Output(workflow);
        var actual=output.FinancialView!.Receipts[0] with{DecisionId=technicalClose,WorkflowDecisionId=workflow,
            EvaluationId="actual-evaluation",SnapshotId="actual-snapshot",SnapshotHash=new('a',64),
            ExitReason="PLAN.ES_DAILY.TRAILING_DRAWDOWN",ExitObservedNs=1793804400000000000,ExitSourceOrdinal=null};
        output=output with{FinancialView=output.FinancialView with{Receipts=[actual]}};
        var row=Wire(BacktestingResidentDisplayProjection.Display(output)).GetProperty("rows")[0];
        Assert.Equal("Pending",row.GetProperty("terminalState").GetString());
        var effects=row.GetProperty("financialEffects");Assert.Equal("Closed",effects.GetProperty("status").GetString());
        Assert.Equal(technicalClose,effects.GetProperty("receipts")[0].GetProperty("decisionId").GetGuid());
        Assert.Equal("PLAN.ES_DAILY.TRAILING_DRAWDOWN",effects.GetProperty("receipts")[0].GetProperty("exitReason").GetString());
        var foreign=output with{FinancialView=output.FinancialView with{Receipts=[actual with{WorkflowDecisionId=Guid.NewGuid(),DecisionId=workflow}]}};
        Assert.Equal("NotObserved",Wire(BacktestingResidentDisplayProjection.Display(foreign)).GetProperty("rows")[0].GetProperty("financialEffects").GetProperty("status").GetString());
    }
    [Fact] public void Submission_console_requires_accepted_opening_operation_and_uses_receipt_time()
    {
        var decision=Guid.NewGuid();var operation=Guid.NewGuid();var output=Output(decision);var at=new DateTime(2026,11,4,14,30,7,DateTimeKind.Utc);
        var opening=new BacktestingResidentFinancialReceipt(decision,701,"OpeningOrderPending","opening",null,operation,"broker");
        var acceptance=opening with{Effect="AcceptedForDispatch",ReceiptId="accepted",OccurredAtUtc=at};
        JsonElement[] Statuses(BacktestingResidentOutput value)=>Wire(BacktestingResidentDisplayProjection.Display(value)).GetProperty("statusRows").EnumerateArray().Where(s=>s.GetProperty("id").GetString()!.StartsWith("financial:",StringComparison.Ordinal)).ToArray();
        var pending=output with{FinancialView=output.FinancialView! with{Receipts=[opening]}};Assert.Empty(Statuses(pending));
        var foreign=pending with{FinancialView=pending.FinancialView! with{Receipts=[opening,acceptance with{OperationId=Guid.NewGuid()}]}};Assert.Empty(Statuses(foreign));
        Assert.Empty(Statuses(pending with{FinancialView=pending.FinancialView! with{Receipts=[opening,acceptance with{BrokerOrderId="foreign"}]}}));
        Assert.Empty(Statuses(pending with{FinancialView=pending.FinancialView! with{Receipts=[opening,acceptance with{TradeId=702}]}}));
        var accepted=pending with{FinancialView=pending.FinancialView! with{Receipts=[opening,acceptance]}};var status=Assert.Single(Statuses(accepted));
        Assert.StartsWith("Order Submitted: ",status.GetProperty("message").GetString());Assert.Equal("",status.GetProperty("phase").GetString());Assert.Equal(new DateTimeOffset(at),status.GetProperty("time").GetDateTimeOffset());
        var acceptedPage=Wire(BacktestingResidentDisplayProjection.Display(accepted));Assert.Equal("OrderSubmitted",acceptedPage.GetProperty("rows")[0].GetProperty("terminalState").GetString());var acceptedGrid=acceptedPage.GetProperty("snapshot").GetProperty("rows")[0];Assert.Equal("Order Submitted",acceptedGrid.GetProperty("endState").GetString());Assert.Equal("Continued",acceptedGrid.GetProperty("actors")[4].GetProperty("state").GetString());
        var pendingPage=Wire(BacktestingResidentDisplayProjection.Display(pending));Assert.Equal("Pending",pendingPage.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("endState").GetString());Assert.Equal("Processing",pendingPage.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("actors")[4].GetProperty("state").GetString());Assert.Empty(pendingPage.GetProperty("statusRows").EnumerateArray());
        var loss=accepted with{FinancialView=accepted.FinancialView! with{CashBalance=99900,Receipts=[opening,acceptance,opening with{Effect="ClosingOrderFilled"}]}};
        Assert.StartsWith("Order Submitted: ",Assert.Single(Statuses(loss)).GetProperty("message").GetString());
    }
    [Fact] public void Rejected_async_handoff_has_one_no_trade_outcome_with_original_five_processed_decisions()
    {
        var output=Output(Guid.NewGuid()) with{FinancialView=null};var batch=output.View!.Batches[0];
        batch=batch with{FinancialHandoff=new("Rejected",Guid.NewGuid(),"PositionAlreadyOpen")};output=output with{View=output.View with{Batches=[batch]}};
        var page=Wire(BacktestingResidentDisplayProjection.Display(output));var row=page.GetProperty("snapshot").GetProperty("rows")[0];Assert.Equal("No Trade",row.GetProperty("endState").GetString());Assert.Equal(5,page.GetProperty("rows")[0].GetProperty("operators").GetArrayLength());Assert.Equal("No Trade",row.GetProperty("actors")[4].GetProperty("state").GetString());Assert.Equal(4,row.GetProperty("actors").EnumerateArray().Count(a=>a.GetProperty("state").GetString()=="Continued"));Assert.Single(page.GetProperty("statusRows").EnumerateArray());
    }
    [Fact] public void Chart_coverage_uses_actual_financial_observation_instead_of_claiming_execution_disabled()
    {
        var output=Output(Guid.NewGuid());var chart=Wire(BacktestingResidentDisplayProjection.Charts(output,null));
        Assert.Equal(100100,chart.GetProperty("financial").GetProperty("cashBalance").GetDecimal());
        Assert.False(chart.GetProperty("noCoverage").TryGetProperty("Financial",out _));
        var waiting=Wire(BacktestingResidentDisplayProjection.Charts(output with{FinancialView=null},null));
        Assert.Contains("Waiting",waiting.GetProperty("noCoverage").GetProperty("Financial").GetString());
    }
    [Fact] public async Task Later_financial_view_advances_revision_without_new_wave_and_is_retained_after_disposal()
    {
        var date=new DateOnly(2026,11,4);var hash=new string('a',64);var runner=new Runner();
        await using var session=new BacktestingResidentSession(TimeProvider.System);
        session.Bind(new(Guid.NewGuid(),1,new("UnitOnly",hash,hash,date,date),["MorningBull"],1),runner);
        var run=session.Start(new(Guid.NewGuid(),date,date,100000,hash,hash));await runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var scope=runner.Owned!;scope.View=View(scope.RunId,scope.SourceEpoch,Guid.NewGuid());var first=session.Output(run.RunId);
        scope.View=scope.View with{PublicationSequence=2,BrokerCommitRevision=5,FinancialRevision=13,CashBalance=100200};
        var later=session.Output(run.RunId);Assert.True(later.Run.Revision>first.Run.Revision);Assert.Equal(100100,first.FinancialView!.CashBalance);Assert.Equal(100200,later.FinancialView!.CashBalance);Assert.Empty(later.View!.Batches);
        runner.Release.SetResult();await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));Assert.True(scope.Disposed);Assert.Equal(100200,session.Output(run.RunId).FinancialView!.CashBalance);Assert.Equal(1,scope.RunCalls);
    }
    [Fact] public async Task Financial_projection_failure_does_not_block_normal_financial_join_or_disposal()
    {
        var date=new DateOnly(2026,11,4);var hash=new string('a',64);var runner=new Runner();
        await using var session=new BacktestingResidentSession(TimeProvider.System);
        session.Bind(new(Guid.NewGuid(),1,new("UnitOnly",hash,hash,date,date),["MorningBull"],1),runner);
        var run=session.Start(new(Guid.NewGuid(),date,date,100000,hash,hash));await runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Owned!.ThrowView=true;runner.Release.SetResult();await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var output=session.Output(run.RunId);Assert.Equal("Completed",output.ExecutionOutcome);Assert.True(output.FinancialStatus!.ReleaseQualified);
        Assert.True(runner.Owned.Disposed);Assert.Null(output.FinancialView);Assert.Contains("FINANCIAL_VIEW_UNAVAILABLE",output.FinancialViewError);
    }
    sealed class Runner:IBacktestingResidentFinancialRunner
    {
        public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Scope? Owned;
        public ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingResidentRunContext run,CancellationToken token){Owned=new(run,this);return ValueTask.FromResult<IBacktestingResidentFinancialScope>(Owned);}
        public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)=>throw new InvalidOperationException();
    }
    sealed class Scope(BacktestingResidentRunContext run,Runner runner):IBacktestingResidentFinancialScope
    {
        public Guid RunId=>run.RunId;public Guid SourceEpoch=>run.SourceEpoch;public int RunCalls;public bool Disposed;bool joined;
        public BacktestingResidentFinancialView? View;public bool ThrowView;
        public BacktestingResidentFinancialView? FinancialView=>ThrowView?throw new InvalidDataException("Pure projection failure"):View;
        public BacktestingResidentFinancialStatus FinancialStatus=>new(RunId,SourceEpoch,joined?"Joined":"Owned",true,joined,joined,joined);
        public async Task<BacktestingResidentRunResult> RunAsync(CancellationToken token){RunCalls++;runner.Entered.SetResult();await runner.Release.Task;return new(BacktestingResidentOutcome.NoTrade,"Lifetime fixture",Wire(new{UnitOnly=true}));}
        public Task CompleteAsync(CancellationToken token){joined=true;return Task.CompletedTask;}
        public ValueTask DisposeAsync(){Disposed=true;return ValueTask.CompletedTask;}
    }
}
