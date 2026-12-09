using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;

/// <summary>Restartable clock observations for Daily ATR positions, independently of market ticks and ITI entry gates.</summary>
public sealed class DailyFuturesFlattenService(IOpenPositionEndOfDayStore store, IActorSupervisor supervisor,
    TimeProvider clock, ILogger<DailyFuturesFlattenService> logger,
    TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar? calendar = null,
    IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    bool recovered;
    DateOnly? completed;
    public static FuturesPositionExitClockEvent? Create(StrategyPositionSnapshot position, DateTime now)
    {
        if (!position.IsOpen || position.StrategyKind != TradeStrategyKind.FuturesOutright
            || position.DailyFuturesEntry is not { } entry
            || now < (entry.EsDaily?.FlattenAtUtc ?? entry.Morning?.FlattenAtUtc ?? DailyFuturesSession.FlattenUtc(entry.ValueDate))) return null;
        var id = TradePlanContractIdentity.DeterministicId($"{position.Id.Format()}|{position.PositionSequence}|{entry.DcTriggerId:N}|flatten-clock");
        return new() { Id = id, CommandId = id, EntityId = position.Id, AggregateId = position.Id.Format(),
            Subject = new(ActorType.Realtime, FuturesTradePositionRealtimeActor.ActorName, FuturesPositionExitClockEvent.Verb, position.Id.Format()),
            PositionSnapshot = position, ReceivedOn = now, EventSource = nameof(DailyFuturesFlattenService) };
    }

    public async Task<bool> RunOnceAsync(CancellationToken token)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: null })
            throw new InvalidOperationException("REPLAY.FLATTEN_CLOCK_REQUIRES_FRAME");
        if (!supervisor.IsReady) return false;
        var pending = false;
        StrategyPositionId? after = null;
        do
        {
            var page = await store.ReadOpenAsync(after,64,token).ConfigureAwait(false);
            foreach (var position in page)
                if (Create(position, clock.GetUtcNow().UtcDateTime) is { } notification)
                {
                    pending = true;
                    await supervisor.GetProducer(notification.Subject.ActorId)
                        .SendAsync<FuturesPositionExitClockEvent,StrategyPositionId>(notification.Subject,notification,token).ConfigureAwait(false);
                }
            if (page.Length < 64) break;
            after = page[^1].Id;
        } while (!token.IsCancellationRequested);
        return !pending;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(clock is TomasAI.IFM.Shared.Time.IRecordedRealtimeSourceReplay replay && replay.UsesRecordedSource(FuturesTradePositionRealtimeActor.ActorName,FuturesPositionExitClockEvent.Verb))return;
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(replayScheduler.BusinessClock, clock))
                throw new InvalidOperationException("REPLAY.FLATTEN_SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(DailyFuturesFlattenService), TimeSpan.Zero,
                TimeSpan.FromSeconds(1), async token =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, stoppingToken);
                    await ObserveOnceAsync(linked.Token).ConfigureAwait(false);
                });
            // Only a physical lifetime wait. All business work is dispatched by
            // the admitted logical timer, never this BackgroundService context.
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try
            {
                await ObserveOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogError(error,"Daily futures flatten remains pending and will retry."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    async ValueTask ObserveOnceAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("America/New_York")));
        var cutoff = DailyFuturesSession.FlattenUtc(today);
        if (calendar is not null && calendar.IsTradingDate(today))
        {
            var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            if (TimeZoneInfo.ConvertTime(calendar.GetSession(today).EndUtc, eastern).TimeOfDay < new TimeSpan(16, 0, 0))
                cutoff = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(new TimeOnly(12, 45)), eastern);
        }
        if (recovered && (now < cutoff || completed == today)) return;
        recovered = await RunOnceAsync(token).ConfigureAwait(false);
        // Continue through the late-fill/reconciliation grace window.
        if (recovered && now >= cutoff.AddMinutes(10)) completed = today;
    }
}
