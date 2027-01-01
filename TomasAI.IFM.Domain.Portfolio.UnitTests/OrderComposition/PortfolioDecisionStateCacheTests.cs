using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.OrderComposition;

public sealed class PortfolioDecisionStateCacheTests
{
    [Fact]
    public void Resident_cache_keeps_same_portfolio_and_lower_revision_independent_between_runs()
    {
        var cache = new PortfolioDecisionStateCache();
        var now = DateTime.UtcNow;
        var first = Guid.NewGuid();
        var repeat = Guid.NewGuid();
        const int portfolio = 31337;
        PortfolioDecisionFinancialState Seed(long revision, decimal cash) => new(new FinancialBookConfiguration
        {
            PortfolioId = portfolio, Funds = [new() { FundId = 7, Reference = new() { ValidUntilUtc = now.AddMinutes(1) } }]
        }, revision, [new(7, cash, [])], now, now.AddSeconds(3), FinancialDecisionStateInvalidation.Current(portfolio));
        PortfolioDecisionFinancialState original;
        using (FinancialDecisionStateScope.Enter(first))
        {
            original = Seed(12, 101248);
            cache.Publish(original);
            FinancialDecisionStateInvalidation.Invalidate(portfolio);
            cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
        }
        using (FinancialDecisionStateScope.Enter(repeat))
        {
            cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
            FinancialDecisionStateInvalidation.Current(portfolio).Should().Be(1);
            var clean = Seed(1, 100000);
            cache.Publish(clean);
            cache.TryAcquire(portfolio, 7, now, out var actual).Should().BeTrue();
            actual.Should().BeSameAs(clean);
        }
        using (FinancialDecisionStateScope.Enter(first))
        {
            cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
            cache.Publish(original with { Generation = FinancialDecisionStateInvalidation.Current(portfolio) });
            cache.TryAcquire(portfolio, 7, now, out var actual).Should().BeTrue();
            actual!.FinancialRevision.Should().Be(12);
        }
        cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
        cache.RetireRun(first);
        FinancialDecisionStateInvalidation.RetireRun(first);
        using (FinancialDecisionStateScope.Enter(first))
            cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
        using (FinancialDecisionStateScope.Enter(repeat))
            cache.TryAcquire(portfolio, 7, now, out _).Should().BeTrue();
        cache.RetireRun(repeat);
        FinancialDecisionStateInvalidation.RetireRun(repeat);
    }

    [Fact]
    public void Nested_financial_scopes_restore_original_partition_and_reject_out_of_order_release()
    {
        var first = Guid.NewGuid();
        var repeat = Guid.NewGuid();
        using var outer = FinancialDecisionStateScope.Enter(first);
        var inner = FinancialDecisionStateScope.Enter(repeat);
        Action releaseOuter = () => outer.Dispose();
        releaseOuter.Should().Throw<InvalidOperationException>();
        FinancialDecisionStateScope.CurrentRunId.Should().Be(repeat);
        inner.Dispose();
        FinancialDecisionStateScope.CurrentRunId.Should().Be(first);
    }

    [Fact]
    public void Run_retirement_cannot_clear_the_continuing_account_partition()
    {
        Action cache = () => new PortfolioDecisionStateCache().RetireRun(Guid.Empty);
        Action invalidation = () => FinancialDecisionStateInvalidation.RetireRun(Guid.Empty);
        cache.Should().Throw<ArgumentException>();
        invalidation.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Ready_reads_do_not_load_and_mutation_invalidates_the_published_generation()
    {
        var cache = new PortfolioDecisionStateCache();
        var now = DateTime.UtcNow;
        var portfolio = Random.Shared.Next(100000, int.MaxValue);
        cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
        var state = new PortfolioDecisionFinancialState(new FinancialBookConfiguration
        {
            PortfolioId = portfolio, Funds = [new() { FundId = 7, Reference = new() { ValidUntilUtc = now.AddMinutes(1) } }]
        }, 12, [new(7, 10000, [])], now, now.AddSeconds(3), FinancialDecisionStateInvalidation.Current(portfolio));
        cache.Publish(state);
        cache.TryAcquire(portfolio, 7, now, out var ready).Should().BeTrue();
        ready.Should().BeSameAs(state);
        cache.TryAcquire(portfolio, 8, now, out _).Should().BeFalse();
        cache.TryAcquire(portfolio, 7, state.ValidUntilUtc, out _).Should().BeFalse();
        FinancialDecisionStateInvalidation.Invalidate(portfolio);
        cache.TryAcquire(portfolio, 7, now, out _).Should().BeFalse();
        var refreshed = state with { Generation = FinancialDecisionStateInvalidation.Current(portfolio), CapturedAtUtc = now.AddMilliseconds(1) };
        cache.Publish(refreshed);
        cache.Publish(state);
        cache.TryAcquire(portfolio, 7, now.AddMilliseconds(1), out ready).Should().BeTrue();
        ready.Should().BeSameAs(refreshed);
        cache.Publish(state with { FinancialRevision = 11 });
        cache.TryAcquire(portfolio, 7, now.AddMilliseconds(1), out ready).Should().BeTrue();
        ready!.FinancialRevision.Should().Be(12);
    }
}
