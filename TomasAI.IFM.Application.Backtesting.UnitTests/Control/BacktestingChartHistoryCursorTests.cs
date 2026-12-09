using System.Text;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingChartHistoryCursorTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"runId\":12}")]
    [InlineData("{\"runId\":\"not-a-guid\"}")]
    [InlineData("{\"runId\":\"11111111-1111-1111-1111-111111111111\",\"generation\":\"bad\"}")]
    public void MalformedClientJsonIsAnArgumentFailureRatherThanAnInternalError(string json)
        => Assert.Throws<ArgumentException>(() => BacktestingChartHistoryCursor.Decode(Convert.ToBase64String(Encoding.UTF8.GetBytes(json))));
}
