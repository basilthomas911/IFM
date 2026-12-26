using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

namespace Ifm.ResearchRetainedComposition;

/// <summary>One supplied snapshot group through the existing C# decision workflow.
/// No scenario executor, history/source generator, broker handoff or financial port.</summary>
internal static class PreparedCaseDecisionRun
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 public static async Task<int> RunAsync(string[] args)
 {
  if(args.Length!=4)throw new ArgumentException("--prepared-case <case.json> <SHA256> <NEW-output-dir>");
  var path=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[3]);
  if(args[2].Length!=64||!args[2].All(char.IsAsciiHexDigitLower))throw new InvalidDataException("Exact case SHA256 required");
  if(Directory.Exists(output)||File.Exists(output))throw new IOException("Fresh output directory required");
  byte[] bytes;using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
  {if(file.Length is <1 or >4194304)throw new InvalidDataException("Bounded prepared case required");bytes=new byte[(int)file.Length];file.ReadExactly(bytes);}
  if(Hash(bytes)!=args[2])throw new InvalidDataException("Prepared case bytes do not match the requested pin");
  var authored=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,Json)??throw new InvalidDataException("Prepared case required");
  if(authored.Snapshots.Length!=4||authored.Snapshots.Select(s=>s.Identity.GroupId).Distinct().Count()!=1||!authored.Snapshots.Select(s=>s.Identity.StrategyCode).ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>()))throw new InvalidDataException("Exactly one group with all four strategy targets required");
  var commands=authored.Snapshots.Select(s=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),s,s.PriorContext.Value??new(),authored.Clock,"PreparedCaseDecisionOnly.v1")).ToArray();
  Directory.CreateDirectory(output);
  Write(output,"input.json",new{Contract="PreparedCaseDecisionOnly.Input.v1",Case=new{Path=path,Bytes=bytes.Length,Sha256=args[2]},Snapshots=4,Groups=1,ScenarioExecuted=false,ReferencedSourceFilesRead=false,OracleRead=false,FinancialHandoffAvailable=false});
  var watch=Stopwatch.StartNew();
  using var workflow=new HistoricalResearchWorkflowRunner(Limits,TimeProvider.System,TimeSpan.FromSeconds(5),4,1000);
  var outcome=await workflow.EvaluateAsync(commands);watch.Stop();
  Write(output,"actual-workflow.json",outcome.Actual);
  if(outcome.Actual.FinancialActionsPerformed||outcome.BrokerHandoffAvailable||outcome.Actual.Decisions.Length!=20)throw new InvalidDataException("Decision-only workflow contract violated");
  foreach(var snapshot in authored.Snapshots)
  {
   var decisions=outcome.Actual.Decisions.Where(d=>d.Identity==snapshot.Identity&&d.SnapshotHash==snapshot.SnapshotHash).ToArray();
   if(decisions.Length!=5||!decisions.Select(d=>d.Operator).ToHashSet().SetEquals(Enum.GetValues<EsDailyOperator>())||decisions.Any(d=>string.IsNullOrWhiteSpace(d.ReasonCode)||string.IsNullOrWhiteSpace(d.Explanation)))throw new InvalidDataException("Five actual operator decisions and explanations required per target");
  }
  var prepared=outcome.Prepared.Select(p=>new{Strategy=p.Snapshot.Identity.StrategyCode,p.Snapshot.SnapshotHash,SelectionDecisionId=p.Selection.DecisionId,CompositionDecisionId=p.Composition.DecisionId,RiskDecisionId=p.Risk.DecisionId,Instruction=p.Instruction,RiskProposal=EsDailySnapshotRiskProposalCodec.Read(p.Risk),SubmissionState="PreparedIntentOnly",TradeSubmitted=false,BrokerHandoffAvailable=false}).ToArray();
  if(prepared.Any(p=>p.RiskProposal.SuppliesFinancialAuthority))throw new InvalidDataException("Prepared proposal cannot supply financial authority");
  Write(output,"prepared-intents.json",new{Contract="PreparedCaseDecisionOnly.Intents.v1",Prepared=prepared,FinancialActionsPerformed=false,TradeSubmitted=false});
  Write(output,"operator-decisions.json",outcome.Actual.Decisions.Select(d=>new{Strategy=d.Identity.StrategyCode,d.Operator,d.ExecutionStatus,d.BusinessDecision,d.ReasonCode,d.Explanation,d.DecisionId,d.SnapshotHash,SubmissionState=d.Operator==EsDailyOperator.RiskManagement&&d.BusinessDecision==EsDailyBusinessDecision.RiskApproved?"CapturedRiskProposalAccepted_NotSubmitted":"NoSubmissionByThisRunner"}));
  var text=new StringBuilder("# Prepared snapshot decisions\n\nThese are actual C# workflow decisions. RiskApproved means accepted captured risk evidence; this runner has no submission handoff.\n");
  foreach(var group in outcome.Actual.Decisions.GroupBy(d=>d.Identity.StrategyCode))
  {text.Append("\n## ").Append(group.Key).Append("\n\n");foreach(var d in group.OrderBy(d=>d.Operator))text.Append("- ").Append(d.Operator).Append(": ").Append(d.ExecutionStatus).Append(" / ").Append(d.BusinessDecision).Append(" — ").Append(d.ReasonCode).Append(": ").Append(d.Explanation.Replace("\r"," ").Replace("\n"," ")).Append('\n');}
  File.WriteAllText(Path.Combine(output,"explanations.md"),text.ToString());
  var modules=new[]{typeof(PreparedCaseDecisionRun).Assembly,typeof(HistoricalResearchWorkflowRunner).Assembly,typeof(EsDailySnapshotCase).Assembly,typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotWorkflow).Assembly}.Distinct().Select(a=>new{Assembly=a.GetName().Name,Path=a.Location,Sha256=Hash(File.ReadAllBytes(a.Location)),Mvid=a.ManifestModule.ModuleVersionId}).ToArray();
  Write(output,"receipt.json",new{Contract="PreparedCaseDecisionOnly.Result.v1",Completed=true,Seconds=watch.Elapsed.TotalSeconds,Groups=1,Snapshots=4,OperatorDecisions=20,PreparedIntents=prepared.Length,PreparedStrategies=prepared.Select(p=>p.Strategy).ToArray(),SameCSharpWorkflow=true,SnapshotsModified=false,FinancialHandoffAvailable=false,FinancialActionsPerformed=false,FinancialAuthoritySupplied=false,TradeSubmitted=false,HistoryImported=false,RawMarketReplayPerformed=false,ScenarioExecuted=false,OracleRead=false,FullLifecycleQualified=false,Modules=modules});
  Console.WriteLine($"Completed one prepared group: 20 actual decisions, {prepared.Length} prepared intents; no financial submission. {watch.Elapsed.TotalSeconds:F3}s");return 0;
 }
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static void Write<T>(string output,string name,T value){using var file=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(file,value,Json);}
}
