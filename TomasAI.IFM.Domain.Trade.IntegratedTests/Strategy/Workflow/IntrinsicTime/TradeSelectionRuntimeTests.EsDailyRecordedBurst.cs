using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public partial class TradeSelectionRuntimeTests
{
    sealed class RecordedBurstFactAttribute : FactAttribute
    {
        public RecordedBurstFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_ES_DAILY_BURST_SOURCE") is null)
                Skip = "Opt-in local raw-tick archive benchmark; set IFM_ES_DAILY_BURST_SOURCE and IFM_ES_DAILY_BURST_OUTPUT.";
        }
    }
    [RecordedBurstFact, Trait("Category", "EsDailyRecordedBurst")]
    public async Task EsDaily_four_policy_recorded_burst_preserves_every_source_in_committed_actor_frames()
    {
        // Explicitly opt in: source archive and benchmark output must be supplied.
        await EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract(
            EsDailyStrategyKind.MorningBull,"RecordedBurstMeasurement",false);
    }

    sealed record RecordedTick(long EventNs,decimal Price,long Size,long OriginalRow);
    async Task MeasureEsDailyRecordedBurstAsync(IServiceProvider services,EsDailySessionEntityId id,
        GenerateFuturesItiSignalCommand prototype,EsDailyIndicatorEvidence indicators,EsDailyExecutionClock clock,CancellationToken token)
    {
        var path=Environment.GetEnvironmentVariable("IFM_ES_DAILY_BURST_SOURCE")!;
        var outputPath=Environment.GetEnvironmentVariable("IFM_ES_DAILY_BURST_OUTPUT")!;
        var recording=JsonSerializer.Deserialize<RecordedTick[]>(File.ReadAllText(path))!;
        Assert.True(recording.Length>1000);
        var input=services.GetRequiredService<EsDailyNativeIntake>();
        var source=services.GetRequiredService<EsDailySourceReadStore>();
        var events=services.GetRequiredService<IEventSourceActorDbContext>();
        var initial=(await source.SessionAsync(id,token))!;
        Assert.NotNull(initial.Activation.MorningBear);
        Assert.False(initial.Activation.CaptureOnly);
        var baseNs=(clock.Now.UtcTicks-DateTime.UnixEpoch.Ticks)*100+1_000_000_000;
        var sources=recording.Select((tick,index)=>
        {
            var ns=baseNs+tick.EventNs-recording[0].EventNs;
            var at=DateTime.UnixEpoch.AddTicks(ns/100);
            var cursor=prototype.SourceCursor! with {Ordinal=index+2,SourceSequence=index+2,EventAtUtc=at,ReceivedAtUtc=at};
            var observation=prototype.MorningObservation! with {SourceId=Guid.NewGuid(),EventTimestampNanoseconds=ns,Size=tick.Size};
            return prototype with {CommandId=EsDailyNativeCommandFactory.SourceIdentity(id.Contract,id.Date,cursor),
                Timestamp=at,FuturesPrice=(double)(6000m+tick.Price-recording[0].Price),SourceCursor=cursor,
                MorningObservation=observation,EsDailyInputs=prototype.EsDailyInputs! with {Observation=observation}};
        }).ToArray();
        // The same genuine price changes/sizes/interarrival times are clock/price-translated
        // into isolated published-parameter owners. This is a load test, not historical P&L.
        clock.Now=new(DateTime.UnixEpoch.AddTicks((baseNs+1_000_000_000)/100));
        var batches=sources.Chunk(64).ToArray();
        var received=new long[sources.Length];var due=new long[sources.Length];var durable=new long[sources.Length];
        var committed=new long[sources.Length];var backlog=new List<object>();long submitted=0,lastOrdinal=1;
        var start=Stopwatch.GetTimestamp();
        var observing=Task.Run(async()=>{
            while(Volatile.Read(ref lastOrdinal)<sources.Length+1)
            {
                var state=await source.SessionAsync(id,token);
                var now=Stopwatch.GetTimestamp();var ordinal=state?.NativeCursor?.LastOrdinal??1;
                for(var i=lastOrdinal;i<ordinal;i++)committed[i-1]=now;
                Volatile.Write(ref lastOrdinal,ordinal);
                lock(backlog)backlog.Add(new {ElapsedMs=Ms(start,now),Submitted=Volatile.Read(ref submitted),Committed=ordinal-1,
                    Pending=Math.Max(0,Volatile.Read(ref submitted)-ordinal+1)});
                await Task.Delay(2,token);
            }
        },token);
        var pending=new List<Task>();int offset=0;
        foreach(var batch in batches)
        {
            var first=offset;offset+=batch.Length;
            // Upstream ordered runtime caps batches at 64. Arrival time of the final
            // member controls submission, so an early member's batch wait is visible.
            var deadline=start+(long)((batch[^1].MorningObservation!.EventTimestampNanoseconds-baseNs)/1e9*Stopwatch.Frequency);
            while(Stopwatch.GetTimestamp()<deadline)await Task.Delay(1,token);
            var now=Stopwatch.GetTimestamp();
            for(int i=0;i<batch.Length;i++)
            {
                due[first+i]=start+(long)((batch[i].MorningObservation!.EventTimestampNanoseconds-baseNs)/1e9*Stopwatch.Frequency);
                received[first+i]=now;
            }
            Interlocked.Add(ref submitted,batch.Length);
            pending.Add(Capture(batch,first));
        }
        async Task Capture(GenerateFuturesItiSignalCommand[] batch,int first)
        {
            await input.ConsumeAsync(batch,token);var now=Stopwatch.GetTimestamp();
            for(int i=0;i<batch.Length;i++)durable[first+i]=now;
        }
        await Task.WhenAll(pending);var producerDone=Stopwatch.GetTimestamp();await observing;
        var ended=Stopwatch.GetTimestamp();Assert.Null(input.Failure);
        int checkedFrames=0;
        foreach(var batch in batches)
        {
            var identity=EsDailyNativeCommandFactory.BatchIdentity(id,batch[0].SourceCursor!,batch[^1].SourceCursor!);
            var rows=await events.FindAggregateEventsAsync(id.CommandStream,identity,token);
            var fact=Assert.Single(rows.Select(row=>row.ToDomainEvent()).OfType<EsDailyFramesObservedEvent>());
            Assert.Equal(batch.Select(s=>s.CommandId),fact.NativeCursor!.SourceIds);
            foreach(var f in fact.Frames)
            {
                var s=sources[checkedFrames++];Assert.Equal(s.SourceCursor!.Ordinal,f.Ordinal);
                Assert.Equal(s.MorningObservation!.EventTimestampNanoseconds,f.EventNs);
                Assert.Equal((decimal)s.FuturesPrice,f.Price);Assert.Equal(s.MorningObservation.Size,f.Size);
            }
        }
        Assert.Equal(sources.Length,checkedFrames);
        var perTick=Enumerable.Range(0,sources.Length).Select(i=>new {Ordinal=i+2,recording[i].OriginalRow,
            BatchAdmissionMs=Ms(due[i],received[i]),InputDurabilityMs=Ms(received[i],durable[i]),
            IntakeToCommittedMs=Ms(received[i],committed[i]),DueToCommittedMs=Ms(due[i],committed[i])}).ToArray();
        var result=new {Status="Passed",Boundary="Original frozen ES/Daily intake -> WAL -> real NATS/actor/PostgreSQL committed frames. Excludes upstream feed/native ITI owner and order/fill latency.",
            Protocol="Highest-count recorded second; original relative prices, sizes, order and cadence translated into an isolated published four-policy execution fixture. Maximum batch 64. Commit timings include read/poll observation delay.",
            Sources=sources.Length,CheckedFrames=checkedFrames,Missing=0,Reordered=0,DuplicateDeliveries=0,AllFourPublished=true,
            WallMs=Ms(start,ended),ProducerMs=Ms(start,producerDone),DrainMs=Ms(producerDone,ended),
            Metrics=perTick,Backlog=backlog,NoLiveOrders=true,NoPaidData=true};
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath,JsonSerializer.Serialize(result));
        output.WriteLine(JsonSerializer.Serialize(new {result.Status,result.Sources,result.WallMs,result.DrainMs}));
    }
    static double Ms(long a,long b)=>(b-a)*1000.0/Stopwatch.Frequency;
}
