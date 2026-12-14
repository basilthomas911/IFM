using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;
using Fixture = TomasAI.IFM.Domain.Portfolio.UnitTests.Execution.EsDailyExecutionStateTests.Fixture;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

/// <summary>Actual emulator history/fence with supplied grants. These are not live-provider or full host qualification.</summary>
public sealed class EsDailyBrokerHistoryRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingLocalTailRecoversPendingAcceptanceOrRefusalTombstoneWithoutResubmitting(bool refuse)
    {
        var fixture = new Fixture();
        var (broker, ledger) = await Broker();
        var proposal = fixture.Proposal();
        var hold = new EsDailyExecutionHold(proposal.IntentId, proposal.ConsumptionKey, proposal.PayloadHash, 10, 10,
            false, 1, EsDailySubmissionDisposition.Unresolved, proposal.DecisionId);
        var request = CachedAuthorizedBrokerRequestFactory.Create(fixture.Grant, proposal, hold);
        if (refuse) request = request with { ValidUntilUtc = Fixture.Now.AddSeconds(-1) };
        var initial = await broker.SubmitAcknowledgedAsync(request, new(proposal.IntentId, 1, Fixture.Lane, proposal.DecisionId,
            proposal.ConsumptionKey, 1, 1, 10, 10, fixture.Grant.GrantId, 1));
        Assert.Equal(!refuse, initial.AcceptedForProcessing);
        var recoveryId = Guid.NewGuid();
        var recovered = await broker.CaptureSubmissionRecoveryAsync(new("test", 1, 0, 1000) { RecoveryOperationId = recoveryId });
        Assert.Equal(recovered.CommitRevision, recovered.Account.SourceSequence);
        if (refuse) Assert.NotEqual(recovered.ObservationSequence, recovered.CommitRevision);
        var evidence = EsDailyBrokerRecoveryNormalizer.Normalize(fixture.Grant, recovered, recoveryId);
        var state = new EsDailyTradeExecutionCommandState();
        Assert.True(Command(fixture, evidence).Execute(state, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(state.Armed);
        Assert.True(state.Consumed.ContainsKey(proposal.ConsumptionKey));
        Assert.Equal(refuse ? 0 : 1, state.Holds.Count);
        Assert.Equal(!refuse, Assert.Single(evidence.Intents).HasOriginalPayloadHash);
        Assert.Null(Assert.IsType<EsDailyTradeExecutionChangedEvent>(Assert.Single(state.Events)).Proposal);
        Assert.Equal(refuse ? 0 : 1, ledger.Journal.Count(x => x.Kind == "Place"));
    }

    [Fact]
    public async Task CompleteFencedAbsenceCanResolveAPersistedPreCallHoldWhileRetainingItsConsumedKey()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var checkpoint = fixture.State.CaptureCheckpoint(EsDailyTradeExecutionCommandState.SourceStream(Fixture.Lane), Fixture.Now);
        var (broker, ledger) = await Broker();
        var operation = Guid.NewGuid();
        var captured = await broker.CaptureSubmissionRecoveryAsync(new("test", 1, 0, 1000) { RecoveryOperationId = operation });
        var evidence = EsDailyBrokerRecoveryNormalizer.Normalize(fixture.Grant, captured, operation, checkpoint);
        Assert.Equal(EsDailyRecoveredIntentOrigin.AbsentUnderCompleteFence, Assert.Single(evidence.Intents).Origin);
        var invalid = Command(fixture, evidence with { CompleteHistoryAndOldOwnerExcluded = false });
        Assert.False(invalid.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Single(fixture.State.Holds);
        Assert.True(Command(fixture, evidence).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(fixture.State.Holds);
        Assert.True(fixture.State.Consumed.ContainsKey(proposal.ConsumptionKey));
        Assert.DoesNotContain(ledger.Journal, x => x.Kind == "Place");
    }

    [Fact]
    public async Task PartialCoverageOrUnexplainedPositionsCannotProduceRecoveryEvidence()
    {
        var fixture = new Fixture();
        var (broker, _) = await Broker();
        var operation = Guid.NewGuid();
        var captured = await broker.CaptureSubmissionRecoveryAsync(new("test", 1, 0, 1000) { RecoveryOperationId = operation });
        Assert.Throws<InvalidDataException>(() => EsDailyBrokerRecoveryNormalizer.Normalize(fixture.Grant,
            captured with { Account = captured.Account with { Complete = false } }, operation));
        Assert.Throws<InvalidDataException>(() => EsDailyBrokerRecoveryNormalizer.Normalize(fixture.Grant,
            captured with { Account = captured.Account with { Positions = [new("NQ-test", 1, 100)] } }, operation));
    }

    static AdoptEsDailySubmissionRecoveryCommand Command(Fixture fixture, EsDailySubmissionRecoveryEvidence evidence) => new()
    {
        CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane), OwnerGeneration = fixture.Generation, Evidence = evidence,
        Subject = new(ActorType.Command, AdoptEsDailySubmissionRecoveryCommand.Actor, AdoptEsDailySubmissionRecoveryCommand.Verb, Fixture.Lane)
    };
    static async Task<(ITradeBroker Broker, EmulatorLedger Ledger)> Broker()
    {
        var ledger = new EmulatorLedger(new("test", "USD", 10_000m, .65m, TimeSpan.FromSeconds(2)), new Clock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await broker.CaptureSubmissionRecoveryAsync(new("test", 0, 0, 1000));
        return (broker, ledger);
    }
    sealed class Clock : TimeProvider, IEmulatorClock
    {
        public DateTime UtcNow => Fixture.Now;
        public override DateTimeOffset GetUtcNow() => new(UtcNow);
    }
}
