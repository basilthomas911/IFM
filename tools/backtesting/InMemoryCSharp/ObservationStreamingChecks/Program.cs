using System.Diagnostics;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if(args.Length==3&&args[0]=="--representative")
{
 if(Directory.Exists(args[2]))throw new ArgumentException("NEW representative directory required");
 Directory.CreateDirectory(args[2]);
 await using var measured=new RunMeasurement(Path.Combine(args[2],"process-measurement.json"));
 var began=Stopwatch.GetTimestamp();var allocatedBefore=GC.GetTotalAllocatedBytes(true);
 using var source=JsonDocument.Parse(await File.ReadAllBytesAsync(args[1]));
 var facts=source.RootElement.GetProperty("facts").Deserialize<FinancialObservedWorkflowFacts>(EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("actual facts required");
 if(facts.Snapshots.Length!=4||facts.Results.Length!=20)throw new InvalidDataException("actual four/five group required");
 for(var i=0;i<9;i++)await FinancialWorkflowObservationFile.WriteAsync(Path.Combine(args[2],$"group-{i}.json"),new{Facts=facts},4*1024*1024,default);
 var representativeReceipt=new{Schema="IM08.RepresentativeTypedObservation.Serialization.v1",Passed=true,Iterations=9,ActualSnapshotCount=facts.Snapshots.Length,ActualDecisionCount=facts.Results.Length,AllocatedBytes=GC.GetTotalAllocatedBytes(true)-allocatedBefore,PhysicalMilliseconds=Stopwatch.GetElapsedTime(began).TotalMilliseconds,ManagedHeapBudgetBytes=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,FinancialExecution=false,InfrastructureStarted=false,Scope="Pure repeated serialization of retained actual typed snapshots and operator decisions; no workflow, audit append, financial host or whole-case memory qualification."};
 File.WriteAllText(Path.Combine(args[2],"result.json"),JsonSerializer.Serialize(representativeReceipt,new JsonSerializerOptions{WriteIndented=true}));measured.ExitCode=0;Console.WriteLine(JsonSerializer.Serialize(representativeReceipt));return;
}
if(args.Length!=1||Directory.Exists(args[0]))throw new ArgumentException("NEW evidence directory required");
Directory.CreateDirectory(args[0]);var checks=0;
void Check(bool condition){if(!condition)throw new InvalidDataException("CHECK_"+(checks+1));checks++;}
var value=new{Text="<&é\n",Facts=new[]{1,2,3},Flag=true};
var expected=JsonSerializer.SerializeToUtf8Bytes(value,EsDailySnapshotJson.CreateOptions());
var exact=Path.Combine(args[0],"exact.json");
await FinancialWorkflowObservationFile.WriteAsync(exact,value,expected.Length,default);
Check(File.ReadAllBytes(exact).AsSpan().SequenceEqual(expected));
try{await FinancialWorkflowObservationFile.WriteAsync(exact,new{Changed=true},1024,default);throw new Exception("overwrote");}catch(IOException){checks++;}
Check(File.ReadAllBytes(exact).AsSpan().SequenceEqual(expected));
var overflow=Path.Combine(args[0],"overflow.json");
try{await FinancialWorkflowObservationFile.WriteAsync(overflow,value,expected.Length-1,default);throw new Exception("overflow accepted");}catch(InvalidDataException){checks++;}
Check(!File.Exists(overflow)&&Directory.GetFiles(args[0],"*.partial").Length==0);
foreach(var maximum in new[]{0,33554433})
{try{await FinancialWorkflowObservationFile.WriteAsync(overflow,value,maximum,default);throw new Exception("bound accepted");}catch(InvalidDataException){checks++;}}
using(var canceled=new CancellationTokenSource())
{canceled.Cancel();try{await FinancialWorkflowObservationFile.WriteAsync(overflow,value,1024,canceled.Token);throw new Exception("cancel accepted");}catch(OperationCanceledException){checks++;}}
Check(!File.Exists(overflow)&&Directory.GetFiles(args[0],"*.partial").Length==0);
var large=new{Text=new string('x',3*1024*1024)};
// Warm the same serializer and file APIs before observing cumulative allocation.
await FinancialWorkflowObservationFile.WriteAsync(Path.Combine(args[0],"warm.json"),large,4*1024*1024,default);
var started=Stopwatch.GetTimestamp();var before=GC.GetTotalAllocatedBytes(true);
await FinancialWorkflowObservationFile.WriteAsync(Path.Combine(args[0],"large.json"),large,4*1024*1024,default);
var allocated=GC.GetTotalAllocatedBytes(true)-before;
using(var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(args[0],"large.json"))))Check(json.RootElement.GetProperty("text").GetString()==large.Text);
Check(allocated<1024*1024); // No whole3MiB MemoryStream backing array plus ToArray copy.
Check(Directory.GetFiles(args[0],"*.partial").Length==0);
var receipt=new{Schema="IM08.ObservationStreaming.Checks.v1",Passed=true,Checks=checks,LargePayloadCharacters=large.Text.Length,LargeWriteAllocatedBytes=allocated,LargeWriteMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,ExactWirePreserved=true,CreateNewPreserved=true,OverflowAndCancellationPublishNoFinal=true,FinancialExecution=false,InfrastructureStarted=false};
File.WriteAllText(Path.Combine(args[0],"result.json"),JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(receipt));

