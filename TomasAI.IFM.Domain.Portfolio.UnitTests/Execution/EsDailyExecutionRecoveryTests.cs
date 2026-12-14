using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;
using Fixture = TomasAI.IFM.Domain.Portfolio.UnitTests.Execution.EsDailyExecutionStateTests.Fixture;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyExecutionRecoveryTests
{
    static string Stream => EsDailyTradeExecutionCommandState.SourceStream(Fixture.Lane);

    [Fact]
    public void APreparedGrantIsCheckpointableBeforeTheFirstFenceButCannotArmFromAClaimedEpoch()
    {
        var fixture = new Fixture();
        var state = new EsDailyTradeExecutionCommandState();
        var prepare = new PrepareEsDailyExecutionGrantCommand { CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane),
            OwnerGeneration = fixture.Generation, Grant = fixture.Grant,
            Subject = new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command, PrepareEsDailyExecutionGrantCommand.Actor,
                PrepareEsDailyExecutionGrantCommand.Verb, Fixture.Lane) };
        Assert.True(prepare.Execute(state, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(state.Armed); Assert.Equal(0, state.BrokerOwnerEpoch);
        var checkpoint = state.CaptureCheckpoint(Stream, Fixture.Now);
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, checkpoint, [], 1);
        Assert.False(restored.Armed);
        var arm = new ArmEsDailyExecutionCommand { CommandId = Guid.NewGuid(), EntityId = prepare.EntityId,
            OwnerGeneration = fixture.Generation, Grant = fixture.Grant, BrokerOwnerEpoch = 1, RecoveryCommitRevision = 1,
            Subject = prepare.Subject with { Verb = ArmEsDailyExecutionCommand.Verb } };
        Assert.False(arm.Execute(restored, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(restored.Events);
    }

    [Fact]
    public void GrantReplacementRequiresCommittedRetirementAndRetainsOldTombstonesInHistory()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.True(fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Refused)
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(Stream, Fixture.Now);
        fixture.State.DetachChanges();
        var next = fixture.Grant with { GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid(), GrantRevision = 3, CommittedEventId = 3 };
        var prepare = new PrepareEsDailyExecutionGrantCommand { CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane),
            OwnerGeneration = next.OwnerGeneration, Grant = next,
            Subject = new(TomasAI.IFM.Shared.EventModelActor.ActorType.Command, PrepareEsDailyExecutionGrantCommand.Actor,
                PrepareEsDailyExecutionGrantCommand.Verb, Fixture.Lane) };
        Assert.False(prepare.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Single(fixture.State.Consumed);
        var retired = new EsDailyStandingGrantRetiredEvent { Id = Guid.NewGuid(), EventId = 2, RetirementIntentId = Guid.NewGuid(),
            PortfolioId = fixture.Grant.PortfolioId, Grant = fixture.Grant, FinancialRevision = 2, BrokerOwnerEpoch = 2, BrokerCommitRevision = 2 };
        prepare = prepare with { Retirement = retired };
        Assert.True(prepare.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(fixture.State.Armed); Assert.Empty(fixture.State.Consumed); Assert.Null(fixture.State.Exposure);
        Assert.Single(checkpoint.Consumed); // Prior source facts/checkpoints remain intact.
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, checkpoint, fixture.State.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>(), fixture.State.Revision);
        Assert.Equal(next.GrantId, restored.Grant!.GrantId); Assert.False(restored.Armed);
    }

    [Fact]
    public void DisarmingPreventsAnOpeningButPreservesAValidatedClosingReservationAndItsReplay()
    {
        var fixture = new Fixture();
        var generation = Guid.NewGuid();
        var position = fixture.Exposure(2, []);
        position = position with { Evidence = position.Evidence! with { SignedPosition = 1, TradeId = 10,
            PositionGeneration = generation, Contract = fixture.Grant.ExactContract } };
        Assert.True(position.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var disarm = new DisarmEsDailyExecutionCommand { CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane),
            OwnerGeneration = fixture.Generation, Subject = position.Subject with { Verb = DisarmEsDailyExecutionCommand.Verb }, Reason = "protected close test" };
        Assert.True(disarm.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(Stream, Fixture.Now);
        fixture.State.DetachChanges();
        Assert.False(fixture.Opening(fixture.Proposal()).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var proposal = fixture.Proposal() with { SignedQuantity = -1, ExistingTradeId = 10,
            PositionGeneration = generation, SnapshotRevision = 2 };
        var close = new SubmitEsDailyClosingCommand { CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane),
            Subject = position.Subject with { Verb = SubmitEsDailyClosingCommand.Verb }, OwnerGeneration = fixture.Generation,
            Proposal = proposal, OrderId = 20, TradeId = 10 };
        Assert.True(close.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(fixture.State.Armed);
        Assert.True(Assert.Single(fixture.State.Holds.Values).IsClosing);
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, checkpoint,
            fixture.State.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>(), fixture.State.Revision);
        Assert.True(Assert.Single(restored.Holds.Values).IsClosing);
        Assert.False(restored.Armed);
    }

    [Fact]
    public void CheckpointRoundTripRetainsUnknownHoldAndConsumptionWithoutReplayingAnEffect()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.True(fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Unresolved)
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(Stream, Fixture.Now);
        var bytes = MessagePackSerializer.Serialize(checkpoint);
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, MessagePackSerializer.Deserialize<EsDailyTradeExecutionCheckpointEvent>(bytes), [], checkpoint.SourceRevision);
        Assert.False(restored.Armed);
        Assert.Equal(EsDailySubmissionDisposition.Unresolved, restored.Holds[proposal.IntentId].Disposition);
        Assert.Equal(proposal.PayloadHash, restored.Consumed[proposal.ConsumptionKey]);
        Assert.Empty(restored.Events);
        Assert.Equal(checkpoint.SourceRevision, restored.CommittedStreamVersion);
    }

    [Fact]
    public void RefusedConsumptionSurvivesCheckpointAndCannotBeSubmittedAgain()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.True(fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Refused)
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(Stream, Fixture.Now);
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, checkpoint, [], checkpoint.SourceRevision);
        Assert.Empty(restored.Holds);
        Assert.False(fixture.Opening(proposal).Execute(restored, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
    }

    [Fact]
    public void KeyedRecoveryRejectsGapsForeignOwnerAndIncompleteHead()
    {
        var fixture = new Fixture();
        var events = fixture.State.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>().ToArray();
        Assert.Throws<InvalidDataException>(() => new EsDailyTradeExecutionCommandState().RestoreCommitted(Stream, null, [events[1]], 2));
        Assert.Throws<InvalidDataException>(() => new EsDailyTradeExecutionCommandState().RestoreCommitted(Stream, null,
            [events[0] with { AggregateId = "foreign" }, events[1]], 2));
        Assert.Throws<InvalidDataException>(() => new EsDailyTradeExecutionCommandState().RestoreCommitted(Stream, null, events, 3));
        var restored = new EsDailyTradeExecutionCommandState();
        restored.RestoreCommitted(Stream, null, events, 2);
        Assert.Equal(2, restored.Revision);
        Assert.Empty(restored.Events);
    }

    [Fact]
    public void CheckpointRequiresMatchingGrantAndCompleteHoldConsumption()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(Stream, Fixture.Now);
        Assert.Throws<InvalidDataException>(() => new EsDailyTradeExecutionCommandState().RestoreCommitted(Stream,
            checkpoint with { Consumed = [] }, [], checkpoint.SourceRevision));
        Assert.Throws<InvalidDataException>(() => new EsDailyTradeExecutionCommandState().RestoreCommitted(Stream,
            checkpoint with { OwnerGeneration = Guid.NewGuid() }, [], checkpoint.SourceRevision));
    }
}

