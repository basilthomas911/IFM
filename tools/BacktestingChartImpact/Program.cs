using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.Control;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

if(args.Length is not (4 or 5 or 6)) throw new ArgumentException("Frozen ES source manifest, new evidence directory, original prefix frame count, paired repetitions required.");
bool processMode=args.Length>=5 && args[4]=="process";
bool offOnly=args.Length==6 && args[5]=="off-only";
if(args.Length==6 && (!processMode || !offOnly))throw new ArgumentException("Only process off-only single-trial qualification is supported.");
var sourceBytes=await File.ReadAllBytesAsync(args[0]);
var source=JsonSerializer.Deserialize<ReplayEsDataset>(sourceBytes)!;
var evidence=Path.GetFullPath(args[1]);if(Directory.Exists(evidence))throw new IOException("Evidence directory must be new.");Directory.CreateDirectory(evidence);
int limit=int.Parse(args[2]), pairs=int.Parse(args[3]);if(limit is <10000 or >2000000 || pairs < (offOnly?1:2) || pairs>10)throw new ArgumentOutOfRangeException(nameof(limit));
var archive=source.MarketArchives.Last();
using var physical=new CancellationTokenSource(TimeSpan.FromMinutes(20));
await using var verified=await VerifiedReplayArchive.OpenAsync(archive.Path,archive.Bytes,archive.Sha256,physical.Token);
await using var decoder=new NativeMarketDataRuntime(source.NativeLibrary.Path);
var frames=new List<ReplayMarketFrame>(limit);
BacktestingFileReplayProcess? fileDecoder=null;
if(processMode){var directory=Path.Combine(evidence,"source-decoder");Directory.CreateDirectory(directory);fileDecoder=new(source.ReplayExecutable??throw new InvalidDataException("Pinned process required"),directory,Guid.NewGuid(),1,Guid.NewGuid(),source.ValueDate,archive.CoverageStartUtc,TimeSpan.FromMinutes(2),physical.Token);}
try{
 var stream=fileDecoder is null?decoder.ReadReplayMbp10Async(verified.Input,"GLBX.MDP3",1,TimeSpan.FromMinutes(5),physical.Token):fileDecoder.ReadReplayMbp10Async(verified.Input,archive.Path,archive.Bytes,archive.Sha256,"GLBX.MDP3",1,TimeSpan.FromMinutes(5),physical.Token);
 await foreach(var frame in stream){frames.Add(frame);if(frames.Count==limit)break;}
}finally{if(fileDecoder is not null)await fileDecoder.DisposeAsync();}
if(frames.Count!=limit)throw new InvalidDataException("Original source prefix incomplete.");
using var canonical=new MemoryStream();using(var writer=new BinaryWriter(canonical,System.Text.Encoding.UTF8,true))foreach(var f in frames){writer.Write(f.Ordinal);writer.Write(f.EventNs);writer.Write(f.ReceiveNs);writer.Write(f.AvailableNs);writer.Write(f.Instrument);writer.Write(f.ProviderSequence);writer.Write(f.Price);writer.Write(f.Bid);writer.Write(f.Ask);writer.Write(f.TradeSize);writer.Write(f.Presence);writer.Write(f.Action);}
var inputHash=Convert.ToHexStringLower(SHA256.HashData(canonical.ToArray()));
var points=frames.Where(f=>(f.Presence&2)!=0 && f.Price>0).Select(f=>new BacktestingChartPoint(f.Ordinal.ToString(),"price","Original ES executions","#61afef",ReplayInputMerge.ClockInstant(f.AvailableNs),f.Price/1e9)).ToArray();
var trials=new List<Trial>();
// Discarded warmup prepares managed/native call sites; it never contributes a measurement.
await Run(false,-1,Math.Min(10000,frames.Count));
for(int pair=0;pair<pairs;pair++)foreach(bool enabled in offOnly?new[]{false}:pair%2==0?new[]{false,true}:new[]{true,false}){var result=await Run(enabled,trials.Count,frames.Count);trials.Add(result);Console.WriteLine(JsonSerializer.Serialize(result));}
if(trials.Select(t=>t.SemanticSha256).Distinct().Count()!=1)throw new InvalidDataException("Chart observer changed actual native results.");
var comparisons=Enumerable.Range(0,offOnly?0:pairs).Select(i=>{var a=trials.Skip(i*2).Take(2).ToArray();var off=a.Single(t=>!t.ChartsEnabled);var on=a.Single(t=>t.ChartsEnabled);return new {Pair=i,WallOverheadPercent=(on.WallSeconds/off.WallSeconds-1)*100,CpuOverheadPercent=(on.CpuSeconds/off.CpuSeconds-1)*100,AllocationDelta=on.AllocatedBytes-off.AllocatedBytes};}).ToArray();
var report=new {Version=1,Scope=processMode?"ActualFileReplayProcessAndAck_WithChartPublisher_ComponentOnly":"RealNativePrefixAndActualChartPublisher_ComponentOnly",NativeTransport=processMode?"BacktestingFileReplayProcess with explicit Clock/Apply/Ack per original frame":"Legacy in-process FFI",Engine=source.ReplayExecutable,SourceManifestSha256=Convert.ToHexStringLower(SHA256.HashData(sourceBytes)),archive.Sha256,source.NativeLibrary,inputHash,Frames=frames.Count,OriginalChartObservations=points.Length,Trials=trials,Comparisons=comparisons,MedianWallOverheadPercent=comparisons.Length==0?(double?)null:comparisons.Select(x=>x.WallOverheadPercent).Order().ElementAt(pairs/2),InputAndNativeResultsIdentical=true,Orders="Not exercised",Fills="Not exercised",Financial="Not exercised",FullProductImpactQualified=false,AllocationScope="Managed parent process only; native child allocations are not exposed",SourceDecodeIncludedInMeasuredWall=false,QueryTransport="Actual cache GetAsync plus JSON serialization; excludes HTTP/socket and Rust rendering",PaidData=false,LiveOrders=false};
await File.WriteAllTextAsync(Path.Combine(evidence,"measurement.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
async Task<Trial> Run(bool charts,int number,int count){
 var run=Guid.NewGuid();var generation=Guid.NewGuid();long ticks=ReplayInputMerge.ClockInstant(frames[0].AvailableNs).UtcTicks;
 var reader=new PrefixReader(points);var publisher=new BacktestingChartPublisher(run,1,generation,()=>new[]{new BacktestingChartReadContext(run,1,generation,generation,source.Contract,source.ValueDate,new(Volatile.Read(ref ticks),TimeSpan.Zero))},reader,Path.Combine(evidence,$"trial-{number}-{charts}"));
 using var stop=new CancellationTokenSource();var queries=new List<double>();long queryBytes=0;
 Task observer=Task.CompletedTask,query=Task.CompletedTask;
 var process=Process.GetCurrentProcess();var cpu=process.TotalProcessorTime;var allocated=GC.GetTotalAllocatedBytes(true);var watch=Stopwatch.StartNew();var latencies=new List<double>();long volume=0;decimal priceVolume=0;ReplayPublications? lastTrade=null;
 Process? childProcess=null;double childCpuMeasured=0;
 if(charts){observer=publisher.RunAsync(stop.Token);query=Task.Run(async()=>{using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));try{do{var q=Stopwatch.StartNew();var value=await publisher.GetAsync(cancellationToken:stop.Token);if(value is not null)Interlocked.Add(ref queryBytes,JsonSerializer.SerializeToUtf8Bytes(value).Length);queries.Add(q.Elapsed.TotalMilliseconds);}while(await timer.WaitForNextTickAsync(stop.Token));}catch(OperationCanceledException)when(stop.IsCancellationRequested){}});}
 using(var epoch=CreateEpoch()){epoch.Register(source.Instrument,source.Publisher,source.Contract,250000000,true);epoch.RegisterSource(1,new[]{source.Instrument});
 for(int i=0;i<count;i++){var f=frames[i];f.Sequence=(ulong)i+1;f.Warmup=i<100?(byte)1:(byte)0;var at=ReplayInputMerge.ClockInstant(f.AvailableNs);Volatile.Write(ref ticks,at.UtcTicks);long before=i%1024==0?Stopwatch.GetTimestamp():0;epoch.AdvanceClock(at);if(i==100)epoch.CompleteWarmup(source.Instrument);var output=epoch.Apply(f);if((f.Presence&2)!=0 && f.TradeFlags==0){volume+=f.TradeSize;priceVolume+=f.Price/1_000_000_000m*f.TradeSize;if(output.Count>0)lastTrade=output;}epoch.Acknowledge(f.Sequence);if(before!=0)latencies.Add(Stopwatch.GetElapsedTime(before).TotalMicroseconds);}
 if(childProcess is not null)childCpuMeasured=childProcess.TotalProcessorTime.TotalSeconds;epoch.StopAdmission();}
 var native=lastTrade??throw new InvalidDataException("No actual native trade publication.");var publication=native.Count==2?native.Second:native.First;if(!publication.TryGetVwap(out var vwap)||vwap is null||vwap.CumulativeVolume!=volume||vwap.CumulativePriceVolume!=priceVolume)throw new InvalidDataException("Independent original execution arithmetic differs from native VWAP.");
 watch.Stop();double childCpu=childCpuMeasured;childProcess?.Dispose();var wall=watch.Elapsed.TotalSeconds;var measuredCpu=(process.TotalProcessorTime-cpu).TotalSeconds+childCpu;var alloc=GC.GetTotalAllocatedBytes(true)-allocated;await stop.CancelAsync();try{await Task.WhenAll(observer,query);}catch(OperationCanceledException){}
 IReplayMarketEpoch CreateEpoch(){
  if(!processMode)return new NativeReplayEpoch(source.NativeLibrary.Path,source.NativeLibrary.Sha256,generation,source.ValueDate,ReplayInputMerge.ClockInstant(frames[0].AvailableNs));
  var directory=Path.Combine(evidence,$"native-process-{number}");Directory.CreateDirectory(directory);
  var child=new BacktestingFileReplayProcess(source.ReplayExecutable??throw new InvalidDataException("Pinned process executable required"),directory,run,1,generation,source.ValueDate,ReplayInputMerge.ClockInstant(frames[0].AvailableNs),TimeSpan.FromMinutes(2));
  childProcess=Process.GetProcessById(child.ProcessIdentity.ProcessId);return child;
 }
 string semantic=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{Count=count,End=frames[count-1].AvailableNs,Volume=volume,PriceVolume=priceVolume,NativeLastPrice=vwap.LastPrice})));
 return new(charts,number,wall,measuredCpu,alloc,count/wall,Percentile(latencies,.50),Percentile(latencies,.99),queries.Count,queryBytes,Percentile(queries,.50),Percentile(queries,.99),publisher.Metrics,semantic);
}
static double Percentile(List<double> x,double fraction){if(x.Count==0)return 0;var sorted=x.Order().ToArray();return sorted[(int)Math.Floor((sorted.Length-1)*fraction)];}
record Trial(bool ChartsEnabled,int Index,double WallSeconds,double CpuSeconds,long AllocatedBytes,double FramesPerSecond,double NativeFrameP50Microseconds,double NativeFrameP99Microseconds,int CacheQueries,long CacheBytes,double CacheQueryP50Milliseconds,double CacheQueryP99Milliseconds,BacktestingChartMetrics Publisher,string SemanticSha256);
sealed class PrefixReader(BacktestingChartPoint[] points):IBacktestingChartProjectionReader{
 public Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,CommittedMarketChartCursor? after,int limit,CancellationToken token){token.ThrowIfCancellationRequested();var previous=after is null?0:ulong.Parse(after.Identity);var rows=points.Where(p=>ulong.Parse(p.Identity)>previous&&p.SourceUtc<=context.LogicalUtc).Take(limit).ToArray();var last=rows.LastOrDefault();return Task.FromResult(new BacktestingChartProjectionBatch(last is null?after:new(last.SourceUtc,"price",last.Identity),rows.Length==limit,rows));}
}


