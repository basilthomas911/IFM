using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayStartupSchedulerPump
{
    public sealed record Evidence(DateTimeOffset LogicalUtc,string[] CompletedOwners,bool LogicalTimeUnchanged,int MarketFramesAdmitted,bool TradingStateFresh);
    public static async Task<Evidence> DispatchAsync(ReplayBusinessScheduler schedule,ReplayTimeProvider clock,
        ReplayCausalBarrier.Work frame,IEmulatorLedgerStore ledger,CancellationToken token)
    {
        var cut=clock.GetUtcNow();List<string> completed=[];
        void Observe(string owner)
        {
            if(completed.Count>=256)throw new InvalidOperationException("HARNESS.STARTUP.IMMEDIATE_TIMER_LIMIT");
            completed.Add(owner);
        }
        void RequireNoTrading()
        {
            var checkpoint=ledger.Load();
            if(checkpoint is not null&&(checkpoint.Orders.Length!=0||checkpoint.Positions.Length!=0||checkpoint.Observations.Length!=0))
                throw new InvalidOperationException("HARNESS.STARTUP.IMMEDIATE_TIMER_TRADING_NOT_AUTHORIZED");
        }
        RequireNoTrading();schedule.CallbackCompleted+=Observe;
        try
        {
            // DispatchDueAsync drains newly registered due-now callbacks to stability in the existing admitted root.
            // It never advances time or consumes a market frame; future timers remain pending.
            await schedule.DispatchDueAsync(frame,token).ConfigureAwait(false);
            if(clock.GetUtcNow()!=cut)throw new InvalidOperationException("HARNESS.STARTUP.IMMEDIATE_TIMER_CLOCK_MOVED");
            RequireNoTrading();
            return new(cut,completed.ToArray(),true,0,true);
        }
        finally{schedule.CallbackCompleted-=Observe;}
    }
}
