using NSubstitute;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayEsDailyRequiredProjectionTests
{
    [Fact]
    public void Actual_registered_descriptor_contracts_match_both_required_source_owners()
    {
        var context = Substitute.For<IEsDailyStrategySessionCommandContext>();
        context.DbEventSource.Returns(Substitute.For<IEventSourceActorDbContext>());
        context.DurableReplayQueue.Returns(Substitute.For<IDurableReplayQueue>());
        context.Logger.Returns(Substitute.For<ILogger<EsDailyStrategySessionCommandActor>>());
        var projector = new EsDailySessionEventProjector(context);
        var contracts = ((ISupervisorProjectionContractSource)projector).CaptureProjectionContracts();
        IEvent[] sources = [new EsDailySessionStateSnapshottedEvent(), new EsDailyFramesObservedEvent()];
        foreach (var source in sources)
        {
            var required = ((IRequireDurableProjection)source).RequiredProjection;
            var actual = Assert.Single(contracts, contract => contract.SourceEventType == source.GetType());
            Assert.Equal(required.ActorName, actual.ActorName);
            Assert.Equal(required.ProjectorName, actual.ProjectorName);
            Assert.True(actual.UseDurableReplay);
            Assert.Equal(EventProjectionIdempotencyStrategy.NaturalKeyMutation, actual.IdempotencyStrategy);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task Empty_decisions_and_flat_frames_are_required_sources_not_implicit_success(bool frames, bool terminal)
    {
        IEvent source = frames ? new EsDailyFramesObservedEvent() : new EsDailySessionStateSnapshottedEvent();
        var requirement = Assert.IsAssignableFrom<IRequireDurableProjection>(source).RequiredProjection;
        var codec = new EventLogMessagePackCodec(compressed: true);
        var row = new RequiredProjectionAuditRow(new EventLogReadModel(17, source.EventName,
            EventWriteIdentityRegistry.Default.GetIdentity(source.GetType()).EventTypeName, 1,
            codec.Serialize(source), source.CommandId, "2026-11-04T14:33:00Z", 1),
            1, terminal ? requirement.ActorName : null, terminal ? requirement.ProjectorName : null,
            terminal ? "Completed" : null, terminal ? "Completed" : null,
            terminal ? 17 : null, terminal ? 1 : null, terminal ? source.EventName : null,
            terminal ? 4 : null, null, null, 0);
        var plan = new SupervisorProjectionContractPlan([
            new(requirement.ActorName, requirement.ProjectorName, source.GetType(), true,
                EventProjectionIdempotencyStrategy.NaturalKeyMutation, false)], []);
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(new[] { row });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => plan).CaptureAsync(default);
        Assert.Equal(1, result.Summary.RequiredSources);
        Assert.Equal(terminal, result.Summary.Reconciled);
        if (!terminal) Assert.Contains("MissingDisposition", Assert.Single(result.Dispositions).Problems);
    }
}
