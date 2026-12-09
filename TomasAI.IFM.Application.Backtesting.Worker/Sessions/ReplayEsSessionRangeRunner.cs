using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using ContinuousSession=TomasAI.IFM.Application.Backtesting.MarketData.ReplayEsMarketDataOwner.ReplayEsContinuousSession;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

/// <summary>Owning application adapter must execute ordinary reference/calendar,
/// Market Open/Close/EOD and event-sourced strategy history operations. A returned
/// receipt is insufficient unless the market owner also proves its real state.</summary>
public interface IReplaySessionApplicationLifecycle : IAsyncDisposable
{
    Task PrepareSessionAsync(ContinuousSession market,ReplaySessionSlice session,ReplayCausalBarrier.Work frame,CancellationToken token);
    Task<ReplaySessionOpenReceipt> OpenAsync(ContinuousSession market,ReplaySessionSlice session,
        IReadOnlyList<ReplaySessionCloseReceipt> completedPrior,ReplayCausalBarrier.Work frame,CancellationToken token);
    Task<ReplaySessionCloseReceipt> CloseAsync(ContinuousSession market,ReplaySessionSlice session,
        ReplayCausalBarrier.Work frame,CancellationToken token);
}

/// <summary>Connects the continuous clock coordinator to the actual stable
/// application/native owner. It has no reset, account-opening or capital command.</summary>
public static class ReplayEsSessionRangeRunner
{
    public static Task<ReplaySessionRangeCompletion> RunAsync(ReplayEsMarketDataOwner owner,
        ReplaySessionPlanPreflightReceipt preflight,IReplaySessionApplicationLifecycle application,
        IEmulatorLedgerStore emulatorStore,IMarketSessionCalendar calendar,
        TimeSpan physicalStallBudget,TimeSpan sourceReadBudget,CancellationToken physicalCancellation,CancellationToken stopAdmission=default)
    {
        ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(preflight);ArgumentNullException.ThrowIfNull(application);
        if(sourceReadBudget<=TimeSpan.Zero||sourceReadBudget>TimeSpan.FromMinutes(30))throw new ArgumentOutOfRangeException(nameof(sourceReadBudget));
        var first=preflight.FrozenPlan.Sessions[0];
        return owner.RunContinuousAsync(first.SessionEpoch,emulatorStore,async(market,token)=>
        {
            var backend=new Backend(market,application);
            var coordinator=new ReplaySessionRangeCoordinator(preflight,market.Clock,market.Barrier,market.Registry,backend,calendar,physicalStallBudget,owner.StageTimings);
            var inputs=ReplaySessionRangeInputs.ReadAsync(preflight,(session,from,cancellation)=>
                market.ReadCurrentAsync(session.Market.ValueDate,from,sourceReadBudget),token);
            return await coordinator.RunAsync(inputs,token,stopAdmission).ConfigureAwait(false);
        },physicalCancellation);
    }
    sealed class Backend(ContinuousSession market,IReplaySessionApplicationLifecycle application):IReplaySessionRangeBackend,IReplayProjectionBoundary
    {
        public bool HasPendingProjection=>market.HasPendingProjection;
        public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>market.FlushProjectionAsync(frame,token);
        public TimeProvider BusinessClock=>market.Clock;
        public ValueTask AcknowledgeNativeClockAsync(CancellationToken token)=>market.AcknowledgeNativeClockAsync(token);
        public async ValueTask BeginAsync(ReplaySessionSlice session,ReplaySessionCloseReceipt? previous,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            if(previous is null)
            {
                if(session.Sequence!=1||market.SessionEpoch!=session.SessionEpoch
                    ||!JsonSerializer.SerializeToUtf8Bytes(market.CurrentSource).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(session.Market)))
                    throw new InvalidOperationException("BACKTEST.SESSION_RANGE.FIRST_SOURCE_OR_EPOCH_MISMATCH");
            }
            else
            {
                await market.BeginNextAsync(session.Market,session.SessionEpoch,frame,token).ConfigureAwait(false);
                await application.PrepareSessionAsync(market,session,frame,token).ConfigureAwait(false);
            }
        }
        public async ValueTask<ReplaySessionOpenReceipt> OpenAsync(ReplaySessionSlice session,IReadOnlyList<ReplaySessionCloseReceipt> history,
            ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            var ready=await application.OpenAsync(market,session,history,frame,token).ConfigureAwait(false);
            // This checks the real API feed and joined genuine suffix, not the
            // application's booleans or a preflight metadata claim.
            market.ReleaseQualifiedSession(frame);return ready;
        }
        public ValueTask DispatchMarketAsync(ReplaySessionSlice session,ReplayScheduledInput<TomasAI.IFM.Application.MarketData.Rust.Replay.ReplayMarketFrame> input,
            bool initializationOnly,ReplayCausalBarrier.Work frame,CancellationToken token)=>market.DispatchMarketAsync(input,initializationOnly,frame,token);
        public ValueTask DispatchTimersAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>market.BusinessSchedule.DispatchDueAsync(frame,token);
        public async ValueTask<ReplaySessionCloseReceipt> CloseAsync(ReplaySessionSlice session,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            var receipt=await application.CloseAsync(market,session,frame,token).ConfigureAwait(false);
            market.ConfirmNormalClose(frame);return receipt;
        }
    }
}
