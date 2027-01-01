using Ifm.SnapshotFinancialCaseSetup;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 readonly object caseSetupGate=new();Task<FinancialCaseSetupReceipt>? actualCaseSetup;
 public Task<FinancialCaseSetupReceipt> ImportActualCaseSetupAsync(CancellationToken token)
 {lock(caseSetupGate){if(preparedCaseSetup is not null)throw new InvalidOperationException("FINANCIAL.SETUP.ONE_PREPARED_OR_HISTORY_IMPORT_REQUIRED");return actualCaseSetup??=ImportActualCaseSetupCoreAsync(token);}}
 async Task<FinancialCaseSetupReceipt> ImportActualCaseSetupCoreAsync(CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);if(actualPreparedHistory is null||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_ASSIGNED_HISTORY_AND_STARTED_ROOT_REQUIRED");
  var authority=provider.GetRequiredService<FinancialRootCaseOpeningAuthority>();var databases=provider.GetRequiredService<IDbContextFactory>();var catalogs=new List<StoredStrategyCatalogDefinition>();
  foreach(var kind in Enum.GetValues<EsDailyStrategyKind>()){
   await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);var key=EsDailyPolicyIds.ExecutionDeployment(kind);var actual=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token).ConfigureAwait(false);if(actual is null||actual.Status!=CatalogLifecycleStatus.Published||actual.Definition.Key!=key)throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_PUBLISHED_EXECUTION_CATALOG_REQUIRED:"+kind);catalogs.Add(actual);
  }
  if(!ReferenceEquals(provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IContainerInstance>().Resolve<IBacktestingOpeningCapitalAuthority>(),authority))throw new InvalidOperationException("FINANCIAL.SETUP.OPENING_OWNER_CONTAINER_SPLIT");
  var input=authority.Materialize(catalogs);var exact=authority.BindOnce(input);
  var actualOwner=new FinancialCaseSetupOwner(clock,authority.Subject,provider.GetRequiredService<IParameterSetsApi>(),provider.GetRequiredService<IActorService>(),databases,provider.GetRequiredService<IPostgresEventTransaction>(),provider.GetRequiredService<IPortfolioCommandApi>(),provider.GetRequiredService<IPortfolioFundCommandApi>(),provider.GetRequiredService<IPortfolioFinancialPolicyCommandApi>(),provider.GetRequiredService<IPortfolioFinancialApi>(),provider.GetRequiredService<IPortfolioEventStore>(),provider.GetRequiredService<TomasAI.IFM.Application.Storage.PortfolioDb.IPortfolioDbReadContext>(),exact);
  var receipt=await actualOwner.ImportAsync(input,token).ConfigureAwait(false);await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);return receipt;
 }
}
