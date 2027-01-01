using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Explicit comparison route; legacy ResearchReplay is left intact. Input is independently prepared snapshots, never expected trades.</summary>
public static class HistoricalSnapshotComparisonRoute
{
 public const string InputOption="--snapshot-workflow-input";
 const int MaximumLineBytes=16*1024*1024;
 public static Task<int> RunAsync(string[] args,CancellationToken token=default)
  =>Task.FromException<int>(new InvalidOperationException("RESEARCH.OWNED_PROFILE_REQUIRED: SnapshotWorkflowResearchComparison requires the genuine CaseSnapshotWorker.v1 profile, package, clock, effect and PostgreSQL audit binding; standalone execution is not qualified."));
 // Component-only file adapter. The CLI cannot call this method or certify an owned research run.
 internal static async Task<int> RunComponentInputAsync(string[] args,CancellationToken token=default)
 {
  if(args.Length!=4||args[0]!=InputOption||args[2]!="--output")throw new ArgumentException("Use --snapshot-workflow-input <groups.jsonl> --output <empty-directory>.");
  var input=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[3]);
  if(!File.Exists(input))throw new FileNotFoundException("Snapshot comparison input is absent.",input);
  if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Comparison output must be empty; preserved research files cannot be overwritten.");
  Directory.CreateDirectory(output);var limits=new EsDailyCanonicalLimits(96,MaximumLineBytes,10000);
  var options=EsDailySnapshotJson.CreateOptions();long groups=0,decisions=0;
  using var evaluator=new HistoricalSnapshotWorkflowEvaluator(limits,TimeProvider.System,TimeSpan.FromSeconds(5),8,10000);
  await using var source=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
  await using var destination=new FileStream(Path.Combine(output,"decisions.jsonl.writing"),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
  using var sourceHash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  using var line=new MemoryStream();var chunk=new byte[65536];
  while(true){var read=await source.ReadAsync(chunk,token);if(read==0)break;sourceHash.AppendData(chunk,0,read);
   for(var i=0;i<read;i++){if(chunk[i]==10){await EvaluateLine();line.SetLength(0);}else{if(line.Length>=MaximumLineBytes)throw new InvalidDataException("RESEARCH.COMPARISON_GROUP_BYTE_LIMIT");line.WriteByte(chunk[i]);}}
  }
  if(line.Length>0)await EvaluateLine();await destination.FlushAsync(token);await destination.DisposeAsync();
  File.Move(Path.Combine(output,"decisions.jsonl.writing"),Path.Combine(output,"decisions.jsonl"),false);
  var report=new{schema="IFM.HistoricalSnapshotComparisonReceipt.v1",route=ResearchSnapshotRoutes.SnapshotWorkflowResearchComparison,inputSha256=Convert.ToHexStringLower(sourceHash.GetHashAndReset()),groups,decisions,
   financialActionsPerformed=false,observedMarketAndFinancialParityQualified=false,qualification="Actual same-C# decisions only. Independent source/model, legacy opportunity mapping, instruction, execution and accounting comparisons remain separately qualified."};
  await File.WriteAllBytesAsync(Path.Combine(output,"receipt.json"),JsonSerializer.SerializeToUtf8Bytes(report,options),token);return 0;
  async Task EvaluateLine(){
   if(line.Length==0)return;
   using var document=JsonDocument.Parse(line.ToArray(),new JsonDocumentOptions{MaxDepth=limits.MaxDepth});var root=document.RootElement;
   if(root.GetProperty("version").GetInt32()!=1||root.GetProperty("route").GetString()!=ResearchSnapshotRoutes.SnapshotWorkflowResearchComparison)throw new InvalidDataException("RESEARCH.COMPARISON_ROUTE_VERSION");
   var commandElements=root.GetProperty("commands").EnumerateArray().ToArray();if(commandElements.Length!=4)throw new InvalidDataException("RESEARCH.FOUR_EXACT_TARGETS_REQUIRED");
   var commands=commandElements.Select(e=>{
    var command=JsonSerializer.Deserialize<EvaluateEsDailyStrategySnapshotCommand>(e,options)??throw new InvalidDataException("Null command.");
    var verified=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(e.GetProperty("snapshot").GetRawText()),limits);return command with{Snapshot=verified};
   }).ToArray();
   var actual=await evaluator.EvaluateGroupAsync(commands,token);var bytes=JsonSerializer.SerializeToUtf8Bytes(actual,options);await destination.WriteAsync(bytes,token);await destination.WriteAsync(new byte[]{10},token);groups++;decisions+=actual.Decisions.Length;
  }
 }
}
