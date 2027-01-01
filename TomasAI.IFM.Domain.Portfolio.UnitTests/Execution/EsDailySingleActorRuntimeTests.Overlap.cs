using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed partial class EsDailySingleActorRuntimeTests
{
    // Real actor/emulator calls; standing authority and exposure adoption are controlled component inputs.
    [Theory]
    [InlineData(EsDailyExecutionPolicy.MorningBull, EsDailyExecutionPolicy.AfternoonBullFade)]
    [InlineData(EsDailyExecutionPolicy.MorningBull, EsDailyExecutionPolicy.AfternoonBearExtension)]
    [InlineData(EsDailyExecutionPolicy.MorningBear, EsDailyExecutionPolicy.AfternoonBullFade)]
    [InlineData(EsDailyExecutionPolicy.MorningBear, EsDailyExecutionPolicy.AfternoonBearExtension)]
    public async Task AfternoonOpeningCannotNetOrAccumulateMorningPositionAndOriginalCloseStillFlattens(
        EsDailyExecutionPolicy morning, EsDailyExecutionPolicy afternoon)
    {
        var ledger = new EmulatorLedger(new("test", "USD", 1_000_000m, .65m, TimeSpan.FromSeconds(2)), new Clock());
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(
            new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger));
        await broker.CaptureSubmissionRecoveryAsync(new("test", 0, 0, 1000));
        await using var fixture = await RuntimeFixture.Create(actualBroker: broker, initialAccountCash: 1_000_000m);
        var direction = morning == EsDailyExecutionPolicy.MorningBull ? 1 : -1;
        var opening = fixture.Open();
        opening = opening with { Proposal = opening.Proposal! with { Strategy = morning, SignedQuantity = direction } };
        var opened = await fixture.Actor.TryExecute(opening);
        Assert.Equal("Accepted", opened.Outcome);
        var originalHold = Assert.Single(fixture.Actor.OwnedState.Holds.Values);
        Assert.Equal(opening.Proposal.IntentId, originalHold.IntentId);

        await RejectAfternoon("PendingOrUnresolvedSubmission", 1);
        Assert.True(ledger.TryMatch(opened.BrokerOrderId,
            [new("ES-test", 100m, 100m, 10, 10, EsDailyExecutionStateTests.Fixture.Now, 1, 1)]));
        var account = await broker.GetAccountSnapshotAsync();
        Assert.Equal(direction, Assert.Single(account.Positions).SignedQuantity);
        var generation = Guid.NewGuid();
        var observed = fixture.Values.Exposure(account.SourceSequence, [opening.Proposal.IntentId]);
        observed = observed with { Evidence = observed.Evidence! with { SignedPosition = direction,
            TradeId = originalHold.TradeId, PositionGeneration = generation, Contract = "ES-test",
            ConfirmedCash = account.CashBalance } };
        Assert.True(fixture.Actor.ApplyPreparedControl(observed, fixture.permit).Success);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        await RejectAfternoon("OneContractCapacityExceeded", account.SourceSequence);
        Assert.Equal(originalHold.TradeId, fixture.Actor.OwnedState.Exposure!.TradeId);
        Assert.Equal(generation, fixture.Actor.OwnedState.Exposure.PositionGeneration);

        var exitPrice = 100m + direction;
        var proposal = fixture.Values.Proposal() with { Strategy = morning, SignedQuantity = -direction,
            ExistingTradeId = originalHold.TradeId, PositionGeneration = generation,
            SnapshotRevision = account.SourceSequence, LimitPrice = exitPrice };
        var close = new SubmitEsDailyClosingCommand { CommandId = Guid.NewGuid(), EntityId = opening.EntityId,
            Subject = opening.Subject with { Verb = SubmitEsDailyClosingCommand.Verb },
            OwnerGeneration = opening.OwnerGeneration, Proposal = proposal };
        var closed = await fixture.Actor.TryExecute(close);
        Assert.Equal("Accepted", closed.Outcome);
        Assert.Equal(originalHold.TradeId, Assert.Single(fixture.Actor.OwnedState.Holds.Values).TradeId);
        Assert.True(ledger.TryMatch(closed.BrokerOrderId,
            [new("ES-test", exitPrice, exitPrice, 10, 10, EsDailyExecutionStateTests.Fixture.Now, 1, 2)]));
        var flat = await broker.GetAccountSnapshotAsync();
        Assert.Empty(flat.Positions);
        Assert.Equal(1_000_048.70m, flat.CashBalance); // One ES point ($50), less two $.65 commissions.
        var terminal = fixture.Values.Exposure(flat.SourceSequence, [proposal.IntentId]);
        terminal = terminal with { Evidence = terminal.Evidence! with { ConfirmedCash = flat.CashBalance } };
        Assert.True(fixture.Actor.ApplyPreparedControl(terminal, fixture.permit).Success);
        Assert.Empty(fixture.Actor.OwnedState.Holds);
        Assert.Equal(0, fixture.Actor.OwnedState.Exposure!.SignedPosition);
        Assert.Equal(flat.CashBalance, fixture.Actor.OwnedState.Exposure.ConfirmedCash);
        Assert.Equal(2, fixture.Actor.OwnedState.Consumed.Count);
        Assert.Equal(1, fixture.OpeningIds.Consumed);
        Assert.Equal(1, fixture.ClosingIds.Consumed);
        Assert.Equal(1, fixture.TradeIds.Consumed);
        var recovered = await broker.CaptureSubmissionRecoveryAsync(new("test", 1, 0, 1000));
        Assert.Equal(2, recovered.Orders.Length);
        var entryOrder = Assert.Single(recovered.Orders, order => !order.Request.IsClosing);
        var exitOrder = Assert.Single(recovered.Orders, order => order.Request.IsClosing);
        Assert.Equal(opened.BrokerOrderId, entryOrder.Request.BrokerOrderId);
        Assert.Equal(closed.BrokerOrderId, exitOrder.Request.BrokerOrderId);
        Assert.Equal(originalHold.TradeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            entryOrder.Request.BrokerOrderId.Split('/')[^1]);
        Assert.Equal(entryOrder.Request.BrokerOrderId.Split('/')[^1], exitOrder.Request.BrokerOrderId.Split('/')[^1]);
        Assert.Equal(opening.Proposal.IntentId, entryOrder.Request.OperationId);
        Assert.Equal(proposal.IntentId, exitOrder.Request.OperationId);
        Assert.Equal(direction, Assert.Single(entryOrder.Request.Legs).SignedQuantity);
        Assert.Equal(-direction, Assert.Single(exitOrder.Request.Legs).SignedQuantity);
        Assert.All(recovered.Orders, order => { Assert.True(order.Filled); Assert.Equal(1, order.FilledUnits); });
        Assert.Equal(2, ledger.Journal.Count(item => item.Kind == "Place"));
        Assert.Equal(2, ledger.Journal.Count(item => item.Kind == "Execution"));
        Assert.Equal(2, ledger.Journal.Count(item => item.Kind == "Commission"));

        async Task RejectAfternoon(string category, long revision)
        {
            var before = await broker.GetAccountSnapshotAsync();
            var journal = ledger.Journal.ToArray();
            var stateRevision = fixture.Actor.StateRevision;
            var holds = fixture.Actor.OwnedState.Holds.ToArray();
            var consumed = fixture.Actor.OwnedState.Consumed.ToArray();
            var attempt = fixture.Open();
            attempt = attempt with { Proposal = attempt.Proposal! with { Strategy = afternoon,
                SignedQuantity = -1, SnapshotRevision = revision } };
            var rejected = await fixture.Actor.TryExecute(attempt);
            Assert.Equal("Rejected", rejected.Outcome);
            Assert.Equal(category, rejected.Category);
            Assert.Empty(rejected.BrokerOrderId);
            Assert.Equal(stateRevision, fixture.Actor.StateRevision);
            Assert.Equal(holds, fixture.Actor.OwnedState.Holds.ToArray());
            Assert.Equal(consumed, fixture.Actor.OwnedState.Consumed.ToArray());
            Assert.Equal(1, fixture.OpeningIds.Consumed);
            Assert.Equal(0, fixture.ClosingIds.Consumed);
            Assert.Equal(1, fixture.TradeIds.Consumed);
            Assert.Equal(journal, ledger.Journal.ToArray());
            var after = await broker.GetAccountSnapshotAsync();
            Assert.Equal(before.SourceSequence, after.SourceSequence);
            Assert.Equal(before.CashBalance, after.CashBalance);
            Assert.Equal(before.Positions, after.Positions);
        }
    }
}
