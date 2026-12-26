using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if(args.Length!=3||Directory.Exists(args[2]))throw new ArgumentException("manifest exactSHA NEW evidence directory");
Directory.CreateDirectory(args[2]);
var measurements=new RunMeasurement(Path.Combine(args[2],"process-measurement.json"));
var started=Stopwatch.GetTimestamp();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(120));
var raw=await File.ReadAllBytesAsync(args[0],deadline.Token);
if(Convert.ToHexStringLower(SHA256.HashData(raw))!=args[1])throw new InvalidDataException("MANIFEST_PIN");
var manifest=JsonSerializer.Deserialize<CampaignInputManifest>(raw,FaultScript.JsonOptions())??throw new InvalidDataException("MANIFEST_REQUIRED");
var prepared=await CampaignPreparation.PrepareAsync(manifest,deadline.Token);var loadMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
var context=prepared.Context;var before=Digest();
if(prepared.Source.Length!=13||context.LoadedBytes>64*1024*1024||context.Wave.Length*320L>8*1024*1024)throw new InvalidDataException("EXACT_SHORT_SOURCE_AND_INPUT_LIMITS");
var first=await new WaveRunner(FaultScriptDispatcher.NoFault,false).RunAsync(prepared,Guid.NewGuid(),token:deadline.Token);
var second=await new WaveRunner(FaultScriptDispatcher.NoFault,false).RunAsync(prepared,Guid.NewGuid(),token:deadline.Token);
var same=ReferenceEquals(context,prepared.Context)&&before.SequenceEqual(Digest());
var fresh=first.RunId!=second.RunId&&!first.Snapshots.Select(s=>s.Identity.EvaluationScopeId).Intersect(second.Snapshots.Select(s=>s.Identity.EvaluationScopeId)).Any();
foreach(var result in new[]{first,second})
{
 if(result.FinancialExecutionEnabled||result.SourceRows!=13||result.Snapshots.Length==0||result.Decisions.Length!=result.Snapshots.Length*5||result.Decisions.Any(d=>d.ExecutionStatus==EsDailyExecutionStatus.Failed)||result.WallMilliseconds>=120000)throw new InvalidDataException("PURE_WORKFLOW_COVERAGE");
 foreach(var group in result.Decisions.GroupBy(d=>d.Identity.EvaluationId))if(group.Count()!=5)throw new InvalidDataException("FIVE_OPERATORS");
}
var firstSignatures=Normalized(first);var secondSignatures=Normalized(second);
var equal=firstSignatures.SequenceEqual(secondSignatures);
if(!same||!fresh||!equal)
{
 measurements.ExitCode=1;await measurements.DisposeAsync();
 File.WriteAllText(Path.Combine(args[2],"failure.json"),JsonSerializer.Serialize(new{same,fresh,equal,First=Brief(first),Second=Brief(second),FirstSignatures=firstSignatures,SecondSignatures=secondSignatures},new JsonSerializerOptions{WriteIndented=true}));
 throw new InvalidDataException("CONTEXT_STATE_OR_DECISION_DRIFT");
}
var heapLimit=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
if(heapLimit!=64*1024*1024)throw new InvalidDataException("EXPLICIT_64_MIB_MANAGED_HEAP_BUDGET_REQUIRED");
measurements.ExitCode=0;await measurements.DisposeAsync();
using var metrics=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(args[2],"process-measurement.json"),deadline.Token));
var increment=metrics.RootElement.GetProperty("ConservativeWorkerIncrementBytes").GetInt64();
var passed=increment<=128*1024*1024&&metrics.RootElement.GetProperty("MeasurementFailures").GetInt64()==0;
var receipt=new{Schema="IM08.StrategyReplayMemory.Qualification.v1",Passed=passed,Scope="Strategy/replay process only, including prepared load and two same-C# source-to-snapshot/five-operator runs; no financial host, broker, audit database or whole-financial-case memory claim. Bare WaveRunner has no financial authority: actual risk input-unavailable decisions are reported, not risk-approved coverage.",FinancialExecution=false,FinancialPortsOpened=false,ManifestSha256=args[1],CaseSha256=manifest.Case.Sha256,SourceSha256=context.SourceSha256,context.LoadedBytes,PreparedInputLimitBytes=64*1024*1024,WaveRows=context.Wave.Length,LoaderConservativeWaveStorageBoundBytes=context.Wave.Length*320L,WaveInputLimitBytes=8*1024*1024,SourceRows=prepared.Source.Length,LoadMilliseconds=loadMs,WholeMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,ManagedHeapLimitBytes=heapLimit,IncrementLimitBytes=128*1024*1024,ActualConservativeProcessIncrementBytes=increment,IdleBoundary="Before reading manifest, loading prepared context or constructing either workflow; no baseline rebasing and no explicit GC.Collect.",SameContextReferenceAndInputDigestsUnchanged=same,FreshRunAndWorkflowScope=fresh,DecisionSignaturesEqual=true,First=Brief(first),Second=Brief(second),Measurements=metrics.RootElement.Clone(),DevelopmentStarted=false,AggregateFinancialMemoryQualified=false};
File.WriteAllText(Path.Combine(args[2],"qualification.json"),JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(receipt));
if(!passed)throw new InvalidDataException("STRATEGY_REPLAY_INCREMENT_EXCEEDS_128_MIB_OR_COUNTER_FAILURE");
string[] Digest()=>context.Inputs.OrderBy(p=>p.Key).Select(p=>p.Key+":"+Convert.ToHexStringLower(SHA256.HashData(p.Value.Bytes.AsSpan()))).ToArray();
string Signature(EsDailyOperatorResult r)=>$"{r.Identity.StrategyCode}/{r.Operator}/{r.ExecutionStatus}/{r.BusinessDecision}/{r.ReasonCode}";
object Brief(WaveRunResult r)=>new{r.RunId,r.SourceRows,r.ItiTriggers,r.PriceMilestoneTriggers,SnapshotCount=r.Snapshots.Length,DecisionCount=r.Decisions.Length,r.WallMilliseconds,r.AllocatedBytes,r.ManagedHeapBytes,r.IdlePrivateBytes,r.SampledPeakPrivateBytes,r.SampledIncrementBytes,r.ExecutionOutcome,DecisionStatuses=r.Decisions.GroupBy(d=>new{d.Operator,d.ExecutionStatus,d.BusinessDecision,d.ReasonCode}).Select(g=>new{g.Key,Count=g.Count()}).ToArray()};

// The workflow actors interleave callbacks; compare the same causal source/strategy/operator.
string[] Normalized(WaveRunResult r)
{
 var snapshots=r.Snapshots.ToDictionary(s=>s.Identity.EvaluationId);
 return r.Decisions.Select(d=>new{Decision=d,Ordinal=long.Parse(snapshots[d.Identity.EvaluationId].ObservationCut.Value!.SourceOrdinal.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture)})
 .OrderBy(x=>x.Ordinal).ThenBy(x=>x.Decision.Identity.StrategyCode).ThenBy(x=>x.Decision.Operator).Select(x=>x.Ordinal+"/"+Signature(x.Decision)).ToArray();
}
