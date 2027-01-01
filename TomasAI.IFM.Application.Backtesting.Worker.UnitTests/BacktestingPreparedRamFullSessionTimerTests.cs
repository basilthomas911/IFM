using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class BacktestingPreparedRamFullSessionTimerTests
{
    [Fact]
    public void Full_rth_periodic_owners_fit_the_explicit_budget_without_coalescing_or_changing_periods()
    {
        var start=new DateTimeOffset(2025,12,23,14,30,0,TimeSpan.Zero);
        var clock=new ReplayTimeProvider(start,new(Guid.NewGuid(),1));
        long callbacks=0;var dispatched=0;var deadlineCalls=0;
        using var monitor=clock.CreateTimer(_=>callbacks++,null,TimeSpan.FromMilliseconds(250),TimeSpan.FromMilliseconds(250));
        using var refill=clock.CreateTimer(_=>callbacks++,null,TimeSpan.FromMilliseconds(125),TimeSpan.FromMilliseconds(250));
        using var exposure=clock.CreateTimer(_=>callbacks++,null,TimeSpan.FromMilliseconds(37),TimeSpan.FromMilliseconds(2000d/3));
        using var cache=clock.CreateTimer(_=>callbacks++,null,TimeSpan.FromMilliseconds(73),TimeSpan.FromSeconds(1));
        using var cutoff=clock.CreateTimer(_=>deadlineCalls++,null,TimeSpan.FromHours(6.25),Timeout.InfiniteTimeSpan);
        var end=start.AddHours(6.5).AddSeconds(1);
        DateTimeOffset? oldBudgetExhausted=null;
        while(clock.NextTimerUtc is{} due&&due<=end)
        {
            clock.AdvanceClockTo(due);
            clock.DispatchDueTimers();
            if(++dispatched==32769)oldBudgetExhausted=due;
            Assert.True(dispatched<=BacktestingResidentFinancialSourceSettings.MaximumPreparedRamTimerCallbacks);
        }
        Assert.NotNull(oldBudgetExhausted);
        Assert.True(oldBudgetExhausted<start.AddHours(6.25));
        Assert.InRange(dispatched,100001,262144);
        Assert.InRange(callbacks,200000L,245843L);
        Assert.Equal(1,deadlineCalls);
        Assert.True(clock.NextTimerUtc>end);
    }
}
