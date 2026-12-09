using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

public enum ReplaySessionBoundary { Begin, Open, Close }
public sealed record ReplaySessionRuntimeInput(ReplaySessionSlice Session, DateTimeOffset AvailableAtUtc,
    ReplaySessionBoundary? Boundary, ReplayScheduledInput<ReplayMarketFrame>? Market);
public sealed record ReplaySessionOpenReceipt(ReplayGeneration Identity, Guid SessionEpoch, DateOnly ValueDate,
    bool FeedReady, bool IndicatorSeedsReady, bool CompletePolicyBundleActive);
public sealed record ReplaySessionCloseReceipt(ReplayGeneration Identity, Guid SessionEpoch, DateOnly ValueDate,
    DateOnly CommittedNextValueDate, Guid CloseOperationId, string CompletedHistoryEvidenceSha256);
public sealed record ReplaySessionRangeCompletion(long MarketFrames, long TimerFrames, DateTimeOffset EndedAtUtc,
    bool Stopped, IReadOnlyList<ReplaySessionCloseReceipt> ClosedSessions);

/// <summary>Run-owned bridge to actual native/application owners. Begin installs
/// the dated native epoch after the prior close drains; Open must use normal feed
/// commands and causal history/guard authority. Close must complete normal EOD,
/// history persistence and finally ValueDate advancement before returning.
/// No method may create another API, clock, financial account or capital grant.</summary>
public interface IReplaySessionRangeBackend : TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
{
    ValueTask AcknowledgeNativeClockAsync(CancellationToken token);
    ValueTask BeginAsync(ReplaySessionSlice session, ReplaySessionCloseReceipt? previous,
        ReplayCausalBarrier.Work frame, CancellationToken token);
    ValueTask<ReplaySessionOpenReceipt> OpenAsync(ReplaySessionSlice session,
        IReadOnlyList<ReplaySessionCloseReceipt> completedPriorSessions, ReplayCausalBarrier.Work frame, CancellationToken token);
    ValueTask DispatchMarketAsync(ReplaySessionSlice session, ReplayScheduledInput<ReplayMarketFrame> input,
        bool initializationOnly, ReplayCausalBarrier.Work frame, CancellationToken token);
    ValueTask DispatchTimersAsync(ReplayCausalBarrier.Work frame, CancellationToken token);
    ValueTask<ReplaySessionCloseReceipt> CloseAsync(ReplaySessionSlice session, ReplayCausalBarrier.Work frame, CancellationToken token);
}

/// <summary>Sequential session source. At most one bounded day's source merge is
/// alive. The first session's pre-start history was consumed by normal startup;
/// subsequent sessions expose their genuine initialization prefix explicitly.</summary>
public static class ReplaySessionRangeInputs
{
    public static async IAsyncEnumerable<ReplaySessionRuntimeInput> ReadAsync(ReplaySessionPlanPreflightReceipt preflight,
        Func<ReplaySessionSlice, DateTimeOffset, CancellationToken, IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>>> read,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(preflight); ArgumentNullException.ThrowIfNull(read);
        var sessions = preflight.FrozenPlan.Sessions;
        for (var index = 0; index < sessions.Count; index++)
        {
            token.ThrowIfCancellationRequested(); var session = sessions[index]; var market = session.Market;
            if (index > 0 && market.InitialHistoryStartUtc != session.ExchangeSession.StartUtc)
                throw new ReplayNoCoverageException("ContinuousSessionInitializationMustStartAtGlobex");
            if (index < sessions.Count - 1 && market.BusinessExclusiveEndUtc != session.ExchangeSession.EndUtc)
                throw new ReplayNoCoverageException("IntermediateSessionNeedsNormalFullClose");
            var from = index == 0 ? market.BusinessStartUtc : market.InitialHistoryStartUtc;
            yield return new(session, from, ReplaySessionBoundary.Begin, null);
            var opened = false;
            await foreach (var input in read(session, from, token).WithCancellation(token).ConfigureAwait(false))
            {
                var at = ReplayInputMerge.ClockInstant(input.AvailabilityNs);
                if (at < from || at >= market.BusinessExclusiveEndUtc) throw new InvalidDataException("BACKTEST.SESSION_RANGE.SOURCE_INTERVAL_CHANGED");
                if (!opened && at >= market.BusinessStartUtc)
                { yield return new(session, market.BusinessStartUtc, ReplaySessionBoundary.Open, null); opened = true; }
                yield return new(session, at, null, input);
            }
            if (!opened) yield return new(session, market.BusinessStartUtc, ReplaySessionBoundary.Open, null);
            // An intraday final EOF marks exposure. It must not manufacture the
            // actual session-close operation or a strategy liquidation.
            if (market.BusinessExclusiveEndUtc == session.ExchangeSession.EndUtc)
                yield return new(session, market.BusinessExclusiveEndUtc, ReplaySessionBoundary.Close, null);
        }
    }
}
