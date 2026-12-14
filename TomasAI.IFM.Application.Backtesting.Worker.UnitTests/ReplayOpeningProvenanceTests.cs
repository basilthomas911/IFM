using MessagePack;
using TomasAI.IFM.Application.EventSourcing;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Controlled typed persistence/wire join tests; not historical trading.</summary>
public sealed class ReplayOpeningProvenanceTests
{
    [Theory]
    [InlineData("valid")][InlineData("missing-execution")][InlineData("attempt")][InlineData("component")]
    [InlineData("trade-id")][InlineData("fill")][InlineData("missing-workflow")][InlineData("embedded-workflow")]
    [InlineData("assignment")][InlineData("source")][InlineData("payload")][InlineData("status")]
    [InlineData("order-component")][InlineData("duplicate-execution-component")][InlineData("duplicate-order-component")]
    public async Task Cleared_lifecycle_fields_require_exact_accepted_execution_decision_and_workflow(string change)
    {
        var events=Substitute.For<IEventSourceActorDbContext>();var trades=Substitute.For<ITradeDbReadContext>();
        var session=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");
        var decision=new EsDailyEntryDecision{Id=Guid.NewGuid(),Accepted=true,TradeDirection=1,Policy="ES.Daily.MorningBull.GuardedEntry.v1"};
        var activation=new EsDailySessionActivation{SourceEpoch=Guid.NewGuid(),Portfolio=new(Guid.NewGuid(),1,"strategy-workflow.es-daily-portfolio",new('a',64)),
            AssignmentId=Guid.NewGuid(),AssignmentRevision=1,CalendarVersion="controlled",RthOpenUtc=new(2026,11,4,14,30,0,DateTimeKind.Utc),FlattenUtc=new(2026,11,4,20,45,0,DateTimeKind.Utc)};
        var fact=new EsDailySessionStateSnapshottedEvent{Id=Guid.NewGuid(),EntityId=session,EventId=91,CommandId=Guid.NewGuid(),
            Subject=new(ActorType.Event,EsDailySessionStateSnapshottedEvent.Actor,EsDailySessionStateSnapshottedEvent.Verb,session.Format()),
            Definition=new(){Id=session,Revision=2,Activation=activation,CapacityDecisionId=decision.Id,Decisions=[decision]},NewDecisionIds=[decision.Id]};
        var evidence=new EsDailyEntryEvidence{DecisionEventLogId=91,DecisionStreamVersion=3,DecisionSourceEventId=fact.Id,SessionId=session,Decision=decision,
            Portfolio=activation.Portfolio,AssignmentId=activation.AssignmentId,AssignmentRevision=1,SourceEpoch=activation.SourceEpoch,CalendarVersion=activation.CalendarVersion,
            FlattenAtUtc=activation.FlattenUtc,EntryWindowEndUtc=activation.RthOpenUtc.AddMinutes(90)};
        events.GetEventLogByEventIdAsync(91,Arg.Any<CancellationToken>()).Returns(new EventLogReadModel(101,nameof(EsDailySessionStateSnapshottedEvent),typeof(EsDailySessionStateSnapshottedEvent).AssemblyQualifiedName!,91,
            EventLogMessagePackCodec.Shared.Serialize(fact),fact.CommandId,"2026-11-04T14:33:00Z",3));
        events.GetEventStreamIdFromDbAsync(session.CommandStream).Returns(new EventStreamIdReadModel(change=="source"?102:101,session.CommandStream));
        var workflow=Guid.NewGuid();var attempt=Guid.NewGuid();var component=Guid.NewGuid();var at=activation.RthOpenUtc.AddMinutes(3);
        var entry=new DailyFuturesEntryState{ValueDate=session.Date,EsDaily=evidence,OpeningWorkflowId=workflow};
        var view=new IntrinsicTimeStrategyWorkflowView{WorkflowId=new(workflow),TriggerEventId=decision.Id,DailyFuturesEntry=entry,
            EntityId=new(){Assignment=new(101,701,"controlled","Future","ES",TimeFrameType.Daily,default,1,at,null)}};
        var accepted=new ExecuteOrderCompositionPipelineCommand{EntityId=new(view.EntityId,new(workflow),5),WorkflowView=view};
        var legs=new[]{new TradeLegDefinition{TradeLegId=Guid.NewGuid(),ContractId=session.Contract,CashMultiplier=50,SignedQuantity=1}};
        var fill=new ExecutionFillEvidence{ExecutionFillId=Guid.NewGuid(),ExecutionAttemptId=attempt,ComponentId=component,TradeLegId=legs[0].TradeLegId,
            SignedQuantity=1,ContractId=session.Contract,Price=6002.25m,Commission=1,FilledAtUtc=at,ExternalExecutionId="controlled-opening"};
        var part=new TradeOrderComponentDefinition{ComponentId=component,ReservedTradeId=1,StrategyKind=TradeStrategyKind.FuturesOutright,Legs=legs};
        var order=new TradeOrderDefinition{Id=new(101,701,1),StrategyWorkflowId=workflow,Components=[part],PositionType=TradeOrderPositionType.Opening,
            DecisionEvidence=MarketDecisionEvidence.Capture(accepted,at)};
        var execution=new OrderExecutionDefinition{TradeOrderId=order.Id,ExecutionAttemptId=attempt,Status=OrderExecutionStatus.Filled,
            PositionType=TradeOrderPositionType.Opening,Order=order,Components=[part],Fills=[fill]};
        var trade=new EstablishedTradeDefinition{Id=new(101,701,1,1),ExecutionAttemptId=attempt,SourceComponentId=component,
            StrategyKind=TradeStrategyKind.FuturesOutright,Legs=legs,OriginalFills=[fill],DailyFuturesEntry=entry with{Consumed=true,OpeningWorkflowId=null,OpeningDcTriggerId=null}};
        execution=change switch{
            "attempt"=>execution with{ExecutionAttemptId=Guid.NewGuid()},"component"=>execution with{Components=[part with{ComponentId=Guid.NewGuid()}]},
            "trade-id"=>execution with{Components=[part with{ReservedTradeId=2}]},"fill"=>execution with{Fills=[fill with{Price=6003}]},
            "missing-workflow"=>execution with{Order=order with{StrategyWorkflowId=null}},
            "embedded-workflow"=>execution with{Order=order with{DecisionEvidence=MarketDecisionEvidence.Capture(accepted with{EntityId=accepted.EntityId with{WorkflowId=new(Guid.NewGuid())}},at)}},
            "payload"=>execution with{Order=order with{DecisionEvidence=order.DecisionEvidence! with{PayloadSha256=new('f',64)}}},
            "status"=>execution with{Status=OrderExecutionStatus.Submitted},
            "order-component"=>execution with{Order=order with{Components=[part with{ReservedTradeId=2}]}},
            "duplicate-execution-component"=>execution with{Components=[part,part]},
            "duplicate-order-component"=>execution with{Order=order with{Components=[part,part]}},_=>execution};
        if(change=="assignment")view=view with{EntityId=view.EntityId with{Assignment=view.EntityId.Assignment! with{FundId=702}}};
        trades.GetOrderExecutionAsync(order.Id,attempt,Arg.Any<CancellationToken>()).Returns(change=="missing-execution"?null:execution);
        trades.GetIntrinsicTimeStrategyWorkflowViewAsync(new(workflow),Arg.Any<CancellationToken>()).Returns(view);
        var verified=await new ReplayTradeRoundTripVerifier(events,trades).ResolveOpeningWorkflowIdAsync(trade,default);
        Assert.Equal(change=="valid"?(Guid?)workflow:null,verified);
        Assert.Null(trade.DailyFuturesEntry.OpeningWorkflowId);
        if (verified is { } actualWorkflow)
        {
            // The grid adapter is downstream of the real accepted-order/component,
            // committed decision and workflow joins above; it never invents a workflow ID.
            var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(trade.Id, trade.StrategyKind),
                DailyFuturesEntry = trade.DailyFuturesEntry, AsOfUtc = at, IsOpen = true };
            var context = global::TomasAI.IFM.Application.Backtesting.Worker.ResultViews.ReplayResultsExecutionContext.Capture(trade, position, actualWorkflow, new(at));
            Assert.Equal(workflow.ToString("N"), context.Evidence["openingWorkflowId"]);
            Assert.Equal("Unavailable", context.AtEntry!.Availability);
            Assert.Equal("Unavailable", context.AtDc!.Availability); // This legacy-shaped fixture captured no DC receipt.
        }
    }
}
