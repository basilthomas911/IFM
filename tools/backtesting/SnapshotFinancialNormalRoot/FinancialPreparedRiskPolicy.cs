using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace Ifm.SnapshotFinancialNormalRoot;
public static class FinancialPreparedRiskPolicy
{
 public static void RequireRequest(EsDailyDeploymentRequest request,EsDailyStopRiskPolicy? policy)
 {
  EsDailyLegacyRouteAdmission.Require(request.Portfolio.ContractCapitalPolicyVersion,request.Portfolio.MaximumContracts);
  if(policy is null)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.EXPLICIT_STOP_POLICY_REQUIRED");
  policy.Validate();
  if(request.Strategies.Length!=4||request.Strategies.Select(s=>s.Kind).Distinct().Count()!=4)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.FOUR_POLICY_REFERENCES_REQUIRED");
  foreach(var strategy in request.Strategies)
  {
   var workflow=strategy.Workflow??throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.EXPLICIT_WORKFLOW_REQUIRED");
   if(workflow!=EsDailyExecutionCatalog.Workflow(strategy.Kind,policy,workflow.Deployment.Version))throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.STOP_POLICY_WORKFLOW_CONFLICT");
  }
 }
 internal static void Install(IServiceCollection services,Container original,FinancialPreparedDeploymentBinding prepared,IConfiguration configuration,TimeProvider clock)
 {
  var policy=prepared.StopRiskPolicy;services.RemoveAll<EsDailyExecutionCatalogPublisher>();
  services.AddSingleton(p=>new EsDailyExecutionCatalogPublisher(p.GetRequiredService<IDbContextFactory>(),p.GetRequiredService<IReferenceCommandApi>(),original.GetInstance<IInstrumentDefinitionStore>(),p.GetRequiredService<ILogger<EsDailyExecutionCatalogPublisher>>(),configuration,clock){StopRiskPolicy=policy});
 }
}
