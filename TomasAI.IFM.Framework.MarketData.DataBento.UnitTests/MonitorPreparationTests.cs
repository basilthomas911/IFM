using System.Diagnostics;

namespace TomasAI.IFM.Framework.MarketData.DataBento.UnitTests;

[Collection("Native feed qualification")]
public sealed class MonitorPreparationTests
{
    [Fact]
    public void Prepared_gate_does_not_allocate_on_a_later_blocked_acquisition()
    {
        var gate = new object();
        MonitorPreparation.Prepare(gate);
        long allocated = -1;
        var contender = new Thread(() =>
        {
            MonitorPreparation.PrepareCurrentThread();
            var before = GC.GetAllocatedBytesForCurrentThread();
            lock (gate) { }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }) { IsBackground = true };
        try
        {
            lock (gate)
            {
                contender.Start();
                var started = Stopwatch.GetTimestamp();
                var spin = new SpinWait();
                while ((contender.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0)
                {
                    Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
                    spin.SpinOnce();
                }
            }
        }
        finally { Assert.True(contender.Join(TimeSpan.FromSeconds(5))); }
        Assert.Equal(0, allocated);
    }
}
