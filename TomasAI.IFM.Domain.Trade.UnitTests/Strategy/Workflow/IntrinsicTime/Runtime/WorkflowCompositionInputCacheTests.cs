using FluentAssertions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class WorkflowCompositionInputCacheTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closed_session_preparation_uses_qualified_catalog_without_live_attachment_and_refreshes_its_metadata_budget(bool legacyMirror)
    {
        var at = new DateTime(2026,11,28,17,0,0,DateTimeKind.Utc);
        var clock = new MutableClock(at);
        var command = await CompositionFixture.Command(atUtc: at);
        var market = Substitute.For<IMarketDataApi>();
        var routes = Substitute.For<ICompositionRoutePlanStore>();
        var front = Definition("ESZ6", new(2026,12,18));
        if (legacyMirror)
            market.TryGetOnTheRunFuturesContract("ES",out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => {
                call[1]=front with { SchemaVersion=0,DefinitionDigest=null,TickSize=null }; return true; });
        var back = Definition("ESH7", new(2027,3,19));
        var saturday = new DateOnly(2026,11,28);
        market.PrepareSessionAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([
            back, Definition("EXPIRED", new(2026,9,18)), Definition("VX", new(2026,12,18)) with { Symbol="VX" }, front]);
        var cache = new WorkflowCompositionInputCache(market, routes, new DatasetWorkerAdmissionRegistry(), clock);
        await cache.PrepareAsync(command.SelectionBinding, default);
        await routes.Received(1).SaveAsync(Arg.Is<CompositionRoutePlan>(plan => plan.Futures.Length == 2
            && plan.Futures[0].ContractId == front.ContractId && plan.Futures[1].ContractId == back.ContractId), Arg.Any<CancellationToken>());
        await cache.PrepareAsync(command.SelectionBinding, default);
        await market.Received(1).PrepareSessionAsync(saturday, Arg.Any<CancellationToken>());
        var capture = await cache.CaptureAsync(command.WorkflowView with { DecisionRuntimeVersion=1 }, saturday);
        Assert.Equal("Recovering", capture.Failure?.Code);
        Assert.Null(capture.Preparation);

        clock.At = at.AddSeconds(31);
        await cache.PrepareAsync(command.SelectionBinding, default);
        await market.Received(2).PrepareSessionAsync(saturday, Arg.Any<CancellationToken>());
        clock.At = new(2026,11,29,23,1,0,DateTimeKind.Utc);
        await cache.PrepareAsync(command.SelectionBinding, default);
        await market.Received(1).PrepareSessionAsync(new(2026,11,30), Arg.Any<CancellationToken>());
        Assert.DoesNotContain(market.ReceivedCalls(), call => call.GetMethodInfo().Name.StartsWith("Start",StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("dataset")]
    [InlineData("digest")]
    [InlineData("tick")]
    [InlineData("expired")]
    public async Task Catalog_fallback_rejects_unqualified_metadata_instead_of_publishing_an_executable_route(string invalid)
    {
        var at = new DateTime(2026,11,28,17,0,0,DateTimeKind.Utc);
        var command = await CompositionFixture.Command(atUtc: at);
        var market = Substitute.For<IMarketDataApi>();
        var routes = Substitute.For<ICompositionRoutePlanStore>();
        var definition = Definition("ESZ6",new(2026,12,18));
        definition = invalid switch {
            "schema" => definition with { SchemaVersion=0 },
            "dataset" => definition with { Dataset="OTHER" },
            "digest" => definition with { DefinitionDigest="" },
            "tick" => definition with { TickSize=0 },
            _ => definition with { LastTradeDate=new(2026,9,18) }
        };
        market.PrepareSessionAsync(Arg.Any<DateOnly>(),Arg.Any<CancellationToken>()).Returns([definition]);
        var cache = new WorkflowCompositionInputCache(market,routes,new DatasetWorkerAdmissionRegistry(),new FixedClock(at));
        var failure = await Assert.ThrowsAsync<CompositionMarketSourceException>(() => cache.PrepareAsync(command.SelectionBinding,default));
        Assert.Equal("OC.INPUT.FUTURE_METADATA_NOT_READY",failure.Code);
        Assert.Empty(routes.ReceivedCalls());
    }

    static FuturesContractV3ReadModel Definition(string contract,DateOnly expiry) => new() {
        ContractId=contract,Symbol="ES",LocalSymbol=contract,Exchange="CME",Currency="USD",Dataset="GLBX.MDP3",SchemaVersion=1,
        LastTradeDate=expiry,LastTradingUtc=new(expiry.ToDateTime(new TimeOnly(14,30),DateTimeKind.Utc)),
        MultiplierValue=50,TickSize=.25m,DefinitionDigest=new('a',64) };
    sealed class MutableClock(DateTime at) : TimeProvider
    {
        public DateTime At { get; set; } = at;
        public override DateTimeOffset GetUtcNow() => new(At);
    }

    [Theory]
    [InlineData(0, -200, 0, null)]
    [InlineData(2000, 1250, 0, null)]
    [InlineData(2000, 2000, 0, null)]
    [InlineData(0, 1, 0, "InvalidQuote")]
    [InlineData(2000, 2001, 0, "InvalidQuote")]
    [InlineData(2000, 1250, 1, "InvalidQuote")]
    [InlineData(2000, 1250, -1001, "StaleData")]
    public async Task Ready_exact_futures_capture_uses_only_hot_prices_and_keeps_original_quote_times(int allowance, int eventOffset, int receiptOffset, string? failure)
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var command = await CompositionFixture.Command(atUtc: at);
        var market = Substitute.For<IMarketDataApi>();
        var store = Substitute.For<ICompositionRoutePlanStore>();
        var admissions = new DatasetWorkerAdmissionRegistry();
        var identity = new DatasetWorkerAdmission("GLBX.MDP3", DateOnly.FromDateTime(at), Guid.NewGuid(), Guid.NewGuid(), 1);
        admissions.Admit(identity);
        var definition = new FuturesContractV3ReadModel { ContractId = "ESZ6", Symbol = "ES", LocalSymbol = "ESZ6", Exchange = "CME", Currency = "USD",
            Dataset = "GLBX.MDP3", SchemaVersion = 1, LastTradeDate = DateOnly.FromDateTime(at.AddDays(90)),
            LastTradingUtc = new(at.AddDays(90)), MultiplierValue = 50, TickSize = .25m, DefinitionDigest = new('a', 64) };
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => { call[1] = definition; return true; });
        var observed = new DateTimeOffset(at.AddMilliseconds(eventOffset));
        var quote = new FuturesMarketQuoteSnapshot(5000m, 10, 5000.25m, 10, 1, 1, 45, observed, observed.AddTicks(1))
        { LocalReceivedAtUtc = new(at.AddMilliseconds(receiptOffset)) };
        var price = new FuturesMarketPriceSnapshot("ESZ6", 123, 1,
            TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures, identity.ValueDate, quote, null);
        market.TryGetLastTickPrice("ESZ6", out Arg.Any<FuturesMarketPriceSnapshot>()).Returns(call => { call[1] = price; return true; });
        market.GetFuturesMarketHealth("ESZ6").Returns(new FuturesMarketHealthSnapshot(true, true,
            $"{identity.Dataset}|{identity.WorkerInstanceId:N}|{identity.GenerationId:N}|1", identity.ValueDate, new(at), 45));
        store.SaveAsync(Arg.Any<CompositionRoutePlan>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var cache = new WorkflowCompositionInputCache(market, store, admissions, new FixedClock(at), new PricingSourceClockPolicy(allowance));
        await cache.PrepareAsync(command.SelectionBinding, default);
        await store.Received(1).SaveAsync(Arg.Any<CompositionRoutePlan>(), Arg.Any<CancellationToken>());
        store.ClearReceivedCalls(); market.ClearReceivedCalls();
        var view = command.WorkflowView with { DecisionRuntimeVersion = 1 };
        var result = await cache.CaptureAsync(view, identity.ValueDate);
        if(failure is not null){ Assert.Equal(failure,result.Failure?.Code); Assert.Null(result.Preparation); return; }
        result.Failure.Should().BeNull();
        Assert.Equal(allowance,result.Preparation!.Request.MaximumSourceClockLeadMilliseconds);
        Assert.Equal(allowance,result.Preparation.Snapshot.MaximumSourceClockLeadMilliseconds);
        Assert.True(result.Preparation.Snapshot.ValidUntilUtc <= quote.LocalReceivedAtUtc.AddMilliseconds(1000));
        var captured = result.Preparation!.Snapshot.Instruments.Should().ContainSingle().Subject.Instrument.Quote!;
        captured.EventAtUtc.Should().Be(observed);
        captured.ReceivedAtUtc.Should().Be(quote.LocalReceivedAtUtc);
        captured.GenerationId.Should().Be(identity.GenerationId);
        (await cache.CaptureAsync(view, identity.ValueDate)).Should().BeSameAs(result);
        store.ReceivedCalls().Should().BeEmpty();
        market.ReceivedCalls().Should().OnlyContain(call => call.GetMethodInfo().Name == "TryGetLastTickPrice" || call.GetMethodInfo().Name == "GetFuturesMarketHealth");
        market.ReceivedCalls().Should().HaveCount(2);
    }

    [Fact]
    public async Task Missing_inputs_do_not_load_wait_or_recapture_after_configuration_is_published()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var command = await CompositionFixture.Command(atUtc: at);
        var market = Substitute.For<IMarketDataApi>();
        market.PrepareSessionAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<FuturesContractV3ReadModel>());
        var store = Substitute.For<ICompositionRoutePlanStore>();
        var cache = new WorkflowCompositionInputCache(market, store, new DatasetWorkerAdmissionRegistry(), new FixedClock(at));
        var view = command.WorkflowView with { DecisionRuntimeVersion = 1 };
        var first = await cache.CaptureAsync(view, DateOnly.FromDateTime(at));
        first.Failure!.Code.Should().Be("OC.CONFIG.CACHE_NOT_READY");
        market.ReceivedCalls().Should().BeEmpty();
        await FluentActions.Awaiting(() => cache.PrepareAsync(command.SelectionBinding, default))
            .Should().ThrowAsync<CompositionMarketSourceException>().WithMessage("OC.INPUT.FUTURE_METADATA_NOT_READY");
        market.ClearReceivedCalls();
        var replay = await cache.CaptureAsync(view, DateOnly.FromDateTime(at));
        replay.Should().BeSameAs(first);
        replay.Preparation.Should().BeNull();
        market.ReceivedCalls().Should().BeEmpty();
        store.ReceivedCalls().Should().BeEmpty();
        // A later workflow can observe the prepared policy, but an unqualified universe still cannot fall back to I/O.
        var later = await cache.CaptureAsync(view with { WorkflowId = new(Guid.NewGuid()) }, DateOnly.FromDateTime(at));
        later.Failure!.Code.Should().Be("OC.CONFIG.CACHE_NOT_READY");
        market.ReceivedCalls().Should().BeEmpty();
        store.ReceivedCalls().Should().BeEmpty();
    }

    sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
}
