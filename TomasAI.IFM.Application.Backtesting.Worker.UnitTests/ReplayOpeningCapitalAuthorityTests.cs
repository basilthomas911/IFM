using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayOpeningCapitalAuthorityTests
{
    [Fact]
    public void OpeningCapitalRequiresTheExactFrozenRunSourceAndNeverGrantsSpendingQualification()
    {
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        var grant = new ReplayOpeningCapitalGrant(101, 201, 701, "synthetic-backtesting-account", "USD", 50_000,
            new(2026, 11, 4), Guid.NewGuid(), Guid.NewGuid(), new('a', 64));
        var policy = new ReplayOpeningCapitalAuthority(clock, barrier, grant);
        var request = Substitute.For<IFinancialRequest>();
        request.OperationId.Returns(grant.OperationId); request.PortfolioId.Returns(grant.PortfolioId);
        var book = new FinancialBookConfiguration { BookId = grant.BookId, PortfolioId = grant.PortfolioId,
            Currency = grant.Currency, Environment = "Emulator", ExecutionAccountReference = grant.AccountAlias,
            Funds = [new() { FundId = grant.FundId, CanSpend = false }] };
        var item = new LedgerPostingRequest { BookId = grant.BookId, FundId = grant.FundId,
            Currency = grant.Currency, Amount = grant.Amount, ValueDate = grant.ValueDate, AccountingDate = grant.ValueDate,
            TransactionKind = LedgerTransactionKind.OpeningBalance,
            Source = new() { System = ReplayOpeningCapitalAuthority.SourceSystem,
                SourceEntityId = $"{clock.Identity.RunId:N}/{clock.Identity.Generation}",
                SourceEventId = grant.SourceEventId, SourceContentHash = grant.FrozenInputSha256 } };
        Assert.False(policy.Allows(request, book, item));
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root))
        {
            Assert.False(policy.Allows(request, book, item)); // Missing immutable message origin.
            MessageOrigins.ForPublication(request, clock);
            Assert.True(policy.Allows(request, book, item));
            LedgerPostingRequest[] changed = [item with { Amount = 1 }, item with { FundId = 702 },
                item with { Currency = "CAD" }, item with { BookId = 202 }, item with { ValueDate = grant.ValueDate.AddDays(1) },
                item with { TransactionKind = LedgerTransactionKind.DepositConfirmed },
                item with { Source = item.Source with { System = "DevelopmentOpeningCapital" } },
                item with { Source = item.Source with { SourceContentHash = new('b', 64) } },
                item with { Source = item.Source with { SourceEntityId = "another-run" } },
                item with { Source = item.Source with { SourceEventId = Guid.NewGuid() } },
                item with { Source = item.Source with { TradeId = 1 } }, item with { CapacityReservationId = Guid.NewGuid() }];
            Assert.All(changed, posting => Assert.False(policy.Allows(request, book, posting)));
            Assert.False(policy.Allows(request, book with { Environment = "Live" }, item));
            Assert.False(policy.Allows(request, book with { ExecutionAccountReference = "other-account" }, item));
            request.OperationId.Returns(Guid.NewGuid()); Assert.False(policy.Allows(request, book, item));
            Assert.False(book.MigrationQualified); Assert.False(book.DevelopmentQualificationsExempt);
            Assert.False(book.Funds[0].CanSpend);
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.False(policy.Allows(request, book, item));
    }
}
