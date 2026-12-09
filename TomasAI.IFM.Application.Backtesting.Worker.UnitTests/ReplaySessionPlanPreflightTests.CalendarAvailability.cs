using TomasAI.IFM.Application.Backtesting.Worker.Sessions;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed partial class ReplaySessionPlanPreflightTests
{
    [Fact]
    public async Task AfternoonAndLaterSessionPreflightAcceptOriginalUpdatesAlreadyAvailableAtEachStart()
    {
        using var f = new Fixture();
        var days = new[] { f.Slice(new(2026, 11, 4)), f.Slice(new(2026, 11, 5), 2) };
        for (var index = 0; index < days.Length; index++)
        {
            var slice = days[index]; var date = slice.Market.ValueDate;
            var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(17, 55), DateTimeKind.Utc));
            var available = f.CalendarFile(date, start.AddHours(-3));
            days[index] = slice with { Market = slice.Market with { BusinessStartUtc = start, AdditionalEconomicCalendars = [available] } };
            var archive = slice.Market.MarketArchives.Single(); var row = f.Decoder.Rows[archive.Path].Single();
            row.AvailableNs = (start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
            row.EventNs = row.AvailableNs - 2; row.ReceiveNs = row.AvailableNs - 1;
            f.Decoder.Rows[archive.Path] = [row];
        }
        var result = await f.Validate(f.Plan(days));
        Assert.Equal(2, result.Sessions.Count);
        Assert.All(result.Sessions, day => Assert.Equal(1, day.Quotes.ExecutableQuoteFrames));
        Assert.False(result.RuntimeHandoffQualified);
    }
}
