using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed class MorningBullPreparedChainTests
{
 [Fact]public async Task ActualRetainedSourceUsesSameTwentyOperatorsAndSeparatesEntryCapFromFixedExitTarget()
 {
  var root=FindRoot();var path=Path.Combine(root,".artifacts/research-parity/corpus-four-session-milestone-v1/2024-12-04-ES20241220/workflow.ndjson");ResearchWorkflowGroupOutcome? retained=null;
  foreach(var line in File.ReadLines(path)){var group=JsonSerializer.Deserialize<ResearchWorkflowGroupOutcome>(line,EsDailySnapshotJson.CreateOptions())!;if(group.Actual.Snapshots.Any(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&s.ObservationCut.Value!.SourceOrdinal.Value!.ExactText=="112351")){retained=group;break;}}
  Assert.NotNull(retained);var original=retained!.Actual.Snapshots;var s=original[0];var cut=long.Parse(s.ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText!);var declaration=Path.Combine(root,".artifacts/research-parity-v15/current-candidate-model-declaration-v1.json");var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(declaration)));Assert.Equal("477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587",hash);
  // Rebind only code-owned implementation provenance through the existing normal pure projection for the newly compiled Domain.
  var recipe=new ResearchPolicyRecipe(ResearchPolicyRecipe.Model,hash,1,2,.05m,2m,2,100000m,new(){ParameterSetId=Guid.Parse("dca81756-7fbd-46a5-b0e5-63ddfb310764"),Version=1,AccountAlias="ResearchSimulation",FundId=1,PortfolioId=1,MaximumContracts=1});var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);
  var policy=ResearchPolicyRecipeProjection.Create(recipe,s.Configuration.Value!,s.Identity.Namespace,s.Identity.EvaluationScopeId,"ES20241220",new(2024,12,4),cut-1,cut+86_400_000_000_000,limits);
  var snapshots=original.Select(x=>{var prior=EsDailyProtectionConstructionRecipeCodec.Read(x.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],EsDailyProtectionConstructionRecipeCodec.Limits);var construction=EsDailySnapshotProtectionPublication.Create(prior.StrategyCode,prior.PolicyId,prior.ProfileId,prior.ProfilePayloadSha256,prior.ConfigurationSha256,prior.PublishedDrawdownUsd,limits);var y=x with{SnapshotHash=null,Extensions=x.Extensions.SetItem("ES.Daily.ResolvedMarketCalculationPolicy.v1",policy.Publication.Targets[x.Identity.StrategyCode].Extensions["ES.Daily.ResolvedMarketCalculationPolicy.v1"]).SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,construction)};return y with{SnapshotHash=EsDailySnapshotWire.Hash(y,limits)};}).ToArray();
  var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","ResearchEntryCapPreparedChain.v1",ExactText:"1");var clock=new EsDailyClockMapping("Identity","1","UTC","UTC","UTC",n,n,n,n);using var runner=new HistoricalResearchWorkflowRunner(limits,TimeProvider.System,TimeSpan.FromSeconds(5),16,100);var actual=await runner.EvaluateAsync(snapshots.Select(x=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),x,x.PriorContext.Value??new(),clock,"ActualEntryCapComponent")).ToArray());
  Assert.Equal(20,actual.Actual.Decisions.Length);Assert.All(actual.Actual.Decisions,d=>Assert.Equal(EsDailyExecutionStatus.Evaluated,d.ExecutionStatus));var evidence=Path.Combine(root,".artifacts/research-parity/logical-entry-cap-component-probes",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(evidence);File.WriteAllText(Path.Combine(evidence,"actual.json"),JsonSerializer.Serialize(actual,EsDailySnapshotJson.CreateOptions()));Assert.True(actual.Prepared.Length==1,evidence+" :: "+string.Join(" | ",actual.Actual.Decisions.Select(d=>d.Identity.StrategyCode+"/"+d.Operator+"/"+d.ReasonCode+"/"+d.Explanation)));var prepared=actual.Prepared[0];Assert.Equal(EsDailyStrategyCode.MorningBull,prepared.Snapshot.Identity.StrategyCode);var wave=prepared.Snapshot.MorningBull.Value!.Wave.Value!;var dc=decimal.Parse(wave.Dc.Value!.Price.Value!.ExactText!);var threshold=BitConverter.UInt64BitsToDouble(Convert.ToUInt64(wave.LockedThreshold.Value!.BitsHex,16));var expected=EsDailyCalculations.MorningBullLogicalEntryCap(dc,threshold);
  Assert.Equal(expected,prepared.Entry.LogicalTarget);Assert.Equal(expected,prepared.Instruction.LogicalTarget);Assert.Null(prepared.Instruction.ExecutableTarget);Assert.Equal("NativeUpExtension",prepared.Instruction.NativeExitRule);Assert.Equal(EsDailyBusinessDecision.RiskApproved,prepared.Risk.BusinessDecision);Assert.False(actual.Actual.FinancialActionsPerformed);
 }
 static string FindRoot(){var path=AppContext.BaseDirectory;while(path is not null&&!File.Exists(Path.Combine(path,".artifacts/sp14/archive-manifest.json")))path=Directory.GetParent(path)?.FullName;return path??throw new DirectoryNotFoundException("Candidate root required");}
}



