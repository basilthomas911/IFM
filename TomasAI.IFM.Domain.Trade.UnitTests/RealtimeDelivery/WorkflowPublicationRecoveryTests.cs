using MessagePack;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class WorkflowPublicationRecoveryTests
{
    static void BindFinancialSend(WorkflowDispatchDeliveryFixture fixture) =>
        fixture.Context.SendAsync<CompleteRiskManagementCommand,IntrinsicTimeStrategyWorkflowEntityId>(
            Arg.Any<CompleteRiskManagementCommand>(),Arg.Any<IntrinsicTimeStrategyWorkflowEntityId>()).Returns(call=> {
                var command=call.Arg<CompleteRiskManagementCommand>();fixture.Commands.Add(command);return fixture.Send(command);
            });
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Single_actor_receipt_survives_failed_delivery_and_restart_without_repeating_submission(bool alreadyAccepted)
    {
        var root=Root();
        var view=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true).State with {
            CurrentStage=StrategyWorkflowStage.RiskManagement,ExecutionGrantId=Guid.NewGuid(),
            FinancialHandoff=null,CompositionHandoff=null,PortfolioRiskDecision=null,EntryCommit=null };
        Assert.False(view.RequiresFinancialRecovery); // Classification must inspect the actual financial result.
        var receipt=Guid.NewGuid();
        var command=new CompleteRiskManagementCommand { CommandId=Guid.NewGuid(),EntityId=view.EntityId,
            WorkflowId=view.WorkflowId,InputWorkflowRevision=view.WorkflowRevision,SourceEventId=receipt,SubmissionReceipt=receipt,
            Subject=new(ActorType.Command,CompleteRiskManagementCommand.Actor,CompleteRiskManagementCommand.Verb,view.EntityId.Format()) };
        try
        {
            using(var journal=new WorkflowPublicationJournal(root))
            {
                await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal);
                BindFinancialSend(fixture);
                var route=Substitute.For<IEsDailySubmissionRoute>();
                route.RecoverReceiptAsync(Arg.Any<IntrinsicTimeStrategyWorkflowView>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
                fixture.Context.Options.Returns(new IntrinsicTimeStrategyWorkflowOptions { SubmissionRoute=route });
                fixture.Send=_=>ValueTask.FromException(new IOException("Delivery or reply lost after broker acceptance"));
                await Assert.ThrowsAsync<IOException>(()=>WorkflowPublicationDelivery.PublishAsync(fixture.Context,view,command).AsTask());
                Assert.Equal(receipt,Assert.IsType<CompleteRiskManagementCommand>(Assert.Single(journal.Pending()).Command).SubmissionReceipt);
                var state=new IntrinsicTimeStrategyWorkflowCommandState();
                var source=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true) with {
                    EntityId=view.EntityId,WorkflowId=view.WorkflowId,WorkflowRevision=view.WorkflowRevision,State=view };
                Assert.True(state.Apply(source,addEvent:false));
                var context=Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();
                context.WorkflowPublications.Returns(journal);context.TimeProvider.Returns(fixture.Time);
                fixture.Time.At=view.UpdatedAtUtc.AddDays(1);
                foreach(var reason in new[] { "WorkflowDecisionDeadline","WorkflowDecisionInterrupted","WorkflowDecisionOverloaded" })
                {
                    var stop=new RedispatchCurrentStrategyPipelineCommand { CommandId=Guid.NewGuid(),EntityId=view.EntityId,
                        WorkflowId=view.WorkflowId,ExpectedWorkflowRevision=view.WorkflowRevision,ExpectedStage=view.CurrentStage,RequestedBy=reason };
                    Assert.True(stop.Execute(context,state).Success);
                    Assert.Empty(state.Events);Assert.Equal(WorkflowStrategyMachineStatus.Started,state.CurrentView!.Status);
                }
            }
            using(var journal=new WorkflowPublicationJournal(root))
            {
                var owner=Substitute.For<IWorkflowPublicationOwner>();
                owner.ReconcileAsync(Arg.Any<WorkflowPublication>(),Arg.Any<IIntrinsicTimeStrategyWorkflowRealtimeContext>(),Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult<WorkflowPublicationDisposition?>(alreadyAccepted ? WorkflowPublicationDisposition.Accepted : null));
                await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal,publicationOwner:alreadyAccepted ? owner : null);
                BindFinancialSend(fixture);
                var route=Substitute.For<IEsDailySubmissionRoute>();
                route.RecoverReceiptAsync(Arg.Any<IntrinsicTimeStrategyWorkflowView>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
                fixture.Context.Options.Returns(new IntrinsicTimeStrategyWorkflowOptions { SubmissionRoute=route });
                fixture.Time.At=view.UpdatedAtUtc.AddDays(1);
                fixture.Send=sent=> {
                    Assert.Equal(MessagePackSerializer.Serialize(command),MessagePackSerializer.Serialize(Assert.IsType<CompleteRiskManagementCommand>(sent)));
                    return ValueTask.CompletedTask;
                };
                await WorkflowPublicationDelivery.RecoverPendingAsync(fixture.Context);
                Assert.Empty(journal.Pending());
                Assert.Equal(alreadyAccepted ? 0 : 1,fixture.Commands.Count);
                await route.DidNotReceive().SubmitAsync(Arg.Any<IntrinsicTimeStrategyWorkflowView>());
                Assert.Equal(WorkflowPublicationDisposition.Accepted,journal.Find(WorkflowPublicationDelivery.Key(view))!.Disposition);
            }
        }
        finally { Directory.Delete(root,true); }
    }

    static string Root()=>Path.Combine(Path.GetTempPath(),"ifm-workflow-publication-"+Guid.NewGuid().ToString("N"));
    static FailRegimeDiscoveryCommand Command(IntrinsicTimeStrategyWorkflowView view)=>new()
    {CommandId=Guid.NewGuid(),EntityId=view.EntityId,WorkflowId=view.WorkflowId,InputWorkflowRevision=view.WorkflowRevision,
        FailedAtUtc=view.UpdatedAtUtc,Subject=new(ActorType.Command,FailRegimeDiscoveryCommand.Actor,FailRegimeDiscoveryCommand.Verb,view.EntityId.Format())};

    [Fact]
    public async Task Lost_pure_decision_reply_is_not_retained_or_replayed()
    {
        var source=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true);
        var command=Command(source.State);
        using var journal=new WorkflowPublicationJournal();
        await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal);
        fixture.Send=_=>throw new IOException("Reply lost");
        await Assert.ThrowsAsync<IOException>(()=>WorkflowPublicationDelivery.PublishAsync(fixture.Context,source,command).AsTask());
        Assert.Empty(journal.Pending());
        Assert.False(await WorkflowPublicationDelivery.RecoverAsync(fixture.Context,source.State));
    }

    [Fact]
    public async Task Historical_pure_decision_outputs_are_expired_without_delivery()
    {
        var source=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true);
        using var journal=new WorkflowPublicationJournal();
        var key=WorkflowPublicationDelivery.Key(source.State);
        journal.Prepare(key,WorkflowPublicationDelivery.Digest(source.State),source.State,Guid.Empty,Command(source.State));
        await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal);
        fixture.Send=_=>throw new InvalidOperationException("Old intent must not be sent");
        await WorkflowPublicationDelivery.RecoverPendingAsync(fixture.Context);
        Assert.Empty(journal.Pending());
        Assert.Equal(WorkflowPublicationDisposition.Expired,journal.Find(key)!.Disposition);
    }

    [Fact]
    public void Restart_restores_exact_output_origin_and_frozen_request_without_invoking_factory()
    {
        var root=Root();var source=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true);var command=Command(source.State);
        var origin=MessageOrigins.ForPublication(command,TimeProvider.System,"workflow-test",Guid.NewGuid(),Guid.NewGuid(),source.Id);
        var key=WorkflowPublicationDelivery.Key(source.State);byte[] expected;
        using(var journal=new WorkflowPublicationJournal(root))
        {
            journal.Prepare(key,WorkflowPublicationDelivery.Digest(source.State),source.State,Guid.NewGuid(),command);
            expected=MessagePackSerializer.Serialize(command);
            var captured=journal.FreezeInput(key,"A".PadLeft(64,'A'),()=>command);
            Assert.Equal(origin,MessageOrigins.Get(captured));
        }
        using(var journal=new WorkflowPublicationJournal(root))
        {
            var restored=Assert.Single(journal.Pending());Assert.NotSame(command,restored.Command);
            Assert.Equal(expected,MessagePackSerializer.Serialize((FailRegimeDiscoveryCommand)restored.Command));Assert.Equal(origin,MessageOrigins.Get(restored.Command));
            var input=journal.FreezeInput<FailRegimeDiscoveryCommand>(key,"A".PadLeft(64,'A'),()=>throw new InvalidOperationException("Must not recalculate"));
            Assert.Equal(expected,MessagePackSerializer.Serialize(input));Assert.Equal(origin,MessageOrigins.Get(input));
        }
        Directory.Delete(root,true);
    }

    [Fact]
    public async Task One_unavailable_owner_does_not_prevent_another_entity_from_recovering()
    {
        var view=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true).State with { FinancialHandoff = new() };
        using var journal=new WorkflowPublicationJournal();var first=Command(view);var second=Command(view);
        journal.Prepare(Guid.NewGuid(),WorkflowPublicationDelivery.Digest(view),view,Guid.Empty,first);
        journal.Prepare(Guid.NewGuid(),WorkflowPublicationDelivery.Digest(view),view,Guid.Empty,second);
        await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal);
        fixture.Send=c=>c.CommandId==first.CommandId?ValueTask.FromException(new IOException("First owner unavailable")):ValueTask.CompletedTask;
        await Assert.ThrowsAsync<AggregateException>(()=>WorkflowPublicationDelivery.RecoverPendingAsync(fixture.Context).AsTask());
        Assert.Equal(first.CommandId,Assert.Single(journal.Pending()).Command.CommandId);
        Assert.Equal(2,fixture.Commands.Count);
    }

    [Fact]
    public async Task Lost_reply_is_settled_from_authoritative_exact_receipt_without_resending()
    {
        var view=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true).State with { FinancialHandoff = new() };
        using var journal=new WorkflowPublicationJournal();var owner=Substitute.For<IWorkflowPublicationOwner>();
        owner.ReconcileAsync(Arg.Any<WorkflowPublication>(),Arg.Any<IIntrinsicTimeStrategyWorkflowRealtimeContext>(),Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<WorkflowPublicationDisposition?>(null));
        await using var fixture=new WorkflowDispatchDeliveryFixture(publications:journal,publicationOwner:owner);
        fixture.Send=_=>ValueTask.FromException(new IOException("Accepted, reply lost"));
        await Assert.ThrowsAsync<IOException>(()=>WorkflowPublicationDelivery.PublishAsync(fixture.Context,view,Command(view)).AsTask());
        owner.ReconcileAsync(Arg.Any<WorkflowPublication>(),Arg.Any<IIntrinsicTimeStrategyWorkflowRealtimeContext>(),Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<WorkflowPublicationDisposition?>(WorkflowPublicationDisposition.Accepted));
        await WorkflowPublicationDelivery.RecoverPendingAsync(fixture.Context);Assert.Empty(journal.Pending());Assert.Single(fixture.Commands);
    }

    [Fact]
    public void Corrupt_pending_frame_blocks_restart_and_preserves_the_evidence()
    {
        var root=Root();var view=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true).State with { FinancialHandoff = new() };
        using(var journal=new WorkflowPublicationJournal(root))journal.Prepare(Guid.NewGuid(),WorkflowPublicationDelivery.Digest(view),view,Guid.Empty,Command(view));
        var file=Assert.Single(Directory.GetFiles(Path.Combine(root,"pending"),"*.wop"));
        var bytes=File.ReadAllBytes(file);bytes[^1]^=1;File.WriteAllBytes(file,bytes);
        Assert.Throws<InvalidDataException>(()=>new WorkflowPublicationJournal(root));Assert.True(File.Exists(file));Directory.Delete(root,true);
    }
}
