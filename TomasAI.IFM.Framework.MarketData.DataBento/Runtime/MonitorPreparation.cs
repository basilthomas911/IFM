using System.Diagnostics;

namespace TomasAI.IFM.Framework.MarketData.DataBento;

internal static class MonitorPreparation
{
    [ThreadStatic]
    private static bool _threadPrepared;

    internal static void PrepareCurrentThread()
    {
        if (_threadPrepared || Environment.Version.Major < 11) return;
        // Waiter state belongs to the actual calling thread, not to the thread
        // that prepared a shared gate. Reserve it before this thread's first batch.
        var gate = new object();
        lock (gate) Monitor.Wait(gate, 0);
        _threadPrepared = true;
    }

    internal static void Prepare(object gate)
    {
        lock (gate) Monitor.PulseAll(gate);
        if (Environment.Version.Major < 11) return;

        // .NET 11 reserves contended-entry state separately from condition state.
        // Force that allocation while the gate is private, before publication.
        var contender = new Thread(() => { lock (gate) { } }) { IsBackground = true };
        try
        {
            lock (gate)
            {
                contender.Start();
                var started = Stopwatch.GetTimestamp();
                var spin = new SpinWait();
                while ((contender.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0)
                {
                    if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(5))
                        throw new TimeoutException("Monitor preparation did not reach its blocked acquisition.");
                    spin.SpinOnce();
                }
            }
        }
        finally
        {
            if ((contender.ThreadState & System.Threading.ThreadState.Unstarted) == 0
                && !contender.Join(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Monitor preparation did not release its contender.");
        }
    }
}
