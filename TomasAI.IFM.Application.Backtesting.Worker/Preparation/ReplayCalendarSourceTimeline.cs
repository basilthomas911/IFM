using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Original publication availability, independent of the chosen replay
/// window. Header inspection does not admit future event payloads to actors.</summary>
public static class ReplayCalendarSourceTimeline
{
    public sealed record Version(ReplayLocalFile Source, DateTimeOffset AsOfUtc);

    public static async Task<IReadOnlyList<Version>> ReadAsync(IReadOnlyList<ReplayLocalFile> sources,
        int maximum, CancellationToken token)
    {
        if (sources.Count < 1 || sources.Count > maximum
            || sources.Select(value => value.Sha256).Distinct(StringComparer.Ordinal).Count() != sources.Count)
            throw new InvalidDataException("BACKTEST.CALENDAR_UPDATES.BOUNDED_DISTINCT_SOURCES_REQUIRED");
        List<Version> result = [];
        DateTimeOffset? previous = null;
        foreach (var source in sources)
        {
            if (source.Bytes > 4 * 1024 * 1024) throw new InvalidDataException("REPLAY.CALENDAR.ARCHIVE_TOO_LARGE");
            await using var lease = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, token).ConfigureAwait(false);
            using var header = await JsonDocument.ParseAsync(lease.Input, cancellationToken: token).ConfigureAwait(false);
            var at = header.RootElement.GetProperty("AsOfUtc").GetDateTimeOffset();
            if (header.RootElement.GetProperty("Version").GetInt32() != 1
                || header.RootElement.GetProperty("Kind").GetString() != "OriginalAcceptedEconomicCalendarEvents"
                || at.Offset != TimeSpan.Zero || previous >= at)
                throw new InvalidDataException("BACKTEST.CALENDAR_UPDATES.CAUSAL_ORDER_REQUIRED");
            previous = at;
            result.Add(new(source, at));
        }
        return result;
    }
}
