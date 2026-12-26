using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class PreparedWaveTests
{
 [Fact]public async Task Prepared_full_wave_keeps_all_inputs_available_and_NoFault_preserves_actual_five_stage_results()
 {
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(110));var whole=Stopwatch.StartNew();var prepared=await Prepare();var loadMilliseconds=whole.Elapsed.TotalMilliseconds;
  var observed=await new WaveRunner().RunAsync(prepared,Guid.NewGuid(),token:deadline.Token);
  await File.WriteAllTextAsync(Path.Combine(Work,"candidate-data-diagnostic-"+Guid.NewGuid().ToString("N")+".json"),JsonSerializer.Serialize(new{First=observed.Decisions.Where(d=>d.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).Take(5).Select(d=>new{d.Operator,d.ReasonCode,d.Explanation}),Missing=observed.Decisions.Where(d=>d.Operator!=EsDailyOperator.RiskManagement&&d.BusinessDecision is EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable).Select(d=>new{d.Identity.StrategyCode,d.Operator,d.ReasonCode,d.Explanation}),observed.WallMilliseconds,observed.SampledIncrementBytes}));
  var plain=await new WaveRunner(FaultScriptDispatcher.NoFault,false).RunAsync(prepared,Guid.NewGuid(),token:deadline.Token);
  foreach(var result in new[]{observed,plain}){
   Assert.False(result.FinancialExecutionEnabled);Assert.Equal(160,result.Snapshots.Length);Assert.Equal(800,result.Decisions.Length);Assert.Empty(result.FaultEvidence);
   var bull=result.Decisions.Where(d=>d.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).ToArray();
   Assert.DoesNotContain(bull,d=>d.Operator!=EsDailyOperator.RiskManagement&&d.BusinessDecision is EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable);
   var firstId=result.Snapshots.First(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).Identity.EvaluationId;
   var first=bull.Where(d=>d.Identity.EvaluationId==firstId).OrderBy(d=>d.Operator).ToArray();
   Assert.Equal(new EsDailyBusinessDecision?[]{EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Selected,EsDailyBusinessDecision.Composed},first.Take(4).Select(d=>d.BusinessDecision));
   Assert.Equal("RM.INPUT_UNAVAILABLE",first[4].ReasonCode); // No actual financial owner in this nonfinancial host.
   Assert.Contains(bull,d=>d.Operator==EsDailyOperator.TradeSelection&&d.BusinessDecision==EsDailyBusinessDecision.NotEligible);
   Assert.DoesNotContain(result.Decisions,d=>d.ExecutionStatus==EsDailyExecutionStatus.Failed);
   Assert.True(result.WallMilliseconds<120000);Assert.True(result.SampledIncrementBytes<128*1024*1024);
   foreach(var group in result.Decisions.GroupBy(d=>d.Identity.EvaluationId)){var ordered=group.OrderBy(d=>d.Operator).ToArray();Assert.Equal(5,ordered.Length);for(var i=0;i<5;i++)Assert.Equal(i,ordered[i].PreviousResults.Length);}
  }
  Assert.Equal(plain.Decisions.Select(d=>(d.Identity.StrategyCode,d.Operator,d.BusinessDecision,d.ReasonCode)).OrderBy(x=>x.StrategyCode).ThenBy(x=>x.Operator).ThenBy(x=>x.ReasonCode),observed.Decisions.Select(d=>(d.Identity.StrategyCode,d.Operator,d.BusinessDecision,d.ReasonCode)).OrderBy(x=>x.StrategyCode).ThenBy(x=>x.Operator).ThenBy(x=>x.ReasonCode));
  var path=Path.Combine(Work,"prepared-candidate-NoFault-"+Guid.NewGuid().ToString("N")+".json.gz");
  await using(var target=new FileStream(path,FileMode.CreateNew,FileAccess.Write))await using(var zip=new GZipStream(target,CompressionLevel.Fastest))await JsonSerializer.SerializeAsync(zip,observed,EsDailySnapshotJson.CreateOptions(),deadline.Token);
  Assert.True(new FileInfo(path).Length<=16*1024*1024);whole.Stop();
  await File.WriteAllTextAsync(path+".summary.json",JsonSerializer.Serialize(new{Passed=true,Scope="Nonfinancial; actual candidate policies + predeclared synthetic publications + NoFault versus null observer",Evidence=path,CaseWallMilliseconds=whole.Elapsed.TotalMilliseconds,LoadMilliseconds=loadMilliseconds,observed.WallMilliseconds,observed.SourceRows,observed.ItiTriggers,Snapshots=observed.Snapshots.Length,Decisions=observed.Decisions.Length,observed.IdlePrivateBytes,observed.SampledPeakPrivateBytes,observed.SampledIncrementBytes,observed.AllocatedBytes,EvidenceBytes=new FileInfo(path).Length}));
 }
}
