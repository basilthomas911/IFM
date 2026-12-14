using TomasAI.IFM.Application.EventSourcing;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayRequiredProjectionReconciliationTests
{
    static readonly EventLogMessagePackCodec Codec = new(compressed: true);
    static readonly BrokerAccountOperationAppliedEvent Event = new() { Id = Guid.NewGuid(), CommandId = Guid.NewGuid() };
    static readonly DurableProjectionRequirement Requirement = ((IRequireDurableProjection)Event).RequiredProjection;
    static readonly SupervisorProjectionContractPlan Plan = new([
        new(Requirement.ActorName, Requirement.ProjectorName, Event.GetType(), true,
            EventProjectionIdempotencyStrategy.NaturalKeyMutation, true)], []);

    static RequiredProjectionAuditRow Row(long id = 1) => new(new(17, Event.EventName,
        EventWriteIdentityRegistry.Default.GetIdentity(Event.GetType()).EventTypeName, id,
        Codec.Serialize(Event), Event.CommandId, "2026-11-04T14:33:00Z", id),
        1, Requirement.ActorName, Requirement.ProjectorName, "Completed", "Completed", 17, id,
        Event.EventName, 4, "", "", 0);

    static ReplayRequiredProjectionDisposition Evaluate(RequiredProjectionAuditRow row,
        SupervisorProjectionContractPlan? plan = null, BrokerAccountOperationAppliedEvent? instance = null)
        => ReplayRequiredProjectionReconciliation.Evaluate(row, [row], instance ?? Event, Requirement, plan ?? Plan);

    [Theory]
    [InlineData("Completed")]
    [InlineData("AlreadyCompleted")]
    [InlineData("Superseded")]
    public void ExactOwningTerminalDispositionNeedsNoCheckpoint(string outcome)
        => Assert.Empty(Evaluate(Row() with { Outcome = outcome }).Problems);

    [Theory]
    [InlineData("Processing", "UnresolvedDisposition")]
    [InlineData("Retrying", "UnresolvedDisposition")]
    [InlineData("Failed", "FailedDisposition")]
    [InlineData("Cancelled", "FailedDisposition")]
    [InlineData("Unknown", "UnresolvedDisposition")]
    public void NonterminalOrFailedDispositionCannotPass(string outcome, string problem)
        => Assert.Contains(problem, Evaluate(Row() with { Outcome = outcome }).Problems);

    [Fact]
    public void TerminalOutcomeWithIncompleteStageOrBlockedOwnerCannotPass()
    {
        Assert.Contains("UnresolvedDisposition", Evaluate(Row() with { Stage = "ApplyProjection" }).Problems);
        Assert.Contains("FailedDisposition", Evaluate(Row() with { BlockedReason = "Quarantined" }).Problems);
    }

    [Fact]
    public void ExactActorStreamVersionSourceAndRevisionAreRequired()
    {
        foreach (var row in new[] { Row() with { ActorName = "Other" }, Row() with { StateStreamId = 18 },
            Row() with { StateStreamVersion = 2 }, Row() with { StateSourceName = "OtherEvent" }, Row() with { Revision = 0 } })
            Assert.Contains("IdentityMismatch", Evaluate(row).Problems);
    }

    [Fact]
    public void DeclaredButEffectivelyTransientRoutingFailsClosed()
    {
        var plan = Plan with { Contracts = [Plan.Contracts[0] with { UseDurableReplay = false }] };
        Assert.Contains("RoutingMismatch", Evaluate(Row(), plan).Problems);
        Assert.Contains("RoutingMismatch", Evaluate(Row(), Plan with { Contracts = [] }).Problems);
    }

    [Fact]
    public void PendingOutboxFailsEvenWhenDispositionIsMissing()
    {
        var row = Row() with { ProjectorName = null, UnpublishedOutbox = 1 };
        var result = Evaluate(row);
        Assert.Contains("MissingDisposition", result.Problems);
        Assert.Contains("UnpublishedOutbox", result.Problems);
    }

    [Fact]
    public void SerializedCommandAndAssignedTransportIdMustMatchOriginalSource()
    {
        Assert.Contains("IdentityMismatch", Evaluate(Row(), instance: Event with { CommandId = Guid.NewGuid() }).Problems);
        Assert.Contains("IdentityMismatch", Evaluate(Row(), instance: Event with { EventId = 2 }).Problems);
        Assert.Empty(Evaluate(Row(), instance: Event with { EventId = 0 }).Problems);
        Assert.Empty(Evaluate(Row(), instance: Event with { EventId = 1 }).Problems);
    }

    [Fact]
    public async Task CaptureDecodesOriginalInstanceAndOnlyCallsReadPages()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>())
            .Returns(new[] { Row() });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(CancellationToken.None);
        Assert.True(result.Summary.Reconciled);
        Assert.Equal(1, result.Summary.RequiredSources);
        Assert.Equal(Event.Id, Assert.Single(result.Dispositions).DomainEventId);
        Assert.Equal(Event.GetType().AssemblyQualifiedName, Assert.Single(result.Contracts!).SourceEventTypeName);
        Assert.Equal(64, result.Summary.ContractPlanSha256!.Length);
        Assert.Equal(2, db.ReceivedCalls().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductionEnvelopeRestoresAuthoritativeEventIdAndHistoricalNullMetadata(bool compressed)
    {
        var original = Event with { AggregateId = null!, EventId = 0 };
        var codec = new EventLogMessagePackCodec(compressed);
        var row = Row() with { Source = Row().Source with { EventData = codec.Serialize(original) } };
        var restored = row.Source.ToDomainEvent();
        Assert.Null(restored.AggregateId);
        Assert.Equal(1, restored.EventId);
        Assert.Equal(original.Id, restored.Id);
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(new[] { row });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(default);
        Assert.True(result.Summary.Reconciled, string.Join("; ", result.Summary.Differences));
        Assert.Equal(0, result.Summary.UndecodableSources);
    }

    [Fact]
    public async Task FullDecodeIssueReferencesAreRetainedWhileSummaryExamplesStayBounded()
    {
        var rows = Enumerable.Range(1, 20).Select(id => Row(id) with { SourceFence = 20,
            Source = Row(id).Source with { EventData = [1, 2, 3] } }).ToArray();
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(rows);
        db.ReadRequiredProjectionAuditPageAsync(20, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(default);
        Assert.False(result.Summary.Reconciled);
        Assert.Equal(20, result.Summary.UndecodableSources);
        Assert.Equal(20, result.DecodeIssues!.Length);
        Assert.True(result.Summary.Differences.Length <= 10);
        Assert.All(result.DecodeIssues, issue => Assert.Equal(64, issue.PayloadSha256.Length));
    }

    [Fact]
    public async Task OwningUnknownEventFallbackCannotMasqueradeAsOptionalSource()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        var row = Row() with { Source = Row().Source with { EventTypeName = "Unavailable.Test.Event, Missing.Assembly" } };
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(new[] { row });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(default);
        Assert.False(result.Summary.Reconciled); Assert.Equal(1, result.Summary.UndecodableSources);
    }

    [Fact]
    public async Task InstanceConditionalRequirementIsReadFromSerializedValue()
    {
        var at = new DateTime(2026, 11, 4, 15, 0, 0, DateTimeKind.Utc);
        var id = new TomasAI.IFM.Domain.MarketData.Shared.EconomicCalendarId(at, "US", "ControlledAuditFixture");
        var optional = new TomasAI.IFM.Domain.MarketData.Shared.Events.EconomicCalendarChangedEvent
        {
            Subject = new(ActorType.Event, "EconomicCalendarEvent", "Changed", id.Format()),
            Id = Guid.NewGuid(), EntityId = id, CommandId = Guid.NewGuid(), AggregateId = id.Format(),
            EventSource = nameof(ReplayRequiredProjectionReconciliationTests), ReceivedOn = at,
            UpdatedOn = at, UpdatedBy = "IsolatedAuditFixture",
            EconomicCalendar = new() { EventDate = at, CountryCode = "US", EventName = "ControlledAuditFixture",
                CreatedOn = at, CreatedBy = "IsolatedAuditFixture", Impact = "Low" },
            UseDurableProjection = false
        };
        var type = optional.GetType();
        var identity = EventWriteIdentityRegistry.Default.GetIdentity(type);
        var row = Row() with { Source = new(17, identity.EventName, identity.EventTypeName, 1,
            Codec.Serialize(optional), optional.CommandId, "2026-11-04T14:33:00Z", 1), ProjectorName = null };
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(new[] { row });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(CancellationToken.None);
        Assert.True(result.Summary.Reconciled, string.Join("; ", result.Summary.Differences));
        Assert.Equal(0, result.Summary.RequiredSources);
        var required = optional with { UseDurableProjection = true };
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>())
            .Returns(new[] { row with { Source = row.Source with { EventData = Codec.Serialize(required) } } });
        var requiredResult = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(CancellationToken.None);
        Assert.False(requiredResult.Summary.Reconciled);
        Assert.Equal(1, requiredResult.Summary.RequiredSources);
    }

    [Fact]
    public async Task UnavailableOrChangedActualPlanAndUndecodableSourceFailClosed()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>())
            .Returns(new[] { Row() with { Source = Row().Source with { EventData = [1, 2, 3] } } });
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan with { UnavailableProjectors = ["Missing"] })
            .CaptureAsync(CancellationToken.None);
        Assert.False(result.Summary.Reconciled);
        Assert.Contains(result.Summary.Differences, item => item.Contains("decoded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NewlyCommittedSourceBeyondPinnedFencePreventsSuccessfulFinalCapture()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(new[] { Row() });
        db.ReadRequiredProjectionAuditPageAsync(1, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(new[] { Row(2) with { SourceFence = 2 } });
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan).CaptureAsync(CancellationToken.None);
        Assert.False(result.Summary.Reconciled);
        Assert.Contains(result.Summary.Differences, item => item.Contains("advanced", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RegisteredPlanChangeDuringReadCannotPass()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var count = 0;
        var result = await new ReplayRequiredProjectionReconciliation(db,
            () => count++ == 0 ? Plan : Plan with { Contracts = [] }).CaptureAsync(CancellationToken.None);
        Assert.False(result.Summary.Reconciled);
        Assert.Contains(result.Summary.Differences, item => item.Contains("changed", StringComparison.Ordinal));
    }

    [Fact]
    public void FullDayCapacityRemainsAnExplicitBound()
        => Assert.Equal(4_194_304, ReplayRequiredProjectionReconciliation.MaximumPages * 128);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(32769)]
    public void InternalBudgetCannotDisableOrExpandTheProductionBound(int budget)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ReplayRequiredProjectionReconciliation(
            Substitute.For<IEventSourceActorDbReadContext>(), () => Plan, budget));

    static RequiredProjectionAuditRow[] FullPage(long fence)
        => Enumerable.Range(1, 128).Select(id => Row(id) with { SourceFence = fence }).ToArray();

    [Fact]
    public async Task FullPageNeedsAnObservedEndBeforeItCanPass()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(FullPage(128));
        db.ReadRequiredProjectionAuditPageAsync(128, 128, 128, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        db.ReadRequiredProjectionAuditPageAsync(128, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan, 2).CaptureAsync(default);
        Assert.True(result.Summary.Reconciled, string.Join("; ", result.Summary.Differences));
        Assert.Equal(128, result.Summary.SourcesInspected);
        Assert.Equal(128, result.Summary.Completed);
        Assert.Equal(3, db.ReceivedCalls().Count());
    }

    [Fact]
    public async Task BudgetExhaustionFailsEvenWhenEveryInspectedDispositionIsSuccessful()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(FullPage(129));
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan, 1).CaptureAsync(default);
        Assert.False(result.Summary.Reconciled);
        Assert.Equal(128, result.Summary.Completed);
        Assert.Contains(result.Summary.Differences, item => item.Contains("page bound", StringComparison.Ordinal));
        Assert.Single(db.ReceivedCalls());
    }

    [Fact]
    public async Task PagedReadStillRejectsAChangedSourceFence()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(FullPage(129));
        db.ReadRequiredProjectionAuditPageAsync(128, 129, 128, Arg.Any<CancellationToken>()).Returns(new[] { Row(129) with { SourceFence = 130 } });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ReplayRequiredProjectionReconciliation(db, () => Plan, 2).CaptureAsync(default));
        Assert.Equal("BACKTEST.REQUIRED_PROJECTIONS.SOURCE_FENCE_CHANGED", error.Message);
    }

    [Fact]
    public async Task CancellationBetweenPagesCannotBecomeAnIncompleteSuccess()
    {
        using var cancellation = new CancellationTokenSource();
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, cancellation.Token).Returns(_ =>
        {
            cancellation.Cancel();
            return FullPage(129);
        });
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ReplayRequiredProjectionReconciliation(db, () => Plan, 2).CaptureAsync(cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Single(db.ReceivedCalls());
    }

    [Fact]
    public async Task ObservedEndDoesNotBypassTheAdvancedFenceProbe()
    {
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, Arg.Any<CancellationToken>()).Returns(FullPage(128));
        db.ReadRequiredProjectionAuditPageAsync(128, 128, 128, Arg.Any<CancellationToken>()).Returns(Array.Empty<RequiredProjectionAuditRow>());
        db.ReadRequiredProjectionAuditPageAsync(128, long.MaxValue, 1, Arg.Any<CancellationToken>()).Returns(new[] { Row(129) with { SourceFence = 129 } });
        var result = await new ReplayRequiredProjectionReconciliation(db, () => Plan, 2).CaptureAsync(default);
        Assert.False(result.Summary.Reconciled);
        Assert.Contains(result.Summary.Differences, item => item.Contains("advanced", StringComparison.Ordinal));
    }
}

