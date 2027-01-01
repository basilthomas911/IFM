using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Pure order-history selection only; records are synthetic and no orders execute.</summary>
public sealed class EsDailyV29CloseCorrelationTests
{
    static BrokerRecoveredSubmission Close(int trade, int id, bool cancelled = false)
    {
        var at = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc); var operation = Guid.NewGuid();
        return new(new("V29.Pure", BrokerEnvironment.Emulator, "order/" + id, operation,
            Guid.NewGuid(), BrokerOrderShape.FuturesOutright, true, [], 0, 0, 0, .25m,
            at.AddHours(1), "fixture", "fixture", 50000, 1750),
            new(operation, 1, "V29.Pure", Guid.NewGuid(), "V29.Pure", 100, 200, id, trade, Guid.NewGuid(), 1),
            1, 0, false, cancelled);
    }

    [Fact]
    public void Previous_positions_close_cannot_be_the_current_open_positions_pending_close()
    {
        var previous = Close(10, 1);
        Assert.Null(EsDailyWavePositionCoverage.MatchingClose([previous], 11));
        Assert.Null(EsDailyWavePositionCoverage.MatchingClose([previous], null));
    }

    [Fact]
    public void Current_trade_close_is_selected_even_with_newer_unrelated_or_cancelled_history()
    {
        var current = Close(11, 2); var previous = Close(10, 1); var cancelled = Close(11, 3, true);
        Assert.Same(current, EsDailyWavePositionCoverage.MatchingClose([current, previous, cancelled], 11));
    }
}
