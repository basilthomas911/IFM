using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingChartCallerValidationTests
{
    [Theory]
    [InlineData("contract")][InlineData("cutoff")][InlineData("zero-limit")][InlineData("large-limit")]
    [InlineData("cursor-time")][InlineData("cursor-kind")][InlineData("cursor-identity")]
    public async Task CallerRejectsInvalidPageBeforeInvokingTheStorageOwner(string defect)
    {
        var store = Substitute.For<IMarketDataDbReadContext>();
        var reader = new BacktestingMarketChartProjectionReader(store);
        var context = new BacktestingChartReadContext(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            "ES20261218", new(2026, 11, 4), new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero));
        var limit = 2048; CommittedMarketChartCursor? cursor = null;
        switch (defect)
        {
            case "contract": context = context with { Contract = " " }; break;
            case "cutoff": context = context with { LogicalUtc = context.LogicalUtc.ToOffset(TimeSpan.FromHours(-5)) }; break;
            case "zero-limit": limit = 0; break;
            case "large-limit": limit = 2049; break;
            case "cursor-time": cursor = new(context.LogicalUtc.ToOffset(TimeSpan.FromHours(-5)), "price", "one"); break;
            case "cursor-kind": cursor = new(context.LogicalUtc, new('x', 33), "one"); break;
            case "cursor-identity": cursor = new(context.LogicalUtc, "price", new('x', 513)); break;
        }
        await Assert.ThrowsAsync<ArgumentException>(() => reader.ReadAsync(context, cursor, limit, default));
        Assert.Empty(store.ReceivedCalls());
    }
}
