using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.MarketOutlookSnapshot;

public sealed class EsOnlyMarketOutlookTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Explicit_disabled_vx_does_not_reuse_prior_value_or_report_missing_dependency(bool includesVx)
    {
        var state = new MarketOutlookInputState
        {
            EntityId = new("ES20270319", new(2027, 1, 4)),
            CurrentEsPrice = 7000,
            VixFuturesPrice = 25,
            VixFuturesSessionOpenPrice = 20
        };
        var result = MarketOutlookComposer.Compose(state, MarketOutlookRefreshTrigger.EsTrade,
            new DateTime(2027, 1, 4, 14, 35, 0, DateTimeKind.Utc), includesVx: includesVx);
        Assert.Equal(includesVx, result.VxEnabled);
        Assert.Equal(includesVx ? 25m : 0m, result.VixFuturesPrice);
        Assert.Equal(7000m, result.FuturesEodData.ClosePrice);
        Assert.DoesNotContain("VX price", result.MissingInputs, StringComparison.Ordinal);
        Assert.Equal(25m, state.VixFuturesPrice);
        if (!includesVx) Assert.Equal(MarketOutlookInputAvailability.Unavailable, result.VxAvailability);
    }
}
