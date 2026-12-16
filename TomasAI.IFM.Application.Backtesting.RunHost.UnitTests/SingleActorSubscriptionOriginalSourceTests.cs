using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class SingleActorSubscriptionOriginalSourceTests
{
    [Theory]
    [InlineData("valid")][InlineData("decimal-scale")][InlineData("grant-amount")][InlineData("foreign-intent")][InlineData("foreign-hold-hash")]
    public async Task Original_reservation_uses_its_hold_identity_to_authenticate_acceptance(string change)
    {
        var databases=Substitute.For<IDbContextFactory>();var events=Substitute.For<IEventSourceActorDbContext>();
        databases.ActorEventSourceDb.Returns(events);
        var lane="Emulator/Replay/ES/Daily";var stream=EsDailyTradeExecutionCommandState.SourceStream(lane);
        var grant=new EsDailyExecutionGrant { GrantId=Guid.NewGuid(),CommittedEventId=42,OwnerGeneration=Guid.NewGuid(),
            AccountAlias="Replay",Lane=lane,PortfolioId=101,FundId=701,Envelope=new() { MarginFunding=25000.0m } };
        var workflow=new WorkflowStrategyStateUpdatedEvent { WorkflowId=new(Guid.NewGuid()),State=new() {
            ExecutionGrantId=grant.GrantId,OpeningExecutionRoute=new() { AccountAlias="Replay" },
            RiskManagement=new() { SourceEventId=Guid.NewGuid() },DailyFuturesEntry=new() { EsDaily=new() {
                SessionId=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","test"),Decision=new() { Id=Guid.NewGuid() } } } } };
        var entry=workflow.State.DailyFuturesEntry!.EsDaily!;
        var calculation=new ExecuteRiskManagementPipelineCommand { EntityId=new(default,workflow.WorkflowId,6,1),EsDailyStopEvidence=entry };
        var proposal=new EsDailyExecutionProposal { IntentId=Guid.NewGuid(),DecisionId=entry.Decision.Id,
            Contract=entry.SessionId.Contract,RiskCalculationInput=MessagePackSerializer.Serialize(calculation) };
        proposal=proposal with { PayloadHash=EsDailyExecutionPayloadHash.Compute(proposal) };
        var hold=new EsDailyExecutionHold(proposal.IntentId,"consumption",change=="foreign-hold-hash"?new('b',64):proposal.PayloadHash,
            401,1,false,1,EsDailySubmissionDisposition.Unresolved,entry.Decision.Id);
        // Reserved source intent is inside Hold/Proposal; the optional top-level IntentId is deliberately empty.
        var facts=new[] {
            new EsDailyTradeExecutionChangedEvent { AggregateId=stream,Revision=1,Grant=grant,Transition=EsDailyExecutionTransition.Armed },
            new EsDailyTradeExecutionChangedEvent { AggregateId=stream,Revision=2,CommandId=workflow.State.RiskManagement.SourceEventId,
                OwnerGeneration=grant.OwnerGeneration,Transition=EsDailyExecutionTransition.Reserved,Hold=hold,Proposal=proposal },
            new EsDailyTradeExecutionChangedEvent { AggregateId=stream,Revision=3,OwnerGeneration=grant.OwnerGeneration,
                Transition=EsDailyExecutionTransition.Accepted,IntentId=change=="foreign-intent"?Guid.NewGuid():proposal.IntentId,BrokerOrderId="ESD/101/701/401/1" }
        };
        var rows=facts.Select((x,i)=>new EventStreamReadModel { EventVersion=100+i,StreamVersion=i+1,
            EventTypeName=typeof(EsDailyTradeExecutionChangedEvent).AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(x) }).ToArray();
        events.GetEventStreamIdFromDbAsync(stream).Returns(new EventStreamIdReadModel(10,stream));
        events.MapReduceActorEventStreamFromCreationAsync<EsDailyTradeExecutionCommandState>(10,Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(),Arg.Any<CancellationToken>())
            .Returns(call=> { call.Arg<Action<IEnumerable<EventStreamReadModel>>>()(rows);return ValueTask.CompletedTask; });
        var issued=new EsDailyStandingGrantIssuedEvent { Grant=change is "decimal-scale" or "grant-amount" ? grant with { Envelope=grant.Envelope with { MarginFunding=change=="grant-amount"?25001m:25000m } } : grant };
        events.GetEventLogByEventIdAsync(42,Arg.Any<CancellationToken>()).Returns(new EventLogReadModel(11,nameof(EsDailyStandingGrantIssuedEvent),
            typeof(EsDailyStandingGrantIssuedEvent).AssemblyQualifiedName!,42,EventLogMessagePackCodec.Shared.Serialize(issued),Guid.NewGuid(),"2026-11-04T14:25:00Z",1));
        var verifier=new EsDailySubscriptionOwnershipVerifier(databases);
        if(change is "valid" or "decimal-scale")Assert.True(await verifier.VerifyAsync(workflow,default));
        else if(change=="foreign-intent")Assert.Contains("ACCEPTANCE_NOT_COMMITTED",(await Assert.ThrowsAsync<InvalidOperationException>(()=>verifier.VerifyAsync(workflow,default))).Message);
        else Assert.Contains("ORIGINAL_ACCEPTANCE_MISMATCH",(await Assert.ThrowsAsync<InvalidDataException>(()=>verifier.VerifyAsync(workflow,default))).Message);
    }
}
