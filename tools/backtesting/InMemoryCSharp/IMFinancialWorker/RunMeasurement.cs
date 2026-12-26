using System.Diagnostics;
using System.Runtime.InteropServices;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace Ifm.InMemoryCSharp;

/// <summary>Coarse physical observation only; never changes logical time or financial admission.</summary>
internal sealed class RunMeasurement : IAsyncDisposable
{
    readonly string output;readonly long started=Stopwatch.GetTimestamp(),allocated=GC.GetTotalAllocatedBytes(false);
    readonly Timer timer;readonly long idlePrivate;long peakPrivate,peakCommit,samples,failures;
    public int? ExitCode{get;set;}
    public RunMeasurement(string output)
    {
        this.output=output;
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Qualified financial runner is Windows-only.");
        Sample();idlePrivate=peakPrivate;
        timer=new(_=>Sample(),null,TimeSpan.FromMilliseconds(50),TimeSpan.FromMilliseconds(50));
    }
    void Sample()
    {
        var memory=new MemoryCounters{Cb=(uint)Marshal.SizeOf<MemoryCounters>()};
        if(!GetProcessMemoryInfo(new IntPtr(-1),ref memory,memory.Cb))
        {Interlocked.Increment(ref failures);return;}
        Max(ref peakPrivate,checked((long)memory.PrivateUsage));Max(ref peakCommit,checked((long)memory.PeakPagefileUsage));
        Interlocked.Increment(ref samples);
    }
    static void Max(ref long destination,long value)
    {long before;do{before=Volatile.Read(ref destination);if(before>=value)return;}while(Interlocked.CompareExchange(ref destination,value,before)!=before);}
    public async ValueTask DisposeAsync()
    {
        await timer.DisposeAsync();Sample();
        WorkerV2Files.WriteImmutable(output,new{Schema="IFM.InMemoryCSharp.FinancialWorkerMeasurements.v1",ExitCode,
            PhysicalMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            AllocatedBytes=GC.GetTotalAllocatedBytes(false)-allocated,ManagedHeapBytes=GC.GetTotalMemory(false),
            IdlePrivateBytes=idlePrivate,SampledPeakPrivateBytes=peakPrivate,OsPeakProcessCommitBytes=peakCommit,
            ConservativeWorkerIncrementBytes=Math.Max(peakCommit,peakPrivate)-idlePrivate,
            Samples=samples,MeasurementFailures=failures,
            Coverage="Financial worker process; original supervisor separately observes parent and native owners. This alone is not aggregate-memory qualification.",
            DevelopmentStarted=false,LiveBrokerAllowed=false});
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryCounters
    {
        public uint Cb,PageFaultCount;
        public nuint PeakWorkingSetSize,WorkingSetSize,QuotaPeakPagedPoolUsage,QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage,QuotaNonPagedPoolUsage,PagefileUsage,PeakPagefileUsage,PrivateUsage;
    }
    [DllImport("psapi.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetProcessMemoryInfo(IntPtr process,ref MemoryCounters counters,uint bytes);
}
