using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed class SeedExecutionPublicationScope(IEsDailyPreparedDeploymentScope current,Allocation state,
  BacktestingPreparedFinancialHostSetup setup,BacktestingPreparedFinancialSeedReceipt receipt)
  :IEsDailyPreparedDeploymentScope,IEsDailyPreparedExecutionPublicationScope
 {
  EsDailyDeploymentDefinition? original;string? originalHash;
  public void RequireCurrent(EsDailyDeploymentRequest request)=>current.RequireCurrent(request);
  public void Bind(EsDailyDeploymentDefinition deployment)
  {
   receipt.Require(setup,state.RunId);
   if(original is not null||deployment.Id.Value!=receipt.DeploymentId||deployment.Revision<=0||
    deployment.Receipt.Phase!=EsDailyDeploymentPhase.Assigned||deployment.Receipt.Portfolio!=receipt.Root||
    deployment.Request.PreparedConfiguration?.RunId!=receipt.ConfigurationId||
    deployment.Request.SessionId.ScopeId!=receipt.ConfigurationId||deployment.Request.Portfolio.ParameterSetId!=receipt.ConfigurationId)
    throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_ORIGINAL_DEPLOYMENT_REQUIRED");
   original=deployment;originalHash=EsDailyDeploymentCommands.Hash(deployment);
  }
  public void RequireExecutionPublication(EsDailyDeploymentDefinition deployment,EsDailyPortfolioParameterSet profile)
  {
   receipt.Require(setup,state.RunId);state.Lifetime.Token.ThrowIfCancellationRequested();
   var plan=state.Replay!.Plan;
   if(original is null||state.Clock!.ReplayFrameId is null||state.Clock.Identity.RunId!=state.RunId||
    state.Replay.ConfigurationId!=receipt.ConfigurationId||plan is null||plan.SetId!=receipt.ConfigurationId||
    EsDailyDeploymentCommands.Hash(deployment)!=originalHash)
    throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_EXECUTION_PUBLICATION_SCOPE_MISMATCH");
   RequireSeedProfileTransition(receipt.Root,plan,profile);
  }
 }
 internal static void RequireSeedProfileTransition(ParameterVersionRef root,EsDailyExecutionPlan plan,EsDailyPortfolioParameterSet profile)
 {
  if(plan.SetId!=root.SetId||plan.Version!=root.Version||plan.Hash!=root.PayloadSha256||profile.ParameterSetId!=root.SetId||
   profile.Version!=root.Version+1||profile.SingleActorExecution is not{Enabled:true} execution||
   execution.GrantId!=plan.GrantId||execution.OwnerGeneration!=plan.OwnerGeneration||
   ParameterValueCodec.Hash(ParameterSetValue.From(profile with{Version=root.Version,SingleActorExecution=null}))!=root.PayloadSha256)
   throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_EXECUTION_PROFILE_NOT_ONLY_EXPECTED_CHANGE");
 }

}
