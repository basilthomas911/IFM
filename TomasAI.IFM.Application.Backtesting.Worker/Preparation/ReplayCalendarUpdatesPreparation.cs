using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Admits later original reference versions only at their frozen
/// availability time. Preparing the schedule reads the immutable header only;
/// no future calendar payload reaches actors or pricing before its due frame.</summary>
public sealed class ReplayCalendarUpdatesPreparation(IReadOnlyList<ReplayLocalFile> sources, ReplayTimeProvider clock,
    ReplayCausalBarrier barrier, IReplayBusinessScheduler scheduler, IMarketSessionCalendar calendar,
    IActorService actors, IDownloadLogCommandApi downloads) : IApplicationStartupPreparation, IDisposable
{
    readonly ReplayLocalFile[] sourceFiles = sources.ToArray();
    readonly Dictionary<string, IDisposable> registrations = new(StringComparer.Ordinal);
    bool disposed;
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (clock.ReplayFrameId is not { } frame || !ReferenceEquals(scheduler.BusinessClock, clock))
            throw new InvalidOperationException("BACKTEST.CALENDAR_UPDATES.RUN_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var timeline = await ReplayCalendarSourceTimeline.ReadAsync(sourceFiles, 32, token).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        List<(ReplayLocalFile Source, DateTimeOffset AsOf)> validated = [];
        foreach (var version in timeline)
        {
            var (source, asOf) = version;
            // Already-available versions belong to normal startup import, not a
            // fabricated overdue timer. Their original AsOf remains unchanged.
            if (asOf <= now) continue;
            if (calendar.GetValueDate(asOf) != context.ValueDate)
                throw new InvalidDataException("BACKTEST.CALENDAR_UPDATES.CAUSAL_ORDER_REQUIRED");
            validated.Add((source, asOf));
        }
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (var (source, asOf) in validated)
        {
            if (registrations.ContainsKey(source.Sha256)) continue;
            registrations.Add(source.Sha256, scheduler.Schedule("ReplayCalendarUpdate/" + source.Sha256,
                asOf - clock.GetUtcNow(), Timeout.InfiniteTimeSpan, async callbackToken =>
                {
                    ObjectDisposedException.ThrowIf(disposed, this);
                    if (clock.ReplayFrameId is not { } currentFrame || clock.GetUtcNow() != asOf)
                        throw new InvalidOperationException("BACKTEST.CALENDAR_UPDATES.DUE_FRAME_REQUIRED");
                    barrier.RequireFrame(clock.Identity, currentFrame);
                    var archive = await ReplayEconomicCalendarImport.OpenAsync(source.Path, source.Bytes, source.Sha256,
                        clock, actors, downloads, callbackToken).ConfigureAwait(false);
                    var result = await archive.ImportAsync(new FmpMarketDataImportRequest(context.ValueDate.AddDays(-1),
                        context.ValueDate.AddDays(1), IncludeTreasury: false, CountryCodes: ["US"]), callbackToken).ConfigureAwait(false);
                    if (result.RejectedSubmissions != 0)
                        throw new InvalidOperationException("BACKTEST.CALENDAR_UPDATES.ORIGINAL_IMPORT_REJECTED");
                }));
        }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        foreach (var registration in registrations.Values) registration.Dispose();
        registrations.Clear();
    }
}
