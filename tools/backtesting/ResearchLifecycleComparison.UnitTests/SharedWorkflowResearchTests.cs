using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class SharedWorkflowResearchTests
{
 [Fact]public async Task Preserved_sp10_group_uses_actual_shared_operators_without_financial_ports()
 {
  var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));var path=Path.Combine(root,".artifacts/sp10/cases/morning-bull-profit-opening-v3-20261219T201651579930Z/case.json");
  var authored=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(path),EsDailySnapshotJson.CreateOptions())!;
  using var runner=new HistoricalResearchWorkflowRunner(new(128,4*1024*1024,10000),TimeProvider.System,TimeSpan.FromSeconds(5),4,100);
  var commands=authored.Snapshots.Select(s=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),s,s.PriorContext.Value??new(),authored.Clock,"controlled-shared-workflow-proof")).ToArray();
  var result=await runner.EvaluateAsync(commands);Directory.CreateDirectory(Path.Combine(root,".artifacts/research-parity"));File.WriteAllBytes(Path.Combine(root,".artifacts/research-parity/component-shared-group-v1.json"),JsonSerializer.SerializeToUtf8Bytes(result,EsDailySnapshotJson.CreateOptions()));Assert.Equal(20,result.Actual.Decisions.Length);Assert.Equal(4,result.Actual.Decisions.Select(x=>x.Identity.StrategyCode).Distinct().Count());Assert.All(result.Actual.Decisions,d=>Assert.Equal(EsDailyExecutionStatus.Evaluated,d.ExecutionStatus));Assert.False(result.Actual.FinancialActionsPerformed);Assert.False(result.BrokerHandoffAvailable);Assert.True(result.ResearchSimulationOnly);var health=new ResearchActualHealthAccumulator();health.Record(result);Assert.True(health.Capture().TechnicalStops>0);
 }
}
