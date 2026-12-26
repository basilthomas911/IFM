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
        var workflow=new WorkflowStrategyStateUpdatedEvent { WorkflowId=new(Guid.NewGuid()),WorkflowRevision=6,State=new() { WorkflowRevision=6,
            ExecutionGrantId=grant.GrantId,OpeningExecutionRoute=new() { AccountAlias="Replay" },
            RiskManagement=new() { SourceEventId=Guid.NewGuid() },DailyFuturesEntry=new() { EsDaily=new() {
                SessionId=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","test"),Decision=new() { Id=Guid.NewGuid() } } } } };
        workflow=workflow with { State=workflow.State with { WorkflowId=workflow.WorkflowId } };
        var entry=workflow.State.DailyFuturesEntry!.EsDaily!;
        var calculation=new ExecuteRiskManagementPipelineCommand { EntityId=new(default,workflow.WorkflowId,7,1),InputWorkflowRevision=7,EsDailyStopEvidence=entry };
        var proposal=new EsDailyExecutionProposal { IntentId=Guid.NewGuid(),DecisionId=entry.Decision.Id,
            Contract=entry.SessionId.Contract,RiskCalculationInput=MessagePackSerializer.Serialize(calculation) };
        proposal=proposal with { PayloadHash=EsDailyExecutionPayloadHash.Compute(proposal) };
        var hold=new EsDailyExecutionHold(proposal.IntentId,"consumption",change=="foreign-hold-hash"?new('b',64):proposal.PayloadHash,
            401,1,false,1,EsDailySubmissionDisposition.Unresolved,entry.Decision.Id);
        // Reserved source intent is inside Hold/Proposal; the optional top-level IntentId is deliberately empty.
        var facts=new[] {
            new EsDailyTradeExecutionChangedEvent { Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),AggregateId=stream,Revision=100000,Grant=grant,OwnerGeneration=grant.OwnerGeneration,Transition=EsDailyExecutionTransition.Armed },
            new EsDailyTradeExecutionChangedEvent { Id=Guid.NewGuid(),AggregateId=stream,Revision=100001,CommandId=workflow.State.RiskManagement.SourceEventId,
                OwnerGeneration=grant.OwnerGeneration,Transition=EsDailyExecutionTransition.Reserved,Hold=hold,Proposal=proposal },
            new EsDailyTradeExecutionChangedEvent { Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),AggregateId=stream,Revision=100002,OwnerGeneration=grant.OwnerGeneration,
                Transition=EsDailyExecutionTransition.Accepted,IntentId=change=="foreign-intent"?Guid.NewGuid():proposal.IntentId,BrokerOrderId="ESD/101/701/401/1" }
        };
        var rows=facts.Select((x,i)=>new EventStreamReadModel { EventVersion=100+i,StreamVersion=x.Revision,
            EventTypeName=typeof(EsDailyTradeExecutionChangedEvent).AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(x) }).ToArray();
        events.FindAggregateEventsAsync(stream,workflow.State.RiskManagement.SourceEventId,Arg.Any<CancellationToken>()).Returns(new[] { rows[1] });
        events.GetCommittedStreamVersionAsync(stream,Arg.Any<CancellationToken>()).Returns(100002L);
        var checkpoint=new EsDailyTradeExecutionCheckpointEvent { AggregateId=stream,SourceRevision=100000,
            OwnerGeneration=grant.OwnerGeneration,Grant=grant,BrokerOwnerEpoch=1,Armed=true };
        var checkpointRow=new EventStreamReadModel { EventVersion=99,StreamVersion=1,
            EventTypeName=typeof(EsDailyTradeExecutionCheckpointEvent).AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(checkpoint) };
        events.ReadAggregateCheckpointWindowAsync(stream,stream+".Snapshot",Arg.Any<CancellationToken>(),Arg.Any<long>(),Arg.Any<long>(),Arg.Any<long>())
            .Returns(call=> {
                var through=call.ArgAt<long>(3);var after=call.ArgAt<long>(5);
                return Task.FromResult(after<0
                    ? new AggregateCheckpointWindow(100000,[new(100000,AggregateCheckpointRowKind.IndexedCheckpoint,100000,checkpointRow)])
                    : new AggregateCheckpointWindow(through,rows.Where(x=>x.StreamVersion>after && x.StreamVersion<=through)
                        .Select(x=>new AggregateCheckpointRow(through,AggregateCheckpointRowKind.SourceEvent,0,x)).ToArray()));
            });
        var issued=new EsDailyStandingGrantIssuedEvent { Grant=change is "decimal-scale" or "grant-amount" ? grant with { Envelope=grant.Envelope with { MarginFunding=change=="grant-amount"?25001m:25000m } } : grant };
        events.GetEventLogByEventIdAsync(42,Arg.Any<CancellationToken>()).Returns(new EventLogReadModel(11,nameof(EsDailyStandingGrantIssuedEvent),
            typeof(EsDailyStandingGrantIssuedEvent).AssemblyQualifiedName!,42,EventLogMessagePackCodec.Shared.Serialize(issued),Guid.NewGuid(),"2026-11-04T14:25:00Z",1));
        var verifier=new EsDailySubscriptionOwnershipVerifier(databases);
        if(change is "valid" or "decimal-scale")
        {
            Assert.True(await verifier.VerifyAsync(workflow,default));
            // A replacement route has no live receipt cache and must authenticate originals without submitting again.
            var replacement=new EsDailyPaperRoute(grant,null!,[],entry.SessionId,default!,0,TimeProvider.System,sources:events);
            await replacement.RecoverReceiptAsync(workflow.State,workflow.State.RiskManagement.SourceEventId,default);
            Assert.Equal("Accepted",replacement.Verify(workflow.State,workflow.State.RiskManagement.SourceEventId));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>Task.FromResult(replacement.Verify(workflow.State,Guid.NewGuid())));
        }
        else if(change=="foreign-intent")Assert.Contains("SUBMISSION_OUTCOME_MISMATCH",(await Assert.ThrowsAsync<InvalidDataException>(()=>verifier.VerifyAsync(workflow,default))).Message);
        else Assert.Contains("ORIGINAL_ACCEPTANCE_MISMATCH",(await Assert.ThrowsAsync<InvalidDataException>(()=>verifier.VerifyAsync(workflow,default))).Message);
    }
}
