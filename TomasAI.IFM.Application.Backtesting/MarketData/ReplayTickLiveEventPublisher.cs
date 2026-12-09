using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Joined transport to the normal live tick sink. No background queue,
/// new market calculation or synthetic source is introduced. Descendant actor
/// sends inherit the currently admitted source frame.</summary>
public sealed class ReplayTickLiveEventPublisher : ITickLiveEventPublisher
{
    readonly ReplayTimeProvider clock;
    readonly ITickLiveEventSink sink;
    public ReplayTickLiveEventPublisher(ReplayTimeProvider clock, ReplayCausalWorkRegistry registry, ITickLiveEventSink sink)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.sink = sink ?? throw new ArgumentNullException(nameof(sink));
        ArgumentNullException.ThrowIfNull(registry); registry.RequireClock(clock);
    }
    void RequireFrame(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (clock.ReplayFrameId is null) throw new InvalidOperationException("REPLAY.LIVE_TICK_REQUIRES_FRAME");
    }
    public ValueTask PublishAsync(LiveTickQuoteServiceEvent value) => PublishAsync(value, CancellationToken.None);
    public ValueTask PublishAsync(LiveTickTradeServiceEvent value) => PublishAsync(value, CancellationToken.None);
    public ValueTask PublishAsync(LiveTickQuoteServiceEvent value, CancellationToken token)
    { RequireFrame(token); return sink.OnQuoteAsync(value, token); }
    public ValueTask PublishAsync(LiveTickTradeServiceEvent value, CancellationToken token)
    { RequireFrame(token); return sink.OnTradeAsync(value, token); }
}
