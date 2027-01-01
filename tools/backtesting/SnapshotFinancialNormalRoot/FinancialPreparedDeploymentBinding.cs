using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
[MessagePack.MessagePackObject]
public sealed record FinancialPreparedDeploymentInputBody([property:MessagePack.Key(0)] EsDailyDeploymentRequest Request,[property:MessagePack.Key(1)] EsDailyMorningGuardParameterSet Guard)
{
 [MessagePack.Key(2),MessagePack.MessagePackFormatter(typeof(FinancialPreparedStopRiskPolicyFormatter)),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyStopRiskPolicy? StopRiskPolicy{get;init;}
}
public sealed class FinancialPreparedDeploymentBinding:IEsDailyPreparedDeploymentScope
{
 public PreparedReadOnlySourceScope Sources{get;}
 public FinancialPreparedExitAtrSeed? SelectedExitAtrSeed{get;init;}
 public bool RequiresEntryThresholdNativeCapture=>RequiresEntryThresholdCapture(caseFile);
 internal static bool RequiresEntryThresholdCapture(WorkerPinnedFile pinnedCase)
 {
  var limits=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits(128,4194304,100000);
  return Ifm.SnapshotFinancialOwnedInvocation.FinancialMaterializedCaseRules.ReadTemplateSnapshots(pinnedCase).Any(s=>s.Identity.StrategyCode==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyStrategyCode.MorningBull&&s.Extensions.TryGetValue(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyProtectionConstructionRecipeCodec.ExtensionKey,out var node)&&EsDailyExitPolicyVersions.IsEntryThresholdDual(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyProtectionConstructionRecipeCodec.Read(node,limits).ExitPolicyVersion));
 }
 public EsDailyStopRiskPolicy StopRiskPolicy=>body.StopRiskPolicy??throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.EXPLICIT_STOP_POLICY_REQUIRED");
 readonly FinancialPreparedDeploymentInputBody body;
 readonly WorkerPinnedFile caseFile,data;readonly AttemptSupervisor owner;readonly SnapshotFinancialClock clock;
 public FinancialPreparedDeploymentBinding(PreparedReadOnlySourceScope sources,WorkerPinnedFile caseFile,WorkerPinnedFile preparedData,AttemptSupervisor owner,SnapshotFinancialClock clock)
 {Sources=sources;this.caseFile=caseFile;data=preparedData;this.owner=owner;this.clock=clock;Require(clock,owner);if(data.Bytes>4194304)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.BODY_BYTE_BOUND");body=System.Text.Json.JsonSerializer.Deserialize<FinancialPreparedDeploymentInputBody>(File.ReadAllBytes(data.Path),TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.BODY_REQUIRED");if(body.Request.PreparedConfiguration is not null)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.BODY_HASH_CYCLE_FORBIDDEN");FinancialPreparedRiskPolicy.RequireRequest(body.Request,body.StopRiskPolicy);}
 internal void Require(SnapshotFinancialClock actual,AttemptSupervisor original)
 {
  Sources.RequireCurrent();owner.RequireAdmission();Sources.RequireBoundFile(caseFile.Path,caseFile.Bytes,caseFile.Sha256);Sources.RequireBoundFile(data.Path,data.Bytes,data.Sha256);
  if(SelectedExitAtrSeed is{} seed){seed.Validate();Sources.RequireBoundFile(seed.CompletedBars.Path,seed.CompletedBars.Bytes,seed.CompletedBars.Sha256);}
  if(!ReferenceEquals(clock,actual)||!ReferenceEquals(owner,original)||Sources.Receipt.RunId!=clock.RunId||Sources.Receipt.ControlGeneration!=owner.Identity.Generation||Sources.Receipt.SourceGeneration!=clock.Generation||Sources.Receipt.FinancialReady)throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.ACTUAL_HELD_SCOPE_REQUIRED");
 }
 internal void RequireCase(WorkerPinnedFile original){if(original!=caseFile)throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.ORIGINAL_INVOCATION_CASE_REQUIRED");}
 internal static void RequireBody(FinancialPreparedDeploymentInputBody expected,EsDailyDeploymentRequest request)
 {
  var prepared=request.PreparedConfiguration??throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.EXPLICIT_ORIGIN_REQUIRED");
  if(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Hash(expected)!=TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Hash(new FinancialPreparedDeploymentInputBody(request with{PreparedConfiguration=null},prepared.Guard){StopRiskPolicy=expected.StopRiskPolicy}))throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.HELD_BODY_MISMATCH");
 }
 public void RequireCurrent(EsDailyDeploymentRequest request)
 {
  Require(clock,owner);var p=request.PreparedConfiguration??throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.EXPLICIT_ORIGIN_REQUIRED");
  RequireBody(body,request);
  if(clock.ReplayFrameId is null||clock.ReplayFrameId==Guid.Empty||p.RunId!=clock.RunId||p.ControlGeneration!=owner.Identity.Generation||p.ClockGeneration!=clock.Generation||p.ResourceScopeSha256!=owner.Profile.Sha256||p.CaseSha256!=caseFile.Sha256||p.PreparedDataSha256!=data.Sha256||request.SessionId.ScopeId!=p.RunId)throw new UnauthorizedAccessException("FINANCIAL.PREPARED_DEPLOYMENT.CURRENT_ORIGINAL_CASE_REQUIRED");
 }
}


