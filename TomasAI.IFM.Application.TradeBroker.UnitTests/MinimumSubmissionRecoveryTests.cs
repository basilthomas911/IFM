using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using Xunit;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class MinimumSubmissionRecoveryTests
{
    static readonly EmulatorScenario Scenario = new("recovery-test", "USD", 1_000_000m, .65m, TimeSpan.FromSeconds(2));
    static readonly DateTime Now = new(2026, 12, 11, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task FlatRepairedLedgerStillRequiresValidatedExpiryEvidenceBeforeOwnership()
    {
        var store = new InMemoryEmulatorLedgerStore();
        var head = new EmulatorLedgerCheckpoint(Scenario.StartingCash, 0, 1, [], [], [], [], [],
            IsolationScope: Scenario.IsolationScope, AccountAlias: Scenario.AccountAlias,
            Quarantines: [new(Guid.NewGuid(), new('a', 64), ["historical"], 0, Now)]);
        store.Save(head);
        var broker = Broker(new EmulatorLedger(Scenario, new Clock(), store));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000)).AsTask());
        Assert.False((await broker.ReadSubmissionOwnershipAsync()).ExclusiveOwnerActive);
        Assert.Throws<InvalidDataException>(() =>
            new EmulatorLedger(Scenario, new Clock(), store).SettleDevelopmentExpiry(
                Guid.NewGuid(), "unverified", new('b', 64), new('c', 64), new Dictionary<string, int>(), -8750));
        var corrupted = new InMemoryEmulatorLedgerStore();
        corrupted.Save(head with { ExpirySettlement = new(Guid.NewGuid(), new('a', 64), new('b', 64),
            new('c', 64), new('d', 64), 1004677.20m, -8750, 231, new('e', 64)) });
        Assert.Throws<InvalidDataException>(() => new EmulatorLedger(Scenario, new Clock(), corrupted));
    }

    [Fact]
    public async Task OwnershipInspectionDoesNotAdvanceAFenceAndReportsReleaseWithoutPretendingToRecoverOrders()
    {
        var ledger = new EmulatorLedger(Scenario, new Clock());
        var broker = Broker(ledger);
        Assert.True(broker.SupportsSubmissionOwnershipInspection);
        var initial = await broker.ReadSubmissionOwnershipAsync();
        Assert.Equal(0, initial.OwnerEpoch); Assert.False(initial.ExclusiveOwnerActive);
        var fence = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var journalCount = ledger.Journal.Count();
        var owned = await broker.ReadSubmissionOwnershipAsync();
        Assert.Equal(fence.OwnerEpoch, owned.OwnerEpoch); Assert.Equal(fence.CommitRevision, owned.CommitRevision);
        Assert.True(owned.ExclusiveOwnerActive); Assert.Equal(Scenario.AccountAlias, owned.AccountAlias);
        Assert.Equal(owned, await broker.ReadSubmissionOwnershipAsync());
        Assert.Equal(journalCount, ledger.Journal.Count());
        await broker.ReleaseSubmissionOwnershipAsync(owned.OwnerEpoch);
        var released = await broker.ReadSubmissionOwnershipAsync();
        Assert.Equal(owned.OwnerEpoch, released.OwnerEpoch); Assert.False(released.ExclusiveOwnerActive);
        Assert.True(released.CommitRevision > owned.CommitRevision);
    }

    [Fact]
    public async Task LegacyPlacementCannotBypassTheFenceAndFlatReleaseAllowsExplicitRollback()
    {
        var ledger = new EmulatorLedger(Scenario, new Clock());
        var broker = Broker(ledger);
        var fence = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var late = Order("late-legacy");
        Assert.Equal(BrokerDispatchOutcome.RejectedLocally, (await broker.PlaceAsync(late)).Outcome);
        Assert.DoesNotContain(ledger.Journal, entry => entry.Kind == "Place");
        await broker.ReleaseSubmissionOwnershipAsync(fence.OwnerEpoch);
        Assert.Equal(BrokerDispatchOutcome.AcceptedForDispatch, (await broker.PlaceAsync(late)).Outcome);
        var stale = Order("stale-owner");
        Assert.False((await broker.SubmitAcknowledgedAsync(stale, Identity(stale, fence.OwnerEpoch))).AcceptedForProcessing);
        Assert.Single(ledger.Journal, entry => entry.Kind == "Place");
    }

    [Fact]
    public async Task WorkingExposurePreventsOwnershipReleaseAndKnownAcceptanceIsNotChangedByTheFence()
    {
        var broker = Broker(new EmulatorLedger(Scenario, new Clock()));
        var order = Order("legacy-known");
        var accepted = await broker.PlaceAsync(order);
        var fence = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        Assert.Equal(accepted, await broker.PlaceAsync(order));
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.ReleaseSubmissionOwnershipAsync(fence.OwnerEpoch).AsTask());
    }

    [Fact]
    public async Task LostFenceReplyCanBeRecoveredByTheSameDurableOperationIdentity()
    {
        var store = new ReplyLosingStore();
        var broker = Broker(new EmulatorLedger(Scenario, new Clock(), store));
        var request = new BrokerSubmissionRecoveryRequest(Scenario.AccountAlias, 0, 0, 1000);
        store.LoseNextReply = true;
        await Assert.ThrowsAsync<IOException>(() => broker.CaptureSubmissionRecoveryAsync(request).AsTask());
        Assert.Equal(1, store.Inner.Load()!.SubmissionOwnerEpoch);
        var restarted = Broker(new EmulatorLedger(Scenario, new Clock(), store));
        var recovered = await restarted.CaptureSubmissionRecoveryAsync(request);
        Assert.Equal(1, recovered.OwnerEpoch);
        Assert.Equal(1, (await restarted.CaptureSubmissionRecoveryAsync(request)).OwnerEpoch);
        Assert.Single(store.Inner.Load()!.SubmissionRecoveryFences!);
    }

    [Fact]
    public async Task HistoricalAcceptedSubmissionCannotBeMisreportedAsRefusedAfterFencing()
    {
        var ledger = new EmulatorLedger(Scenario, new Clock());
        var broker = Broker(ledger);
        var prepared = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var order = Order("historical");
        var identity = Identity(order, prepared.OwnerEpoch);
        var original = await broker.SubmitAcknowledgedAsync(order, identity);
        await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, prepared.OwnerEpoch, 0, 1000));
        Assert.Equal(original, await broker.SubmitAcknowledgedAsync(order, identity));
        Assert.Single(ledger.Journal, value => value.Kind == "Place");
    }

    [Fact]
    public async Task FindsPublishedClosedTradesAndOriginalDecisionIdentitiesWithoutKnownOrderIdsAfterFileRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-submission-recovery", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "ledger.json");
        BrokerSubmissionIdentity openingIdentity;
        using (var store = new FileEmulatorLedgerStore(path))
        {
            var ledger = new EmulatorLedger(Scenario, new Clock(), store);
            var broker = Broker(ledger);
            var prepared = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
            var opening = Order("open");
            openingIdentity = Identity(opening, prepared.OwnerEpoch);
            Assert.True((await broker.SubmitAcknowledgedAsync(opening, openingIdentity)).AcceptedForProcessing);
            Assert.True(ledger.TryMatch("open", [new("ES-test", 99m, 100m, 10, 10, Now, 1, 1)]));
            var closing = Order("close", true);
            Assert.True((await broker.SubmitAcknowledgedAsync(closing, Identity(closing, prepared.OwnerEpoch))).AcceptedForProcessing);
            Assert.True(ledger.TryMatch("close", [new("ES-test", 110m, 111m, 10, 10, Now, 1, 2)]));
            foreach (var fact in store.Load()!.Observations.Where(value => value.Kind != FrameworkObservationKind.AccountSnapshot))
                ledger.AcknowledgeOrderObservation(fact.ObservationId);
        }
        using (var store = new FileEmulatorLedgerStore(path))
        {
            var broker = Broker(new EmulatorLedger(Scenario, new Clock(), store));
            var recovered = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, 0, 1000));
            Assert.Equal(2, recovered.OwnerEpoch);
            Assert.Empty(recovered.Account.Positions);
            Assert.True(recovered.Account.Complete);
            Assert.Equal(recovered.CommitRevision, recovered.Account.SourceSequence);
            Assert.Equal(2, recovered.Orders.Length);
            var opening = Assert.Single(recovered.Orders, value => value.Identity?.DecisionId == openingIdentity.DecisionId);
            Assert.Equal(openingIdentity, opening.Identity);
            Assert.True(opening.Filled);
            Assert.Contains(recovered.Observations, value => value.BrokerOrderId == opening.Request.BrokerOrderId && value.Kind == BrokerObservationKind.Execution);
        }
    }

    [Fact]
    public async Task DurableEpochFencesLateOldOwnerWithoutAnOrderMutation()
    {
        var ledger = new EmulatorLedger(Scenario, new Clock());
        var broker = Broker(ledger);
        var first = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var second = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, first.OwnerEpoch, first.CommitRevision, 1000));
        var late = Order("late");
        var receipt = await broker.SubmitAcknowledgedAsync(late, Identity(late, first.OwnerEpoch));
        Assert.False(receipt.AcceptedForProcessing);
        Assert.Equal("EM.SUBMISSION.OWNER_FENCED", receipt.Category);
        Assert.DoesNotContain(ledger.Journal, value => value.Kind == "Place");
        var current = Order("current");
        Assert.True((await broker.SubmitAcknowledgedAsync(current, Identity(current, second.OwnerEpoch))).AcceptedForProcessing);
        Assert.Single(ledger.Journal, value => value.Kind == "Place");
    }

    [Fact]
    public async Task LostInitialAcknowledgmentRetainsTheCommittedOrderAndItsRecoveryIdentity()
    {
        var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(Scenario with { Faults = new(PlaceDispatchOutcomeUnknown: true) }, new Clock(), store);
        var broker = Broker(ledger);
        var prepared = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var order = Order("unknown");
        var identity = Identity(order, prepared.OwnerEpoch);
        await Assert.ThrowsAsync<SubmissionAcknowledgmentUnavailableException>(() => broker.SubmitAcknowledgedAsync(order, identity).AsTask());
        var restarted = Broker(new EmulatorLedger(Scenario, new Clock(), store));
        var recovery = await restarted.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, prepared.OwnerEpoch, prepared.CommitRevision, 1000));
        var found = Assert.Single(recovery.Orders);
        Assert.Equal(identity, found.Identity);
        Assert.Equal(order, found.Request with { Legs = order.Legs });
        Assert.Single(ledger.Journal, value => value.Kind == "Place");
    }

    [Fact]
    public async Task LimitsAndWrongFencesFailWithoutIssuingAReplacementEpoch()
    {
        var ledger = new EmulatorLedger(Scenario, new Clock());
        var broker = Broker(ledger);
        var prepared = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var order = Order("open");
        Assert.True((await broker.SubmitAcknowledgedAsync(order, Identity(order, prepared.OwnerEpoch))).AcceptedForProcessing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, 0, 1)).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000)).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, long.MaxValue, 1000)).AsTask());
        await Assert.ThrowsAsync<ArgumentException>(() => broker.CaptureSubmissionRecoveryAsync(new("wrong-account", 1, 0, 1000)).AsTask());
        var valid = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, 0, 1000));
        Assert.Equal(2, valid.OwnerEpoch);
    }

    [Fact]
    public async Task FrozenRecoveryCopiesCannotMutateBrokerOrderLegs()
    {
        var broker = Broker(new EmulatorLedger(Scenario, new Clock()));
        var first = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var order = Order("copy");
        Assert.True((await broker.SubmitAcknowledgedAsync(order, Identity(order, first.OwnerEpoch))).AcceptedForProcessing);
        var snapshot = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, 0, 1000));
        snapshot.Orders[0].Request.Legs[0] = snapshot.Orders[0].Request.Legs[0] with { SignedQuantity = 99 };
        var later = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 2, 0, 1000));
        Assert.Equal(1, later.Orders[0].Request.Legs[0].SignedQuantity);
    }

    [Fact]
    public async Task MissingJournalCoverageCannotProduceSuccessfulRecovery()
    {
        var store = new InMemoryEmulatorLedgerStore();
        store.Save(new(Scenario.StartingCash, 1, 1, [], [], [], [], [], IsolationScope: Scenario.IsolationScope, AccountAlias: Scenario.AccountAlias));
        var broker = Broker(new EmulatorLedger(Scenario, new Clock(), store));
        await Assert.ThrowsAsync<InvalidDataException>(() => broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000)).AsTask());
        Assert.Equal(0, store.Load()!.SubmissionOwnerEpoch);
    }

    [Fact]
    public async Task BrokerRefusalIsDefinitiveAndCreatesNoOrder()
    {
        var broker = Broker(new EmulatorLedger(Scenario, new Clock()));
        var first = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 0, 0, 1000));
        var invalid = Order("expired") with { ValidUntilUtc = Now.AddSeconds(-1) };
        var receipt = await broker.SubmitAcknowledgedAsync(invalid, Identity(invalid, first.OwnerEpoch));
        Assert.False(receipt.AcceptedForProcessing);
        var next = await broker.CaptureSubmissionRecoveryAsync(new(Scenario.AccountAlias, 1, 0, 1000));
        Assert.Empty(next.Orders);
        Assert.Single(next.Identities);
        Assert.Single(next.Receipts);
    }

    static ITradeBroker Broker(EmulatorLedger ledger) => new InteractiveBrokersEmulatorTradeBroker(
        new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
    static BrokerOrderRequest Order(string id, bool closing = false) => new(Scenario.AccountAlias,
        BrokerEnvironment.Emulator, id, Guid.NewGuid(), Guid.NewGuid(), BrokerOrderShape.FuturesOutright, closing,
        [new(Guid.NewGuid(), "ES-test", closing ? -1 : 1, null, null, null, 50m)],
        closing ? -110m : 100m, closing ? -110m : 100m, closing ? -110m : 100m, .25m, Now.AddMinutes(5),
        "isolated-approval", "isolated-reference", 1000m, 1000m);
    static BrokerSubmissionIdentity Identity(BrokerOrderRequest request, long epoch) => new(request.OperationId, epoch,
        "Emulator/recovery-test/ES/Daily", Guid.NewGuid(), Guid.NewGuid().ToString("N"), 1, 1, 1, 1, Guid.NewGuid(), 1);
    sealed class Clock : IEmulatorClock { public DateTime UtcNow => Now; }
    sealed class ReplyLosingStore : IEmulatorLedgerStore
    {
        internal readonly InMemoryEmulatorLedgerStore Inner = new();
        internal bool LoseNextReply;
        public EmulatorLedgerCheckpoint? Load() => Inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint)
        {
            Inner.Save(checkpoint);
            if (!LoseNextReply) return;
            LoseNextReply = false;
            throw new IOException("Injected durable-save reply loss.");
        }
    }
}
