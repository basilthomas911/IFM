using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayFuturesUniverseTests
{
    sealed class EndSink : IReplayPublicationSink
    {
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
            ReplayCausalBarrier.Work frame, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Reference_discovery_keeps_ES_and_both_VX_contracts_distinct_without_inventing_readiness()
    {
        var at = DateTimeOffset.Parse("2026-11-04T14:30:00Z"); var date = new DateOnly(2026, 11, 4);
        var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        using var market = new ReplayMarketState(clock, barrier, date,
            [new("ES20261218", 1, 1, MarketDataLane.FuturesGlbx), new("VX20261118", 2, 2, MarketDataLane.FuturesXcbf),
                new("VX20261216", 3, 2, MarketDataLane.FuturesXcbf)], new EndSink());
        var es = Contract("ES20261218", "ES", "GLBX.MDP3", new(2026, 12, 18), true, 50, .25m);
        var front = Contract("VX20261118", "VX", "XCBF.PITCH", new(2026, 11, 18), true, 1000, .05m);
        var back = Contract("VX20261216", "VX", "XCBF.PITCH", new(2026, 12, 16), false, 1000, .05m);
        await using var api = new ReplayFuturesApplicationServices(new Dictionary<string, FuturesContractV3ReadModel> {
            [es.ContractId] = es, [front.ContractId] = front, [back.ContractId] = back },
            new Dictionary<string, uint> { [es.ContractId] = 1, [front.ContractId] = 2, [back.ContractId] = 3 }, market, clock, date, TimeSpan.FromSeconds(2));
        Assert.True(api.TryGetOnTheRunFuturesContract("ES", out var currentEs)); Assert.Equal(es, currentEs);
        Assert.True(api.TryGetOnTheRunFuturesContract("VX", out var currentVx)); Assert.Equal(front, currentVx);
        Assert.True(api.TryGetFuturesTermStructureContracts("VX", out var curve));
        Assert.Equal(front.ContractId, curve.Front.ContractId); Assert.Equal(back.ContractId, curve.Back.ContractId);
        Assert.False(api.TryGetFuturesTermStructureContracts("ES", out _));
        Assert.False(api.GetFuturesMarketHealth(es.ContractId).Healthy);
        Assert.False(api.GetFuturesMarketHealth(front.ContractId).Healthy);
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => api.StartAsync(date));
    }

    static FuturesContractV3ReadModel Contract(string id, string symbol, string dataset, DateOnly expiry, bool current, decimal multiplier, decimal tick)
        => new() { ContractId = id, Symbol = symbol, Dataset = dataset, LastTradeDate = expiry, OnTheRun = current,
            Currency = "USD", Multiplier = multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture),
            MultiplierValue = multiplier, TickSize = tick, SchemaVersion = 1, EvidenceId = new string('a', 64) };
}
