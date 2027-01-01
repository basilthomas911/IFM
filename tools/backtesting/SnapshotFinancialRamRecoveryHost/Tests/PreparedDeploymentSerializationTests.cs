using MessagePack;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace Ifm.SnapshotFinancialRamRecoveryHost.Tests;

public sealed class PreparedDeploymentSerializationTests
{
 [Fact]
 public void Cold_prepared_deployment_hash_uses_explicit_standard_contracts_including_stop_policy()
 {
  // No global resolver initialization or runtime/service startup is permitted for this cold authoring boundary.
  var input=new BacktestingPreparedDeploymentInput(new EsDailyDeploymentRequest(),
   new EsDailyMorningGuardParameterSet{Version=1,HistoryFenceHash=new string('a',64)},
   new EsDailyStopRiskPolicy(1,.02m,2m,2));
  var bytes=MessagePackSerializer.Serialize(input,MessagePackSerializerOptions.Standard);
  var restored=MessagePackSerializer.Deserialize<BacktestingPreparedDeploymentInput>(bytes,MessagePackSerializerOptions.Standard);
  Assert.Equal(input.StopRiskPolicy,restored.StopRiskPolicy);
  Assert.Equal(input.Guard,restored.Guard);
  Assert.Equal(bytes,MessagePackSerializer.Serialize(restored,MessagePackSerializerOptions.Standard));
  Assert.Equal(EsDailyDeploymentCommands.Hash(input),EsDailyDeploymentCommands.Hash(restored));
  Assert.NotEqual(EsDailyDeploymentCommands.Hash(input),EsDailyDeploymentCommands.Hash(input with{StopRiskPolicy=input.StopRiskPolicy with{ExecutionAllowanceTicks=3}}));
  Assert.NotEqual(EsDailyDeploymentCommands.Hash(input),EsDailyDeploymentCommands.Hash(input with{Guard=input.Guard with{Version=2}}));
 }
}