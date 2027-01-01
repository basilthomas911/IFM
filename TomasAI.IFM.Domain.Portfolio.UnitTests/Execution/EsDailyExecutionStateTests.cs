using System.Reflection;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyExecutionStateTests
{
    [Fact]
    public void PublishedAdmissionViewIsImmutableAndBlocksPendingAndOpenPositions()
    {
        var f = new Fixture(); var before = f.State.AdmissionView;
        Assert.True(before.Armed); Assert.True(before.ExposureComplete); Assert.Equal(0, before.PendingSubmissions);
        var proposal = f.Proposal();
        Assert.True(f.Opening(proposal).Execute(f.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var pending = f.State.AdmissionView;
        Assert.Equal(1, pending.PendingSubmissions); Assert.Equal(0, before.PendingSubmissions);
        Assert.Equal("PendingOrUnresolvedSubmission", EsDailyExecutionModel.ComputeAdmission(f.State,
            f.Proposal(), f.Generation, false, Fixture.Now, TimeSpan.FromSeconds(2)).Reason);
        var filled = f.Exposure(2, [proposal.IntentId]);
        filled = filled with { Evidence = filled.Evidence! with { SignedPosition = 1, TradeId = 10,
            PositionGeneration = Guid.NewGuid(), Contract = f.Grant.ExactContract } };
        Assert.True(filled.Execute(f.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var open = f.State.AdmissionView;
        Assert.Equal(0, open.PendingSubmissions); Assert.Equal(1, open.SignedPosition);
        Assert.Equal(1, pending.PendingSubmissions);
        Assert.Equal("OneContractCapacityExceeded", EsDailyExecutionModel.ComputeAdmission(f.State,
            f.Proposal() with { SnapshotRevision = 2 }, f.Generation, false, Fixture.Now, TimeSpan.FromSeconds(2)).Reason);
    }

    [Fact]
    public void PassiveShortLimitAboveMarketValuationUsesTheOwningRiskVector()
    {
        var fixture=new Fixture();
        var proposal=fixture.Proposal() with { Strategy=EsDailyExecutionPolicy.MorningBear,SignedQuantity=-1,LimitPrice=100.25m };
        Assert.True(proposal.Requirements.GrossNotional<proposal.LimitPrice*50m);
        var result=EsDailyExecutionModel.ComputeAdmission(fixture.State,proposal,fixture.Generation,false,Fixture.Now,TimeSpan.FromSeconds(2));
        Assert.True(result.Accepted,result.Reason);
        Assert.Empty(fixture.State.Holds); // pure admission allocates/posts nothing
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5001)]
    public void MarketValuedNotionalMustRemainPositiveAndInsidePublishedEnvelope(decimal notional)
    {
        var fixture=new Fixture();var original=fixture.Proposal();
        var requirements=original.Requirements with { GrossNotional=notional,ContentHash="" };
        requirements=requirements with { ContentHash=CapacityAdmissionModel.Hash(requirements) };
        var proposal=original with { Strategy=EsDailyExecutionPolicy.MorningBear,SignedQuantity=-1,LimitPrice=100.25m,
            Requirements=requirements,IndependentlyDerivedRequirements=requirements };
        var result=EsDailyExecutionModel.ComputeAdmission(fixture.State,proposal,fixture.Generation,false,Fixture.Now,TimeSpan.FromSeconds(2));
        Assert.False(result.Accepted);Assert.Equal("RiskEnvelopeExceeded",result.Reason);Assert.Empty(fixture.State.Holds);
    }
    [Fact]
    public void AFreshAccountReadCanRefreshAnUnchangedCommitButCannotChangeCashAtTheSameRevision()
    {
        var fixture = new Fixture();
        var refresh = fixture.Exposure(1, []) with { Evidence = fixture.Exposure(1, []).Evidence! with { ObservedAtUtc = Fixture.Now.AddSeconds(1) } };
        Assert.True(refresh.Execute(fixture.State, Fixture.Now.AddSeconds(1), TimeSpan.FromSeconds(2)).Success);
        Assert.Equal(1, fixture.State.Exposure!.SnapshotRevision);
        Assert.Equal(Fixture.Now.AddSeconds(1), fixture.State.Exposure.ObservedAtUtc);
        var conflict = refresh with { Evidence = refresh.Evidence! with { ObservedAtUtc = Fixture.Now.AddSeconds(2), ConfirmedCash = 1 } };
        Assert.False(conflict.Execute(fixture.State, Fixture.Now.AddSeconds(2), TimeSpan.FromSeconds(2)).Success);
        Assert.Equal(10_000m, fixture.State.Exposure.ConfirmedCash);
    }
    [Fact]
    public void FlatAccountObservationCannotEraseAPendingOpeningAndANewEpochRequiresRecovery()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(fixture.Exposure(2, [proposal.IntentId]).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Single(fixture.State.Holds);
        var filled = fixture.Exposure(2, [proposal.IntentId]);
        filled = filled with { Evidence = filled.Evidence! with { SignedPosition = 1, TradeId = 10,
            PositionGeneration = Guid.NewGuid(), Contract = fixture.Grant.ExactContract } };
        Assert.False((filled with { Evidence = filled.Evidence with { BrokerOwnerEpoch = 2 } })
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Single(fixture.State.Holds);
        Assert.True(filled.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(fixture.State.Holds);
    }
    [Fact]
    public void SourceFactsUseEventSubjectsAndUnallocatedAdmissionCannotBePersisted()
    {
        var fixture = new Fixture();
        Assert.All(fixture.State.Events, source =>
        {
            Assert.Equal(ActorType.Event, source.Subject.ActorType);
            Assert.Equal(nameof(EsDailyTradeExecutionChangedEvent), source.Subject.Verb);
            Assert.Equal(EsDailyTradeExecutionCommandState.SourceStream(Fixture.Lane), source.AggregateId);
        });
        var command = fixture.Opening(fixture.Proposal());
        var prepared = EsDailyExecutionModel.ComputeAdmission(fixture.State, command.Proposal, fixture.Generation,
            false, Fixture.Now, TimeSpan.FromSeconds(2));
        Assert.True(prepared.Accepted);
        Assert.Throws<InvalidOperationException>(() => EsDailyExecutionEventFactory.Create(fixture.State, command, fixture.Generation, prepared, Fixture.Now));
        Assert.Empty(fixture.State.Holds);
    }

    [Fact]
    public void OpeningCannotOmitPortfolioCapacityOrConsumeTheLastClosingIntentSlot()
    {
        var fixture = new Fixture();
        var values = fixture.Requirements with { Exposures = fixture.Requirements.Exposures.Where(x => x.ScopeKind != CapacityScopeKind.Portfolio).ToArray() };
        values = values with { ContentHash = CapacityAdmissionModel.Hash(values) };
        var proposal = fixture.Proposal() with { Requirements = values, IndependentlyDerivedRequirements = values };
        Assert.False(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var oneSlot = new Fixture(1);
        Assert.False(oneSlot.Opening(oneSlot.Proposal()).Execute(oneSlot.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(oneSlot.State.Holds);
    }

    public static IEnumerable<object[]> CommandTypes => typeof(ArmEsDailyExecutionCommand).Assembly.GetTypes()
        .Where(type => typeof(IEsDailyExecutionCommand).IsAssignableFrom(type) && !type.IsInterface)
        .Select(type => new object[] { type });

    [Theory, MemberData(nameof(CommandTypes))]
    public void AllNewCommandsHavePermanentContiguousKeysAndMatchingSerializationConstructors(Type type)
    {
        var keys = type.GetProperties().Select(property => (Property: property, Key: property.GetCustomAttribute<KeyAttribute>()?.IntKey))
            .Where(item => item.Key.HasValue).OrderBy(item => item.Key).ToArray();
        Assert.Equal(Enumerable.Range(0, keys.Length), keys.Select(item => item.Key!.Value));
        Assert.Equal(new[] { "CommandId", "Subject", "PostEvents", "EntityId", "ErrorCode", "RouteTo" },
            keys.Take(6).Select(item => item.Property.Name));
        var constructor = Assert.Single(type.GetConstructors(), item => item.IsDefined(typeof(SerializationConstructorAttribute)));
        Assert.Equal(keys.Select(item => item.Property.PropertyType), constructor.GetParameters().Select(item => item.ParameterType));
        typeof(EsDailyExecutionStateTests).GetMethod(nameof(RoundTrip), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type).Invoke(null, null);
    }

    static void RoundTrip<T>() where T : new()
    {
        var bytes = MessagePackSerializer.Serialize(new T());
        Assert.Equal(bytes, MessagePackSerializer.Serialize(MessagePackSerializer.Deserialize<T>(bytes)));
    }

    [Fact]
    public void AcceptedTransitionsReplayExactlyAndKeepCommandAcknowledgmentsSeparate()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        var command = fixture.Opening(proposal);
        Assert.True(command.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var reservation = Assert.Single(fixture.State.Holds.Values);
        Assert.Equal(proposal.IntentId, reservation.IntentId);
        var outcome = fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Accepted);
        var reply = outcome.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2));
        Assert.True(reply.Success);
        Assert.Equal(outcome.CommandId, reply.Value!.Guid);
        var events = fixture.State.Events.Cast<IEvent>().ToArray();
        Assert.All(events, value => Assert.NotEqual(Guid.Empty, value.CommandId));
        var replayed = new EsDailyTradeExecutionCommandState();
        replayed.ReplayEvents(events);
        Assert.Equal(fixture.State.Revision, replayed.Revision);
        Assert.Equal(fixture.State.Armed, replayed.Armed);
        Assert.Equal(fixture.State.Holds.ToArray(), replayed.Holds.ToArray());
        Assert.Equal(fixture.State.Consumed.ToArray(), replayed.Consumed.ToArray());
        Assert.Empty(replayed.Events);
    }

    [Theory]
    [InlineData("symbol")]
    [InlineData("contract")]
    [InlineData("horizon")]
    [InlineData("price")]
    [InlineData("quantity")]
    [InlineData("stale")]
    [InlineData("epoch")]
    [InlineData("policy")]
    [InlineData("expired")]
    [InlineData("risk")]
    public void RejectionsDoNotMutateStateOrCreateEvents(string fault)
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        proposal = fault switch
        {
            "symbol" => proposal with { RootSymbol = "NQ" },
            "contract" => proposal with { Contract = "NQ-test" },
            "horizon" => proposal with { Horizon = "Weekly" },
            "price" => proposal with { LimitPrice = 100.01m },
            "quantity" => proposal with { SignedQuantity = int.MinValue },
            "stale" => proposal with { EvidenceAtUtc = Fixture.Now.AddMinutes(-1) },
            "epoch" => proposal with { BrokerOwnerEpoch = 2 },
            "policy" => proposal with { PolicyHash = new('b', 64) },
            "expired" => proposal with { ValidUntilUtc = Fixture.Now },
            _ => proposal with { Requirements = proposal.Requirements with { LossCharge = 1_000_000m } }
        };
        var revision = fixture.State.Revision;
        var count = fixture.State.Events.Count;
        Assert.False(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Equal(revision, fixture.State.Revision);
        Assert.Equal(count, fixture.State.Events.Count);
        Assert.Empty(fixture.State.Holds);
        Assert.Empty(fixture.State.Consumed);
    }

    [Fact]
    public void UnresolvedSubmissionRetainsItsHoldAndCannotBeBypassedWithNewIds()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.True(fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Unresolved)
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.False(fixture.State.Armed);
        Assert.Single(fixture.State.Holds);
        Assert.False(fixture.Opening(fixture.Proposal()).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
    }

    [Fact]
    public void RefusalReleasesOnlyTheHoldAndNeverPermitsAnotherEntryForTheSameConsumptionKey()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.True(fixture.Outcome(proposal.IntentId, EsDailySubmissionDisposition.Refused)
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(fixture.State.Holds);
        Assert.Single(fixture.State.Consumed);
        Assert.False(fixture.Opening(proposal with { IntentId = Guid.NewGuid() })
            .Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
    }

    [Fact]
    public void OlderExposureCannotReleaseANewHoldAndAdoptedPositionCannotBeReversedByClosing()
    {
        var fixture = new Fixture();
        var proposal = fixture.Proposal();
        Assert.True(fixture.Opening(proposal).Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        var old = fixture.Exposure(1, [proposal.IntentId]);
        Assert.False(old.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Single(fixture.State.Holds);
        var position = fixture.Exposure(2, [proposal.IntentId]) with
        {
            Evidence = fixture.Exposure(2, [proposal.IntentId]).Evidence! with
            { SignedPosition = 1, TradeId = 10, PositionGeneration = Guid.NewGuid(), Contract = "ES-test" }
        };
        Assert.True(position.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(fixture.State.Holds);
        var close = new SubmitEsDailyClosingCommand
        {
            CommandId = Guid.NewGuid(), EntityId = new(Fixture.Lane), OwnerGeneration = fixture.Generation,
            Subject = new(ActorType.Command, SubmitEsDailyClosingCommand.Actor, SubmitEsDailyClosingCommand.Verb, Fixture.Lane),
            OrderId = 20, TradeId = 10,
            Proposal = fixture.Proposal() with { SignedQuantity = 1, ExistingTradeId = 10,
                PositionGeneration = position.Evidence!.PositionGeneration, SnapshotRevision = 2 }
        };
        Assert.False(close.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
        close = close with { Proposal = close.Proposal with { SignedQuantity = -1 } };
        Assert.True(close.Execute(fixture.State, Fixture.Now, TimeSpan.FromSeconds(2)).Success);
    }

    internal sealed class Fixture
    {
        internal const string Lane = "Emulator/test/ES/Daily";
        internal static readonly DateTime Now = new(2026, 12, 11, 15, 0, 0, DateTimeKind.Utc);
        internal readonly Guid Generation = Guid.NewGuid();
        internal readonly EsDailyTradeExecutionCommandState State = new();
        internal readonly CapacityRequirements Requirements;
        internal readonly EsDailyExecutionGrant Grant;
        internal Fixture(int maximumConsumed = 1000)
        {
            var requirements = new CapacityRequirements
            {
                Currency = "USD", MarginFunding = 1000m, FeeReserve = 2m, LossCharge = 1000m,
                MarginRequirement = 1000m, GrossNotional = 5000m, GrossContracts = 1, PositionSlots = 1,
                AccountingMethodVersion = 1,
                Exposures = [new() { ScopeKind = CapacityScopeKind.Fund, ScopeKey = "1", Measure = CapacityMeasure.GrossContracts,
                    Unit = CapacityUnit.Contracts, Amount = 1, MethodVersion = 1 },
                    .. new[] { CapacityScopeKind.Portfolio, CapacityScopeKind.Fund }.SelectMany(scope => new[]
                    {
                        (CapacityMeasure.SettlementCash, CapacityUnit.Usd, 1002m), (CapacityMeasure.LossCharge, CapacityUnit.Usd, 1000m),
                        (CapacityMeasure.Margin, CapacityUnit.Usd, 1000m), (CapacityMeasure.GrossNotional, CapacityUnit.Usd, 5000m),
                        (CapacityMeasure.PositionSlots, CapacityUnit.Positions, 1m)
                    }.Select(value => new CapacityExposure { ScopeKind = scope, ScopeKey = "1", Measure = value.Item1,
                        Unit = value.Item2, Amount = value.Item3, MethodVersion = 1 }))]
            };
            Requirements = requirements with { ContentHash = CapacityAdmissionModel.Hash(requirements) };
            Grant = new()
            {
                GrantId = Guid.NewGuid(), PortfolioId = 1, FundId = 1, BookId = 1, AccountAlias = "test", Lane = Lane,
                OwnerGeneration = Generation, GrantRevision = 1, CommittedEventId = 1, PolicyHash = new('a', 64),
                ValidUntilUtc = Now.AddHours(1), Envelope = Requirements, AvailableCash = 10_000m,
                MaximumConsumedIntents = maximumConsumed, AuthorityEpoch = 1, InitialAccountCash = 10_000m, ExactContract = "ES-test",
                Limits = Requirements.Exposures.Select(x => new CapacityLimit(x.ScopeKind, x.ScopeKey, x.Measure, x.Unit, x.Amount)).ToArray()
            };
            var arm = new ArmEsDailyExecutionCommand
            {
                CommandId = Guid.NewGuid(), EntityId = new(Lane), OwnerGeneration = Generation,
                Subject = new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, Lane),
                Grant = Grant, BrokerOwnerEpoch = 1, RecoveryCommitRevision = 1
            };
            Assert.True(arm.Execute(State, Now, TimeSpan.FromSeconds(2)).Success);
            Assert.True(Exposure(1, []).Execute(State, Now, TimeSpan.FromSeconds(2)).Success);
        }
        internal EsDailyExecutionProposal Proposal() => new()
        {
            IntentId = Guid.NewGuid(), DecisionId = Guid.NewGuid(), ConsumptionKey = Guid.NewGuid().ToString("N"),
            Contract = "ES-test", RootSymbol = "ES", Horizon = "Daily", SignedQuantity = 1, LimitPrice = 100m,
            PolicyHash = Grant.PolicyHash, BrokerOwnerEpoch = 1, SnapshotRevision = 1, EvidenceAtUtc = Now,
            ValidUntilUtc = Now.AddSeconds(1), Requirements = Requirements, IndependentlyDerivedRequirements = Requirements,
            PayloadHash = new('c', 64), SourceOrdinal = 1
        };
        internal SubmitEsDailyOpeningCommand Opening(EsDailyExecutionProposal proposal) => new()
        {
            CommandId = Guid.NewGuid(), EntityId = new(Lane), OwnerGeneration = Generation, Proposal = proposal,
            Subject = new(ActorType.Command, SubmitEsDailyOpeningCommand.Actor, SubmitEsDailyOpeningCommand.Verb, Lane),
            OrderId = 10, TradeId = 10
        };
        internal RecordEsDailySubmissionOutcomeCommand Outcome(Guid intent, EsDailySubmissionDisposition disposition) => new()
        {
            CommandId = Guid.NewGuid(), EntityId = new(Lane), OwnerGeneration = Generation, IntentId = intent,
            Subject = new(ActorType.Command, RecordEsDailySubmissionOutcomeCommand.Actor, RecordEsDailySubmissionOutcomeCommand.Verb, Lane),
            Disposition = disposition, BrokerOrderId = "broker-order", Category = "test"
        };
        internal AdoptEsDailyExposureEvidenceCommand Exposure(long revision, Guid[] covered) => new()
        {
            CommandId = Guid.NewGuid(), EntityId = new(Lane), OwnerGeneration = Generation,
            Subject = new(ActorType.Command, AdoptEsDailyExposureEvidenceCommand.Actor, AdoptEsDailyExposureEvidenceCommand.Verb, Lane),
            Evidence = new() { SnapshotRevision = revision, BrokerOwnerEpoch = 1, ObservedAtUtc = Now,
                ConfirmedCash = 10_000m, CoverageComplete = true, CoveredSubmissionIds = covered }
        };
    }
}
