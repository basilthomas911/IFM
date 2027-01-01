using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentExpandedBudgetTests
{
 [Fact]public void Measured_morning_expanded_bytes_fit_one_gibibyte_without_allocating_the_payload()
 {
  const long measured=616347836;Assert.True(measured>BacktestingResidentMultipartArchive.HistoricalExpandedBytes);
  BacktestingResidentMultipartArchive.RequireExpandedBudget(BacktestingResidentMultipartArchive.MaximumExpandedBytes,measured);
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireExpandedBudget(BacktestingResidentMultipartArchive.HistoricalExpandedBytes,measured));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireExpandedBudget(BacktestingResidentMultipartArchive.MaximumExpandedBytes,BacktestingResidentMultipartArchive.MaximumExpandedBytes+1));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireExpandedBudget(BacktestingResidentMultipartArchive.MaximumExpandedBytes+1,measured));
  Assert.Equal(32L*1024*1024,BacktestingResidentMultipartArchive.MaximumPartExpandedBytes);Assert.Equal(64L*1024*1024,BacktestingResidentResultsFileStore.MaximumArtifactBytes);
 }
 [Fact]public void Historical_manifest_without_declared_limit_keeps_original_512_mibibyte_bound()
 {
  var json=EsDailySnapshotJson.CreateOptions();var manifest=new BacktestingResidentMultipartArchive.Manifest("fixture",null!,Guid.Empty,[],0){ExpandedByteLimit=BacktestingResidentMultipartArchive.MaximumExpandedBytes};
  var node=JsonSerializer.SerializeToNode(manifest,json)!;node.AsObject().Remove("expandedByteLimit");var old=JsonSerializer.Deserialize<BacktestingResidentMultipartArchive.Manifest>(node.ToJsonString(),json)!;
  Assert.Equal(BacktestingResidentMultipartArchive.HistoricalExpandedBytes,old.ExpandedByteLimit);
  BacktestingResidentMultipartArchive.RequireExpandedBudget(old.ExpandedByteLimit,old.ExpandedByteLimit);
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireExpandedBudget(old.ExpandedByteLimit,old.ExpandedByteLimit+1));
 }
}
