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
 Task<FinancialCaseSetupReceipt>? preparedCaseSetup;

 /// <summary>Explicit prepared configuration/book import through the existing financial
 /// owner. Does not create a deployment, native source, execution grant or Ready state.
 /// The caller retains the existing owning worker, frame and ordinary command owners.</summary>
 public Task<FinancialCaseSetupReceipt> ImportPreparedCaseFinancialSetupAsync(
  FinancialCaseParameterInput[] parameters,ParameterAssignmentScope? assignmentScope,
  ParameterVersionRef? assignedRoot,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(parameters);
  // Freeze the caller's typed payloads through the normal parameter codec before
  // any asynchronous read. This authors no publication or financial authority.
  if(parameters.Length>16||parameters.Any(p=>p?.Version?.Parameters is null))
   throw new InvalidDataException("FINANCIAL.SETUP.EXPLICIT_PARAMETER_INPUTS_REQUIRED");
  var frozen=parameters.Select(p=>p with{Version=p.Version with{Parameters=ParameterValueCodec.Snapshot(p.Version.Parameters)}}).ToArray();
  lock(caseSetupGate)
  {
   if(preparedCaseSetup is not null||actualCaseSetup is not null)
    throw new InvalidOperationException("FINANCIAL.SETUP.ONE_PREPARED_OR_HISTORY_IMPORT_REQUIRED");
   return preparedCaseSetup=ImportPreparedCaseFinancialSetupCoreAsync(frozen,assignmentScope,assignedRoot,token);
  }
 }

 async Task<FinancialCaseSetupReceipt> ImportPreparedCaseFinancialSetupCoreAsync(
  FinancialCaseParameterInput[] parameters,ParameterAssignmentScope? scope,
  ParameterVersionRef? root,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)
   throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_STARTED_ROOT_REQUIRED");
  var authority=provider.GetRequiredService<FinancialRootCaseOpeningAuthority>();
  var databases=provider.GetRequiredService<IDbContextFactory>();
  var catalogs=new List<StoredStrategyCatalogDefinition>();
  foreach(var kind in Enum.GetValues<EsDailyStrategyKind>())
  {
   await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
   var key=EsDailyPolicyIds.ExecutionDeployment(kind);
   var actual=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token).ConfigureAwait(false);
   if(actual is null||actual.Status!=CatalogLifecycleStatus.Published||actual.Definition.Key!=key)
    throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_PUBLISHED_EXECUTION_CATALOG_REQUIRED:"+kind);
   catalogs.Add(actual);
  }
  if(!ReferenceEquals(provider.GetRequiredService<IContainerInstance>().Resolve<IBacktestingOpeningCapitalAuthority>(),authority))
   throw new InvalidOperationException("FINANCIAL.SETUP.OPENING_OWNER_CONTAINER_SPLIT");
  var input=authority.MaterializePrepared(catalogs,parameters,scope,root);
  var exact=authority.BindOnce(input);
  var normal=new FinancialCaseSetupOwner(clock,authority.Subject,provider.GetRequiredService<IParameterSetsApi>(),
   provider.GetRequiredService<IActorService>(),databases,provider.GetRequiredService<IPostgresEventTransaction>(),
   provider.GetRequiredService<IPortfolioCommandApi>(),provider.GetRequiredService<IPortfolioFundCommandApi>(),
   provider.GetRequiredService<IPortfolioFinancialPolicyCommandApi>(),provider.GetRequiredService<IPortfolioFinancialApi>(),
   provider.GetRequiredService<IPortfolioEventStore>(),provider.GetRequiredService<TomasAI.IFM.Application.Storage.PortfolioDb.IPortfolioDbReadContext>(),exact);
  var receipt=await normal.ImportAsync(input,token).ConfigureAwait(false);
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  // Keep the normal truthful result: initial capital/configuration is not paper
  // readiness. No fake actualPreparedHistory or assigned-deployment receipt.
  return receipt;
 }
}
