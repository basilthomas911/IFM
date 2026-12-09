using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Defers point-in-time archive admission until application preparation,
/// after private market warmup has reached the frozen business start. Container
/// verification must neither consume future facts nor run calendar commands.</summary>
public sealed class ReplayCalendarPreparation(ReplayLocalFile source, ReplayTimeProvider clock,
    ReplayCausalBarrier barrier, IActorService actors, IDownloadLogCommandApi downloads,
    IReadOnlyList<ReplayLocalFile>? additionalSources = null)
    : IFmpMarketDataImportCoordinator, IReplayClockBinding
{
    readonly ReplayLocalFile[] sources = [source, .. additionalSources ?? []];
    public TimeProvider BusinessClock => clock;
    public async Task<FmpMarketDataImportResult> ImportAsync(FmpMarketDataImportRequest request,
        CancellationToken cancellationToken = default)
    {
        if (clock.ReplayFrameId is not { } frame)
            throw new InvalidOperationException("BACKTEST.CALENDAR.PREPARATION_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var now = clock.GetUtcNow();
        var timeline = await ReplayCalendarSourceTimeline.ReadAsync(sources, 33, cancellationToken).ConfigureAwait(false);
        return await ImportVersionsAsync(timeline.Where(value => value.AsOfUtc <= now).ToArray(), async version =>
        {
            var file = version.Source;
            var archive = await ReplayEconomicCalendarImport.OpenAsync(file.Path, file.Bytes, file.Sha256,
                clock, actors, downloads, cancellationToken).ConfigureAwait(false);
            return await archive.ImportAsync(request, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    internal static async Task<FmpMarketDataImportResult> ImportVersionsAsync(
        IReadOnlyList<ReplayCalendarSourceTimeline.Version> available,
        Func<ReplayCalendarSourceTimeline.Version, Task<FmpMarketDataImportResult>> import)
    {
        FmpMarketDataImportResult? latest = null;
        // Replay every already-available original version in publication order.
        // Stable original command IDs retain history; the latest version wins.
        foreach (var version in available)
        {
            latest = await import(version).ConfigureAwait(false);
            if (latest.RejectedSubmissions != 0 || latest.RemainingUnsubmittedDates != 0 || latest.Cancelled)
                throw new InvalidOperationException("BACKTEST.CALENDAR.PREPARATION.ORIGINAL_IMPORT_REJECTED");
        }
        return latest ?? throw new ReplayNoCoverageException("EconomicCalendarAvailableAtStartup");
    }
}
