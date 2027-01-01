using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialPublicationIdentity;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialCaseExecutionIntent(Guid GrantId,Guid OwnerGeneration,DateOnly FirstSession,string Contract);
public sealed record FinancialCaseActualExecutionInputs(AssignedEsDailyPublicationBundle ActualAssignedBundle,EsDailyExecutionPlan DetachedPlan,long ActualOriginalPublishedEventId,FinancialCaseSetupReceipt ActualSetup,bool PaperOwnerReady=false)
{public FinancialCasePublicationAssociation? ActualPublicationAssociation{get;init;}}
public sealed partial class FinancialRootFacade
{
 public async Task<FinancialCaseActualExecutionInputs> ReadActualCaseExecutionInputsAsync(FinancialCaseExecutionIntent intent,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);var deployment=RequireActualConfigurationDeployment();var setup=actualPreparedConfigurationDeployment is null?actualCaseSetup:preparedCaseSetup;
  if(setup is not{IsCompletedSuccessfully:true}||intent.GrantId==Guid.Empty||intent.OwnerGeneration==Guid.Empty||intent.Contract!=invocation.Subject.Contract||intent.FirstSession!=deployment.Request.SessionId.Date)throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_COMPLETED_BOOK_AND_EXPLICIT_PLAN_INTENT_REQUIRED");
  var receipt=await setup.ConfigureAwait(false);var api=provider.GetRequiredService<IParameterSetsApi>();var request=deployment.Request;var scope=TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model.EsDailyParameterScopeModel.Create(invocation.Subject.AccountId,receipt.Opening.FundId,receipt.Opening.PortfolioId);var owning=await api.AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(!owning.Success||owning.Value is not{Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:true} assignment,Root:{Status:ParameterVersionStatus.Published} root} bundle||assignment.Reference!=root.Reference||assignment.Scope!=scope||root.Parameters is not EsDailyPortfolioParameterValue portfolio||root.Reference.SetId!=request.Portfolio.ParameterSetId||root.Reference.SetId!=request.SessionId.ScopeId||request.SessionId.ScopeId!=invocation.Subject.RunId)throw new InvalidOperationException("FINANCIAL.SETUP.GENUINE_ASSIGNED_PARAMETER_SOURCE_SCOPE_CONFLICT");
  EsDailyLegacyRouteAdmission.Require(portfolio.Value.ContractCapitalPolicyVersion,portfolio.Value.MaximumContracts);
  var publishCommand=EsDailyDeploymentCommands.Operation(deployment.Id,$"publish/{root.Reference.SetId:N}/{root.Reference.Version}");var stream=$"Command.ParameterSetCommand.{root.Reference.SetId:N}";var databases=provider.GetRequiredService<IDbContextFactory>();var found=await databases.ActorEventSourceDb.FindAggregateEventsAsync(stream,publishCommand,token).ConfigureAwait(false);
  var published=found.Where(r=>FinancialCasePublicationAssociation.IsPublicationType(r.EventTypeName)).Select(r=>new{Original=r,Fact=FinancialCasePublicationAssociation.ReadFact(r)}).SingleOrDefault(p=>p.Fact.CommandId==publishCommand&&p.Fact.Version?.Reference==root.Reference)??throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_ORIGINAL_PUBLICATION_REQUIRED");
  var pair=(await databases.ActorEventSourceDb.ReadEventLogOwnershipPairAsync(published.Original.EventVersion,published.Original.EventVersion,token).ConfigureAwait(false)).Single();var association=FinancialCasePublicationAssociation.Require(published.Original,pair,publishCommand,root.Reference);
  var pins=new List<EsDailyRiskPin>();foreach(var kind in Enum.GetValues<EsDailyStrategyKind>()){
   var key=EsDailyPolicyIds.ExecutionDeployment(kind);var actual=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token).ConfigureAwait(false);if(actual?.Status!=CatalogLifecycleStatus.Published)throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_CATALOG_READBACK_REQUIRED");var risk=actual.Definition.PipelineParameters.Single(p=>p.Kind==CatalogPipelineParameterKind.RiskManagement);pins.Add(new(kind,key.Id,key.Version,risk.Id,risk.Version,risk.Hash));
  }
  var book=await databases.PortfolioDb.ReadBookAsync(receipt.Opening.PortfolioId,token).ConfigureAwait(false)??throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_BOOK_READBACK_REQUIRED");
  if(book.BookId!=receipt.Opening.BookId||book.Environment!="Emulator"||book.Currency!="USD"||!book.MigrationQualified)throw new InvalidDataException("FINANCIAL.SETUP.ACTUAL_QUALIFIED_BOOK_SCOPE_REQUIRED");
  var plan=new EsDailyExecutionPlan(invocation.Subject.AccountId,receipt.Opening.PortfolioId,receipt.Opening.FundId,root.Reference.SetId,root.Reference.Version,root.Reference.PayloadSha256,association.ActualEventLogId,intent.FirstSession,intent.Contract,pins.ToArray(),intent.GrantId,intent.OwnerGeneration,book.BookId,book.ExecutionAccountReference){Automatic=true,ExpectedAssignmentRevision=assignment.Revision};await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);return new(bundle,plan,association.ActualEventLogId,receipt){ActualPublicationAssociation=association};
 }
}
