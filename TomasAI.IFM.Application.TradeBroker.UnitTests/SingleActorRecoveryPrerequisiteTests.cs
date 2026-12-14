using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using Xunit;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

/// <summary>Qualifies the existing recovery boundary, not a replacement broker lifecycle.</summary>
public sealed class SingleActorRecoveryPrerequisiteTests
{
    [Fact]
    public async Task FlatAccountAndResumedObservationsDoNotRecoverAlreadyPublishedClosedOrders()
    {
        var clock = new Clock();
        var store = new InMemoryEmulatorLedgerStore();
        var scenario = new EmulatorScenario("single-actor-prerequisite", "USD", 1_000_000m, .65m,
            TimeSpan.FromSeconds(2));
        var ledger = new EmulatorLedger(scenario, clock, store);
        var broker = Broker(ledger);
        var opening = Order(clock, "open", false);
        var closing = Order(clock, "close", true);
        Assert.Equal(BrokerDispatchOutcome.AcceptedForDispatch, (await broker.PlaceAsync(opening)).Outcome);
        Assert.True(ledger.TryMatch(opening.BrokerOrderId,
            [new EmulatorQuote("ES-test", 99m, 100m, 10, 10, clock.UtcNow, 1, 1)]));
        Assert.Equal(BrokerDispatchOutcome.AcceptedForDispatch, (await broker.PlaceAsync(closing)).Outcome);
        Assert.True(ledger.TryMatch(closing.BrokerOrderId,
            [new EmulatorQuote("ES-test", 110m, 111m, 10, 10, clock.UtcNow, 1, 2)]));

        // The normal observation owner has already published these facts. Reading its resume
        // stream later is not an account-wide history query, even though the ledger retains history.
        foreach (var fact in store.Load()!.Observations.Where(value => value.Kind != FrameworkObservationKind.AccountSnapshot))
            ledger.AcknowledgeOrderObservation(fact.ObservationId);

        var restarted = Broker(new EmulatorLedger(scenario, clock, store));
        var account = await restarted.GetAccountSnapshotAsync();
        Assert.True(account.Complete);
        Assert.Empty(account.Positions);
        Assert.True(restarted.HasRecoverableOrderObservations);
        var historyWhenIdKnown = await restarted.ReconcileOrderAsync(opening.BrokerOrderId);
        Assert.Contains(historyWhenIdKnown, value => value.Kind == BrokerObservationKind.Execution);
        Assert.Contains(await restarted.ReconcileOrderAsync(closing.BrokerOrderId),
            value => value.Kind == BrokerObservationKind.Execution);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        await using var observations = restarted.ObserveOrdersAsync(cancellation.Token).GetAsyncEnumerator();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await observations.MoveNextAsync());
        // No history was deleted or rewritten: recovery remains possible with the IDs, but
        // neither a flat account nor the resume cursor supplies IDs lost from an unflushed risk tail.
        Assert.Equal(historyWhenIdKnown, await restarted.ReconcileOrderAsync(opening.BrokerOrderId));
    }

    static ITradeBroker Broker(EmulatorLedger ledger) => new InteractiveBrokersEmulatorTradeBroker(
        new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));

    static BrokerOrderRequest Order(Clock clock, string id, bool closing) => new(
        "single-actor-prerequisite", BrokerEnvironment.Emulator, id, Guid.NewGuid(), Guid.NewGuid(),
        BrokerOrderShape.FuturesOutright, closing,
        [new BrokerOrderLeg(Guid.NewGuid(), "ES-test", closing ? -1 : 1, null, null, null, 50m)],
        closing ? -110m : 100m, closing ? -110m : 100m, closing ? -110m : 100m,
        .25m, clock.UtcNow.AddMinutes(5), "isolated-test-approval", "isolated-test-reference", 1000m, 1000m);

    sealed class Clock : IEmulatorClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 11, 15, 0, 0, DateTimeKind.Utc);
    }
}
