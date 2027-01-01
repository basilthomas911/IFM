using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static async Task<int> PreviewStoneXAsync(string payloadPath,string configurationPath,string outputDirectory,bool morningBull=false)
 {
  // Pure calculation preflight: no application root, database, NATS, broker, grant or owner.
  var bytes=File.ReadAllBytes(payloadPath);var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes,Json)!;
  var saved=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(configurationPath),Json)!;
  var strategy=morningBull?EsDailyStrategyCode.MorningBull:EsDailyStrategyCode.MorningBear;
  if(!saved.SelectedStrategies.SequenceEqual([strategy.ToString()]))throw new InvalidDataException("Explicit single-strategy preflight selection required.");
  var sha=Convert.ToHexStringLower(SHA256.HashData(bytes));
  var prepared=new BacktestingPreparedResidentContext(Guid.NewGuid(),saved.Definition.ProfileId,saved.Definition.Revision,payload.SessionDate,sha,payload,bytes.Length,saved.Definition);
  var results=new RuntimeResults();var run=new BacktestingResidentRunContext(Guid.NewGuid(),1,prepared.PreparedSessionId,prepared.Revision,[strategy.ToString()],new BacktestingStartInput(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,morningBull?100000:250000,sha,sha)){SourceEpoch=Guid.NewGuid(),Results=results};
  var result=await new BacktestingTypedPreparedWorkflowRunner(prepared).RunAsync(run,CancellationToken.None);
  var batches=results.Batches.Select(batch=>{var wire=EsDailyRuntimeWireMaterializer.Materialize(batch.Result,new(128,1048576,100000),batch.PayloadMaterializer);return new BacktestingResidentResultBatch(batch.Sequence,wire.Snapshots,wire.Decisions){FinancialHandoff=wire.FinancialHandoff,DecisionSequenceVersion=2};}).ToArray();
  Directory.CreateDirectory(outputDirectory);File.WriteAllBytes(Path.Combine(outputDirectory,"preview-result.json"),JsonSerializer.SerializeToUtf8Bytes(result,Json));
  File.WriteAllBytes(Path.Combine(outputDirectory,"preview-workflow.json"),JsonSerializer.SerializeToUtf8Bytes(batches,EsDailySnapshotJson.CreateOptions()));
  var selected=results.Batches.SelectMany(b=>b.Result.Decisions).Count(d=>d.Snapshot.Strategy==strategy&&d.BusinessDecision==EsDailyBusinessDecision.Selected);
  var required=!morningBull&&payload.ReplayRecords.Length==20?2:1;
  var composed=results.Batches.SelectMany(b=>b.Result.Decisions).Count(d=>d.Snapshot.Strategy==strategy&&d.BusinessDecision==EsDailyBusinessDecision.Composed);
  var riskUnavailable=results.Batches.SelectMany(b=>b.Result.Decisions).Count(d=>d.Snapshot.Strategy==strategy&&d.Operator==EsDailyOperator.RiskManagement&&d.ReasonCode=="RM.INPUT_UNAVAILABLE");
  Console.WriteLine(JsonSerializer.Serialize(new{Contract=morningBull?"MorningBull.SourceCalculationPreflight.v1":"StoneX.SourceCalculationPreflight.v1",FinancialExecutionEnabled=false,Strategy=strategy.ToString(),Selected=selected,Composed=composed,SelectedMorningBear=morningBull?(int?)null:selected,ComposedMorningBear=morningBull?(int?)null:composed,RiskFinancialInputUnavailable=riskUnavailable,RequiredSelections=required,Result=result},Json));return selected==required&&composed==required&&riskUnavailable==required?0:3;
 }
}
