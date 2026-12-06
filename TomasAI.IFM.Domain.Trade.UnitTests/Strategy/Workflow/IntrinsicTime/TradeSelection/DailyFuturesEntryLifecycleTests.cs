using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.TestSupport.ResidentActors;
using S=TomasAI.IFM.Tests.Support.DailyAtrFuturesScenario;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.TradeSelection;

// The disposable PostgreSQL fixture owns process-wide credential settings.
// Keep it outside parallel tests that install and restore those same settings.
[Collection(TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowDecisionQualificationCollection.Name)]
public sealed class DailyFuturesEntryLifecycleTests
{
    static async Task<TradeSelectionHandoffTests.Fixture> Selected()
    {
        var c=await TradeSelectionFixture.Command(atUtc:S.At.AddSeconds(1),contractId:S.Contract,compositionReady:true);
        var signal=c.TriggerEvent.FuturesItiSignal! with { IntrinsicTimeMode=IntrinsicTimeModeType.Trending,IntrinsicPrice=103,IntrinsicTime=c.EvaluatedAtUtc };
        var trigger=c.TriggerEvent with { FuturesItiSignal=signal };
        c=c with { TriggerEvent=trigger,WorkflowView=c.WorkflowView with { TriggerEvent=trigger,DailyFuturesEntry=S.Arm with {LifecycleVersion=1} } };
        var f=new TradeSelectionHandoffTests.Fixture(c);f.Accept();
        Assert.False(f.State.CurrentView!.DailyFuturesEntry!.Consumed);
        Assert.Equal(c.WorkflowId.Value,f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        return f;
    }
    static IntrinsicTimeStrategyWorkflowView Terminal(IntrinsicTimeStrategyWorkflowView view)=>view with
    { Status=WorkflowStrategyMachineStatus.Failed,Outcome=StrategyWorkflowOutcome.PipelineFailed,TerminalAtUtc=S.At.AddSeconds(2),CurrentStage=StrategyWorkflowStage.OrderComposition,CompositionHandoff=null };
    static SettleDailyFuturesEntryCommand Observation(IntrinsicTimeStrategyWorkflowView view,bool fills,bool terminal=false,bool cancelled=false)=>new()
    { CommandId=Guid.NewGuid(),SourceEventId=Guid.NewGuid(),EntityId=view.EntityId,OpeningWorkflowId=new(view.DailyFuturesEntry!.OpeningWorkflowId!.Value),
        DcTriggerId=view.DailyFuturesEntry.OpeningDcTriggerId!.Value,HasFills=fills,Terminal=terminal,ConfirmedZeroFillCancellation=cancelled,
        Subject=new(ActorType.Command,SettleDailyFuturesEntryCommand.Actor,SettleDailyFuturesEntryCommand.Verb,view.EntityId.Format()) };

    [Fact]
    public async Task Selection_is_pending_and_actual_composition_failure_rearms_the_same_DC()
    {
        var f=await Selected();var view=f.State.CurrentView!;
        Assert.Equal("TS.DAILY.OPENING_PENDING",DailyFuturesEntryRules.Rejection(view,Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.RegimeDirection.Up,f.Clock.Now));
        f.Restore(view with {CurrentStage=StrategyWorkflowStage.OrderComposition,CompositionHandoff=null});
        var fail=new FailOrderCompositionCommand {CommandId=Guid.NewGuid(),EntityId=view.EntityId,WorkflowId=view.WorkflowId,InputWorkflowRevision=view.WorkflowRevision,
            SourceEventId=Guid.NewGuid(),Failure=new(){ErrorCode=23004,ErrorType="OrderCompositionPreparationFailed",ErrorMessage="InvalidQuote",FailedAtUtc=f.Clock.Now}};
        Assert.True(fail.Execute(f.Context,f.State).Success);
        var released=f.State.CurrentView!.DailyFuturesEntry!;
        Assert.False(released.Consumed);Assert.Null(released.OpeningWorkflowId);Assert.Equal(S.Arm.DcTriggerId,released.DcTriggerId);
        Assert.Null(DailyFuturesEntryRules.Rejection(f.State.CurrentView,Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.RegimeDirection.Up,f.Clock.Now));
        var next=await TradeSelectionFixture.Command(atUtc:S.At.AddSeconds(2),contractId:S.Contract,compositionReady:true);
        var trigger=next.TriggerEvent with {FuturesItiSignal=next.TriggerEvent.FuturesItiSignal! with {IntrinsicPrice=103,IntrinsicTimeMode=IntrinsicTimeModeType.Trending}};
        next=next with {TriggerEvent=trigger,WorkflowView=next.WorkflowView with {TriggerEvent=trigger,DailyFuturesEntry=released}};
        var retry=new TradeSelectionHandoffTests.Fixture(next);retry.Accept();
        Assert.Equal(next.WorkflowId.Value,retry.State.CurrentView!.DailyFuturesEntry!.OpeningWorkflowId);
        Assert.False(retry.State.CurrentView.DailyFuturesEntry.Consumed);
    }
    [Fact]
    public async Task Partial_fill_consumes_and_retains_pending_until_terminal_and_stale_zero_fill_cannot_release_it()
    {
        var f=await Selected();var view=Terminal(f.State.CurrentView!);f.Restore(view);
        Assert.True((await Observation(view,true).ExecuteAsync(f.Context,f.State)).Success);
        Assert.True(f.State.CurrentView!.DailyFuturesEntry!.Consumed);Assert.NotNull(f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        Assert.True((await Observation(view,false,true,true).ExecuteAsync(f.Context,f.State)).Success);
        Assert.NotNull(f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        var filled=Observation(view,true,true);Assert.True((await filled.ExecuteAsync(f.Context,f.State)).Success);
        Assert.True(f.State.CurrentView.DailyFuturesEntry.Consumed);Assert.Null(f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        var revision=f.State.CurrentView.WorkflowRevision;Assert.True((await filled.ExecuteAsync(f.Context,f.State)).Success);Assert.Equal(revision,f.State.CurrentView.WorkflowRevision);
    }
    [Fact]
    public async Task Confirmed_zero_fill_cancel_rearms_but_unknown_orders_and_running_workflows_remain_protected()
    {
        var f=await Selected();var initial=f.State.CurrentView!;
        Assert.False((await Observation(initial,true).ExecuteAsync(f.Context,f.State)).Success);
        f.Restore(Terminal(initial));Assert.True((await Observation(initial,false).ExecuteAsync(f.Context,f.State)).Success);
        Assert.NotNull(f.State.CurrentView!.DailyFuturesEntry!.OpeningWorkflowId);
        Assert.True((await Observation(initial,false,true,true).ExecuteAsync(f.Context,f.State)).Success);
        Assert.False(f.State.CurrentView.DailyFuturesEntry.Consumed);Assert.Null(f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
    }
    [Fact]
    public async Task New_DC_keeps_the_prior_pending_owner_and_old_fill_does_not_consume_the_new_DC()
    {
        var f=await Selected();var old=f.State.CurrentView!;
        var next=S.View(mode:IntrinsicTimeModeType.TrendDirectionChanged) with {TriggerEventId=Guid.NewGuid()};
        next=next with { TriggerEvent=next.TriggerEvent with { FuturesItiSignal=next.TriggerEvent.FuturesItiSignal! with { IntrinsicTime=S.At.AddSeconds(2) } } };
        var advanced=DailyFuturesEntryRules.Advance(old.DailyFuturesEntry,next,false)!;
        Assert.Equal(old.WorkflowId.Value,advanced.OpeningWorkflowId);Assert.False(advanced.Consumed);
        f.Restore(Terminal(old) with {DailyFuturesEntry=advanced});
        Assert.True((await Observation(old,true,true).ExecuteAsync(f.Context,f.State)).Success);
        Assert.False(f.State.CurrentView!.DailyFuturesEntry!.Consumed);Assert.Null(f.State.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
    }
    [Theory]
    [InlineData(WorkflowEntryCommitPhase.Approved)]
    [InlineData(WorkflowEntryCommitPhase.OutcomeUnknown)]
    [InlineData(WorkflowEntryCommitPhase.Committed)]
    public async Task Financial_commit_or_unknown_outcome_cannot_be_rearmed_as_a_pre_order_failure(WorkflowEntryCommitPhase phase)
    {
        var f=await Selected();var view=Terminal(f.State.CurrentView!) with { EntryCommit=new(null!,phase,S.At,"test") };
        Assert.Same(view,DailyFuturesEntryRules.ReleasePreOrderFailure(view));
    }

    [Fact]
    public async Task Confirmed_no_orders_rearms_but_unresolved_reservation_does_not()
    {
        var f=await Selected();var view=Terminal(f.State.CurrentView!);
        var noOrders=view with {EntryCommit=new(null!,WorkflowEntryCommitPhase.Committed,S.At,"receipt"),
            PortfolioRiskDecision=new(){Status=Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.PortfolioRiskDecisionStatus.NoTradeOrders}};
        Assert.Null(DailyFuturesEntryRules.ReleasePreOrderFailure(noOrders).DailyFuturesEntry!.OpeningWorkflowId);
        var pending=view with {CompositionHandoff=new(){Status=CompositionHandoffStatus.ReservationPending}};
        Assert.Same(pending,DailyFuturesEntryRules.ReleasePreOrderFailure(pending));
    }
    [Fact]
    public void Historical_consumption_is_not_blindly_reset_by_a_new_DC()
    {
        var old=S.Arm with {Consumed=true};
        Assert.Same(old,DailyFuturesEntryRules.Advance(old,S.View(mode:IntrinsicTimeModeType.TrendDirectionChanged),false));
    }

    [Fact]
    public async Task Execution_notifications_preserve_identity_and_failed_or_wrong_acknowledgements_are_retried()
    {
        var view=S.View();var owner=view.WorkflowId;
        view=view with {DailyFuturesEntry=S.Arm with {LifecycleVersion=1,OpeningWorkflowId=owner.Value,OpeningDcTriggerId=S.Arm.DcTriggerId}};
        var accepted=new Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand {WorkflowView=view,EntityId=new(view.EntityId,owner,view.WorkflowRevision)};
        var evidence=MarketDecisionEvidence.Capture(accepted,S.At);
        var execution=new OrderExecutionDefinition {TradeOrderId=new(101,701,9001),ExecutionAttemptId=Guid.NewGuid(),Status=OrderExecutionStatus.PartiallyFilled,
            PositionType=TradeOrderPositionType.Opening,Order=new(){StrategyWorkflowId=owner.Value,DecisionEvidence=evidence},
            Components=[new(){StrategyKind=TradeStrategyKind.FuturesOutright}],Fills=[new(){SignedQuantity=1,Price=103}]};
        var actors=Substitute.For<IActorService>();var observed=new List<SettleDailyFuturesEntryCommand>();var mode=0;
        actors.RequestAsync<SettleDailyFuturesEntryCommand,IntrinsicTimeStrategyWorkflowEntityId>(Arg.Any<SettleDailyFuturesEntryCommand>(),Arg.Any<CancellationToken>())
            .Returns(call=> {var c=call.Arg<SettleDailyFuturesEntryCommand>();observed.Add(c);return ValueTask.FromResult<ServiceResult<Guid>>(mode==0?new ServiceFailed<Guid>(1,"Unavailable"):new ServiceOk<Guid>(mode==1?Guid.NewGuid():c.CommandId));});
        Task Send()=>TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.DailyFuturesEntrySettlement.NotifyAsync(actors,execution);
        await Assert.ThrowsAsync<InvalidOperationException>(Send);mode=1;await Assert.ThrowsAsync<InvalidOperationException>(Send);mode=2;await Send();
        Assert.Single(observed.Select(c=>c.CommandId).Distinct());Assert.All(observed,c=>{Assert.True(c.HasFills);Assert.False(c.Terminal);Assert.Equal(owner,c.OpeningWorkflowId);Assert.Equal(S.Arm.DcTriggerId,c.DcTriggerId);});
        var expiry=new Shared.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffDefinition {Id=execution.Id,
            Phase=Shared.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffPhase.Expired,
            Order=execution.Order with {Id=execution.TradeOrderId,PositionType=TradeOrderPositionType.Opening,Components=execution.Components},
            FundEvidence=new(){Status="Cancelled"}};
        observed.Clear();
        await TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.DailyFuturesEntrySettlement.NotifyExpiredAsync(actors,expiry);
        Assert.Empty(observed);
        expiry=expiry with {FinancialReceipt=new()};
        await TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.DailyFuturesEntrySettlement.NotifyExpiredAsync(actors,expiry);
        Assert.True(Assert.Single(observed).ConfirmedZeroFillCancellation);
    }

    [Fact]
    public async Task PostgreSQL_historical_repair_requires_the_original_selected_pre_order_failure_and_is_idempotent()
    {
        await using var db=new ResidentPilotDatabase();await db.InitializeAsync();await db.InitializeTradeAsync();
        db.States.CreateState<IntrinsicTimeStrategyWorkflowCommandState>().Returns(_=>new IntrinsicTimeStrategyWorkflowCommandState());
        var f=await Selected();f.Context.DbFactory.Returns(db.Databases);f.Context.Container.Returns(db.Container);
        var original=Terminal(f.State.CurrentView!);
        original=original with { DailyFuturesEntry=original.DailyFuturesEntry! with {LifecycleVersion=0,Consumed=true,OpeningWorkflowId=null,OpeningDcTriggerId=null} };
        f.Restore(original);
        var command=new SettleDailyFuturesEntryCommand {CommandId=Guid.NewGuid(),SourceEventId=Guid.NewGuid(),EntityId=original.EntityId,
            OpeningWorkflowId=original.WorkflowId,DcTriggerId=original.DailyFuturesEntry!.DcTriggerId,VerifyHistoricalPreOrderFailure=true,
            Subject=new(ActorType.Command,SettleDailyFuturesEntryCommand.Actor,SettleDailyFuturesEntryCommand.Verb,original.EntityId.Format())};
        var projector=Substitute.For<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>();
        IntrinsicTimeStrategyWorkflowStateRepository Repo()=>new(db.States,db.Events,Substitute.For<IActorService>(),projector,
            NullLogger<IntrinsicTimeStrategyWorkflowStateRepository>.Instance,db.Databases,db.Transactions);
        var seed=command with {CommandId=Guid.NewGuid(),VerifyHistoricalPreOrderFailure=false};
        f.State.Apply(new WorkflowStrategyStateUpdatedEvent {Id=Guid.NewGuid(),CommandId=seed.CommandId,EntityId=original.EntityId,WorkflowId=original.WorkflowId,
            WorkflowRevision=original.WorkflowRevision,State=original,ReceivedOn=f.Clock.Now,UpdatedAtUtc=f.Clock.Now,
            Subject=new(ActorType.Event,WorkflowStrategyStateUpdatedEvent.Actor,WorkflowStrategyStateUpdatedEvent.Verb,original.EntityId.Format())},true);
        await Repo().SaveStateAsync(f.Context,f.State,seed);
        var state=await Repo().LoadStateAsync(command);
        Assert.True((await command.ExecuteAsync(f.Context,state)).Success);
        Assert.False(state.CurrentView!.DailyFuturesEntry!.Consumed);Assert.Null(state.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        await Repo().SaveStateAsync(f.Context,state,command);
        var restored=await Repo().LoadStateAsync(command);Assert.False(restored.CurrentView!.DailyFuturesEntry!.Consumed);
        var count=await db.EventCountAsync(command.StreamId);
        Assert.True((await command.ExecuteAsync(f.Context,restored)).Success);
        await Repo().SaveStateAsync(f.Context,restored,command);Assert.Equal(count,await db.EventCountAsync(command.StreamId));
    }

    [Fact]
    public async Task PostgreSQL_pending_rearm_partial_fill_and_consumption_survive_repository_restart()
    {
        await using var db=new ResidentPilotDatabase();await db.InitializeAsync();await db.InitializeTradeAsync();
        db.States.CreateState<IntrinsicTimeStrategyWorkflowCommandState>().Returns(_=>new IntrinsicTimeStrategyWorkflowCommandState());
        var f=await Selected();f.Context.DbFactory.Returns(db.Databases);f.Context.Container.Returns(db.Container);
        var projector=Substitute.For<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>();
        IntrinsicTimeStrategyWorkflowStateRepository Repo()=>new(db.States,db.Events,Substitute.For<IActorService>(),projector,
            NullLogger<IntrinsicTimeStrategyWorkflowStateRepository>.Instance,db.Databases,db.Transactions);
        var pending=Terminal(f.State.CurrentView!);f.Restore(pending);var seed=Observation(pending,false);
        f.State.Apply(new WorkflowStrategyStateUpdatedEvent { Id=Guid.NewGuid(),CommandId=seed.CommandId,EntityId=pending.EntityId,WorkflowId=pending.WorkflowId,
            WorkflowRevision=pending.WorkflowRevision,State=pending,ReceivedOn=f.Clock.Now,UpdatedAtUtc=f.Clock.Now,
            Subject=new(ActorType.Event,WorkflowStrategyStateUpdatedEvent.Actor,WorkflowStrategyStateUpdatedEvent.Verb,pending.EntityId.Format()) },true);
        await Repo().SaveStateAsync(f.Context,f.State,seed);
        var loaded=await Repo().LoadStateAsync(seed);Assert.NotNull(loaded.CurrentView!.DailyFuturesEntry!.OpeningWorkflowId);
        var partial=Observation(pending,true);Assert.True((await partial.ExecuteAsync(f.Context,loaded)).Success);await Repo().SaveStateAsync(f.Context,loaded,partial);
        loaded=await Repo().LoadStateAsync(partial);Assert.True(loaded.CurrentView!.DailyFuturesEntry!.Consumed);Assert.NotNull(loaded.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        var done=Observation(pending,true,true);Assert.True((await done.ExecuteAsync(f.Context,loaded)).Success);await Repo().SaveStateAsync(f.Context,loaded,done);
        loaded=await Repo().LoadStateAsync(done);Assert.True(loaded.CurrentView!.DailyFuturesEntry!.Consumed);Assert.Null(loaded.CurrentView.DailyFuturesEntry.OpeningWorkflowId);
        var count=await db.EventCountAsync(done.StreamId);Assert.True((await done.ExecuteAsync(f.Context,loaded)).Success);
        await Repo().SaveStateAsync(f.Context,loaded,done);Assert.Equal(count,await db.EventCountAsync(done.StreamId));
    }
}
