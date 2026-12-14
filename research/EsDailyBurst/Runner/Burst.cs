using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;

sealed record Sample(string Key,string Date,string Label,long StartNs,long EndNs,int? PeakTrades,string? ExpectedPolicy);
sealed partial class Replay
{
    public Sample sample=null!;
    long stopNs=>sample.EndNs;
    sealed record Frame(long Row,EsDailySourceFrame Source,bool Advance);
    sealed record Seed(EsDailySessionDefinition State,DateOnly Date,long Offset,bool Eligible,
        EsDailyEntryDecision? Pending,EsDailyEntryDecision? Filled,EsDailyPositionMonitoring? Monitor,
        long EntryRow,long EntryNs,decimal Entry,decimal Cost,double Min,double Max,double Peak,double Drawdown);
    byte[]? seed;
    readonly List<Frame> frames=[];
    static readonly string Root=".test-results/es-four-strategy-bursts-20261212";
    void Capture(EsDailySourceFrame f,bool advance)
    {
        if(f.EventNs<sample.StartNs||f.EventNs>=sample.EndNs)return;
        seed??=JsonSerializer.SerializeToUtf8Bytes(new Seed(state!,date,dayOffset,eligible,pending,filled,monitor,
            entryRow,entryNs,entry,cost,minimum,maximum,peak,drawdown),Archive.Json);
        frames.Add(new(sourceRow,f,advance));
    }
    Replay Restore()
    {
        var s=JsonSerializer.Deserialize<Seed>(seed!,Archive.Json)!;
        return new(plan){sample=sample,state=s.State,date=s.Date,dayOffset=s.Offset,eligible=s.Eligible,
            pending=s.Pending,filled=s.Filled,monitor=s.Monitor,entryRow=s.EntryRow,entryNs=s.EntryNs,
            entry=s.Entry,cost=s.Cost,minimum=s.Min,maximum=s.Max,peak=s.Peak,drawdown=s.Drawdown};
    }
    byte[] Result()=>JsonSerializer.SerializeToUtf8Bytes(new {state,pending,filled,monitor,Trades},Archive.Json);
    void Apply(Frame f){sourceRow=f.Row;Step(f.Source,f.Advance);}
    void Benchmark()
    {
        if(seed is null||frames.Count==0)throw new InvalidDataException("Empty benchmark");
        var folder=Path.Combine(Root,sample.Label);Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder,"checkpoint.json"),seed);
        var expected=Restore();foreach(var f in frames)expected.Apply(f);
        var result=expected.Result();
        // JIT warmup is outside measurement. Preserve real checkpoint and real ticks on every repetition.
        for(int i=0;i<3;i++){var warm=Restore();foreach(var f in frames)warm.Apply(f);}
        foreach(var durable in new[]{false,true})foreach(var paced in new[]{false,true})
            Measure(folder,result,durable,paced).GetAwaiter().GetResult();
    }
    sealed record Item(Frame Frame,long Due,long Received,byte[] Payload,Task<long>? Durable);
    sealed record Metric(long Row,long Ordinal,long EventNs,double ServiceUs,double QueueUs,double AdmissionUs,
        double DurableWaitUs,double CaptureToDoneUs,double DueToDoneUs,long Backlog);
    async Task Measure(string folder,byte[] expected,bool durable,bool paced)
    {
        string mode=(durable?"WalAndCalculation":"Calculation")+"-"+(paced?"RecordedCadence":"Unpaced");
        var run=Path.Combine(folder,mode);Directory.CreateDirectory(run);
        // Use a fresh journal each run; do not overwrite existing evidence.
        await using var wal=durable?new FuturesItiInputWal(Path.Combine(run,"wal-"+Guid.NewGuid().ToString("N"))):null;
        var work=Restore();var channel=Channel.CreateUnbounded<Item>(new(){SingleReader=true,SingleWriter=true});
        long submitted=0,processed=0,maxBacklog=0;var metrics=new List<Metric>(frames.Count);
        var gc=Enumerable.Range(0,3).Select(GC.CollectionCount).ToArray();var pause=GC.GetTotalPauseDuration();
        var allocated=GC.GetTotalAllocatedBytes(true);long start=0,producerDone=0;
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer=Task.Run(async()=>{
            ready.SetResult();long previousRow=frames[0].Row-1,previousNs=long.MinValue;
            await foreach(var item in channel.Reader.ReadAllAsync())
            {
                var durableAt=item.Durable is null?item.Received:await item.Durable;
                var began=Stopwatch.GetTimestamp();var f=item.Frame;
                if(f.Row!=previousRow+1||f.Source.EventNs<previousNs)throw new InvalidDataException("Missing/reordered source record");
                work.Apply(f);var ended=Stopwatch.GetTimestamp();
                previousRow=f.Row;previousNs=f.Source.EventNs;
                var done=Interlocked.Increment(ref processed);
                metrics.Add(new(f.Row,f.Source.Ordinal,f.Source.EventNs,Us(began,ended),Us(durableAt,began),
                    Us(item.Due,item.Received),Us(item.Received,durableAt),Us(item.Received,ended),Us(item.Due,ended),
                    Volatile.Read(ref submitted)-done));
            }
        });
        await ready.Task;start=Stopwatch.GetTimestamp();
        // A dedicated producer avoids Task.Delay's ~15 ms Windows timer batching.
        // Busy pacing is benchmark-only; its CPU use is excluded from service timing.
        var producer=Task.Factory.StartNew(()=>
        {
          foreach(var f in frames)
          {
            var due=paced?start+(long)((f.Source.EventNs-frames[0].Source.EventNs)/1e9*Stopwatch.Frequency):start;
            while(Stopwatch.GetTimestamp()<due)
            {
                Thread.SpinWait(32);
            }
            var received=Stopwatch.GetTimestamp();var payload=JsonSerializer.SerializeToUtf8Bytes(f,Archive.Json);
            Task<long>? commit=wal is null?null:Commit(wal,payload);
            var count=Interlocked.Increment(ref submitted);maxBacklog=Math.Max(maxBacklog,count-Volatile.Read(ref processed));
            if(!channel.Writer.TryWrite(new(f,due,received,payload,commit)))throw new InvalidOperationException("Channel closed");
          }
          producerDone=Stopwatch.GetTimestamp();channel.Writer.Complete();
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        await producer;await consumer;var finish=Stopwatch.GetTimestamp();
        var measuredAllocated=GC.GetTotalAllocatedBytes(true)-allocated;
        var measuredPause=(GC.GetTotalPauseDuration()-pause).TotalMilliseconds;
        var measuredCollections=Enumerable.Range(0,3).Select(i=>GC.CollectionCount(i)-gc[i]).ToArray();
        if(processed!=frames.Count||!work.Result().AsSpan().SequenceEqual(expected))throw new InvalidDataException("Count/state parity failure");
        long recovered=0;string? recoveryHash=null;
        if(wal is not null)
        {
            var recovery=Restore();
            await foreach(var row in wal.ReplayAsync())
            {
                var f=JsonSerializer.Deserialize<Frame>(row.Payload,Archive.Json)!;
                var original=JsonSerializer.SerializeToUtf8Bytes(frames[(int)recovered],Archive.Json);
                if(!original.AsSpan().SequenceEqual(row.Payload))throw new InvalidDataException("Journal payload/order changed");
                recovery.Apply(f);recovered++;
            }
            if(recovered!=frames.Count||!recovery.Result().AsSpan().SequenceEqual(expected))throw new InvalidDataException("Recovery mismatch");
            recoveryHash=Convert.ToHexString(SHA256.HashData(recovery.Result()));
        }
        var output=new {Status="Passed",sample,Mode=mode,Boundary="Production C# four-policy session calculation and position monitoring; optional unmodified production input WAL. Excludes actor/NATS/PostgreSQL/risk/order submission/broker fills.",
            Frames=frames.Count,Processed=processed,Missing=0,Reordered=0,DuplicateDeliveries=0,
            EqualTimestampAdjacent=frames.Zip(frames.Skip(1)).Count(p=>p.First.Source.EventNs==p.Second.Source.EventNs),
            StateEqual=true,FinalStateHash=Convert.ToHexString(SHA256.HashData(expected)),Recovered=recovered,RecoveryHash=recoveryHash,
            PrefixLastOrdinal=JsonSerializer.Deserialize<Seed>(seed!,Archive.Json)!.State.LastOrdinal,
            MorningBearEnabled=work.state!.Activation.MorningBear is not null,
            Candidates=work.Candidates,Trades=work.Trades,
            WallMs=Us(start,finish)/1000,ProducerMs=Us(start,producerDone)/1000,DrainMs=Us(producerDone,finish)/1000,
            SustainedTicksPerSecond=frames.Count/(Us(start,finish)/1e6),MaxBacklog=maxBacklog,FinalBacklog=submitted-processed,
            ServiceUs=Dist(metrics.Select(m=>m.ServiceUs)),QueueUs=Dist(metrics.Select(m=>m.QueueUs)),AdmissionLagUs=Dist(metrics.Select(m=>m.AdmissionUs)),
            DurableWaitUs=Dist(metrics.Select(m=>m.DurableWaitUs)),CaptureToDoneUs=Dist(metrics.Select(m=>m.CaptureToDoneUs)),DueToDoneUs=Dist(metrics.Select(m=>m.DueToDoneUs)),
            AllocatedBytes=measuredAllocated,GcPauseMs=measuredPause,
            GcCollections=measuredCollections,Metrics=metrics,
            Runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,NoLiveOrders=true,NoSyntheticBrokerFills=true};
        File.WriteAllText(Path.Combine(run,"results.json"),JsonSerializer.Serialize(output,Archive.Json));
        Console.WriteLine($"PASS {sample.Label} {mode}: {frames.Count} ticks {output.WallMs:F1}ms backlog {maxBacklog}, candidates {work.Candidates.Count}");
    }
    static async Task<long> Commit(FuturesItiInputWal wal,byte[] payload){await wal.AppendAsync(payload,CancellationToken.None);return Stopwatch.GetTimestamp();}
    static double Us(long start,long end)=>(end-start)*1e6/Stopwatch.Frequency;
    static object Dist(IEnumerable<double> values){var a=values.Order().ToArray();return new {N=a.Length,P50=a[(int)(.5*(a.Length-1))],P95=a[(int)(.95*(a.Length-1))],P99=a[(int)(.99*(a.Length-1))],Max=a[^1]};}
}
