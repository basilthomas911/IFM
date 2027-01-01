using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Shared.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared.QueryParameters;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayCalendarReadbackProbe
{
    public static async Task<object> VerifyAsync(ReplayApplicationSession session,ReplayReferenceDataPackage package,CancellationToken token)
    {
        var cut=session.Clock.GetUtcNow();
        var expected=await session.Services.GetRequiredService<IEconomicCalendar>()
            .GetAsync(package.Calendar.FromInclusive,package.Calendar.ToInclusive,cancellationToken:token).ConfigureAwait(false);
        if(expected.Count==0)throw new InvalidOperationException("HARNESS.RUNTIME.CALENDAR_SOURCE_EMPTY");
        var persisted=new List<EconomicCalendarReadModel>();
        var store=session.Services.GetRequiredService<IDbContextFactory>().MarketDataDb;
        foreach(var country in expected.Select(item=>item.CountryCode).Distinct(StringComparer.Ordinal))
            persisted.AddRange(await store.GetEconomicCalendarsAsync(new EconomicCalendarDateRange(
                package.Calendar.FromInclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc),
                package.Calendar.ToInclusive.ToDateTime(TimeOnly.MaxValue,DateTimeKind.Utc),country),token).ConfigureAwait(false));
        foreach(var item in expected)
        {
            var row=persisted.SingleOrDefault(value=>value.EventDate==item.EventTimeUtc.UtcDateTime&&value.CountryCode==item.CountryCode&&value.EventName==item.EventName);
            if(row is null||row.CreatedOn>cut.UtcDateTime||row.Actual!=item.Actual||row.Forecast!=item.Forecast||row.Prior!=item.Previous
                ||item.EventTimeUtc>cut&&!string.IsNullOrWhiteSpace(row.Actual))
                throw new InvalidOperationException("HARNESS.RUNTIME.CALENDAR_PROJECTED_ASOF_IDENTITY_MISMATCH");
        }
        return new{ExpectedRecords=expected.Count,MatchedPersistedRecords=expected.Count,LogicalCutUtc=cut,
            OriginalIdentitiesAndValuesMatched=true,CreatedOnVisibleAtCut=true,FutureActualValuesAbsent=true};
    }
}
