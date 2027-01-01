using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Trading;

/// <summary>Run-local clock adapter. It cannot select a provider, submit orders or change the system clock.</summary>
public sealed class BacktestingEmulatorClock : IBacktestingBrokerResponseScheduler, IBacktestingOrderExpiryScheduler
{
    readonly ReplayTimeProvider clock;
    public BacktestingEmulatorClock(ReplayTimeProvider clock) => this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    public DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    public Guid RunId => clock.Identity.RunId;
    public long RunGeneration => clock.Identity.Generation;
    public string IsolationScope => clock.ClockDomainId;
    internal ReplayTimeProvider ReplayClock => clock;
    public void RequireClock(ReplayTimeProvider expected)
    {
        if (!ReferenceEquals(clock, expected)) throw new InvalidOperationException("REPLAY.EMULATOR.EXACT_CLOCK_REQUIRED");
    }

    public EmulatorScenario CreateScenario(string accountAlias, decimal startingCash, decimal perLegCommission, TimeSpan maximumQuoteAge,
        string futuresCashPolicy = EmulatorFuturesCashPolicies.LegacyPrincipal, decimal? intradayFuturesMarginPerContractUsd = null,
        int slippageTicks = 0, TimeSpan? brokerResponseLatency = null) =>
        new(accountAlias, "USD", startingCash, perLegCommission, maximumQuoteAge,
            IsolationScope: IsolationScope, RequirePublishedMarketQuotes: true,
            FuturesCashPolicy: futuresCashPolicy, IntradayFuturesMarginPerContractUsd: intradayFuturesMarginPerContractUsd,
            ReplaySlippageTicks: slippageTicks, ReplayBrokerResponseLatency: brokerResponseLatency);

    public void ScheduleBrokerResponse(Guid operationId, DateTime dueAtUtc, Action execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        if (operationId == Guid.Empty || dueAtUtc.Kind != DateTimeKind.Utc || dueAtUtc <= UtcNow || clock.ReplayFrameId is null)
            throw new InvalidOperationException("REPLAY.BROKER_RESPONSE_SCHEDULE_NOT_ADMITTED");
        // ReplayTimeProvider does not capture registration ExecutionContext. The
        // native dispatcher invokes this under the new timer frame and awaits
        // the real broker observation commit's registered children.
        clock.CreateTimer(_ => execute(), null, dueAtUtc - UtcNow, Timeout.InfiniteTimeSpan);
    }

    public void ScheduleOrderExpiry(Guid expiryId, DateTime dueAtUtc, Action execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        if (expiryId == Guid.Empty || dueAtUtc.Kind != DateTimeKind.Utc || dueAtUtc <= UtcNow)
            throw new InvalidOperationException("REPLAY.ORDER_EXPIRY_SCHEDULE_INVALID");
        // Registration may precede replay admission. Only the callback owns work,
        // under the coordinator's new deadline frame, never the placement frame.
        clock.CreateTimer(_ =>
        {
            if (clock.ReplayFrameId is null)
                throw new InvalidOperationException("REPLAY.ORDER_EXPIRY_FRAME_REQUIRED");
            execute();
        }, null, dueAtUtc - UtcNow, Timeout.InfiniteTimeSpan);
    }
}
