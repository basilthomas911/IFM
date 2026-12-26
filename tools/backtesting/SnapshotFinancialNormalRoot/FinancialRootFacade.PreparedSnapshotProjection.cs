using TomasAI.IFM.Application.Storage;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace Ifm.SnapshotFinancialNormalRoot;

public sealed partial class FinancialRootFacade
{
 /// <summary>Resolve the genuine published configuration against each supplied
 /// target's basis. Does not refresh history, calculate indicators, evaluate a
 /// strategy, or grant financial authority. Supplied strategy facts stay separate.</summary>
 public async Task<EsDailyAuthorizedSnapshotProjection> ExportPreparedSnapshotInputsAsync(
  ImmutableArray<EsDailyStrategySnapshot> supplied,EsDailyBoundFundingRecipe funding,
  long knowledgeCutNs,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(preparedInMemoryBindingEnd is not null&&WorkerBusinessAdmissionEstablished())throw new InvalidOperationException("FINANCIAL.MEMORY.CONFIGURATION_FROZEN_BEFORE_REPLAY_NO_REFRESH");
  ArgumentNullException.ThrowIfNull(funding);
  var actual=actualPreparedConfigurationDeployment??throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.ACTUAL_PREPARED_DEPLOYMENT_REQUIRED");
  provider.GetRequiredService<IEsDailyPreparedDeploymentScope>().RequireCurrent(actual.Request);
  var session=actual.Request.SessionId;
  if(actors?.IsReady!=true||supplied.Length!=4||
   !supplied.Select(s=>s.Identity.StrategyCode).ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>())||
   supplied.Select(s=>s.Identity.GroupId).Distinct(StringComparer.Ordinal).Count()!=1||
   supplied.Any(s=>s.InstrumentSession.Value?.Contract.Value!=session.Contract||
    s.InstrumentSession.Value?.ValueDate.Value!=session.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))||
   knowledgeCutNs<=0||clock.GetTimestamp()!=knowledgeCutNs)
   throw new InvalidDataException("FINANCIAL.PREPARED_EXPORT.EXACT_GROUP_SESSION_AND_CUT_REQUIRED");
  var limits=provider.GetRequiredService<EsDailyCanonicalLimits>();
  foreach(var snapshot in supplied)
   if(snapshot.SnapshotHash!=EsDailySnapshotWire.Hash(snapshot,limits))
    throw new InvalidDataException("FINANCIAL.PREPARED_EXPORT.SEALED_INPUT_REQUIRED");
  var scope=EsDailyParameterScopeModel.Create(invocation.Subject.AccountId,
   actual.Request.Portfolio.FundId,actual.Request.Portfolio.PortfolioId);
  var read=await provider.GetRequiredService<IParameterSetsApi>().AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(!read.Success||read.Value is not{Failure:AssignedEsDailyBundleFailure.None,
    Assignment:{Enabled:true} assignment,Root:{Status:ParameterVersionStatus.Published} root} bundle||
   assignment.Scope!=scope||assignment.Reference!=root.Reference||
   root.Parameters is not EsDailyPortfolioParameterValue portfolio)
   throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.ACTUAL_ASSIGNED_BUNDLE_REQUIRED");
  var originalRoot=actual.Receipt.Portfolio??throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.ORIGINAL_ROOT_REQUIRED");
  var enabled=portfolio.Value.SingleActorExecution.Enabled;
  if(root.Reference.SetId!=originalRoot.SetId||root.Reference.SetId!=actual.Request.Portfolio.ParameterSetId||
   root.Reference.Version!=originalRoot.Version+(enabled?1:0)||
   assignment.Revision!=actual.Receipt.AssignmentRevision+(enabled?1:0)||enabled&&paper?.Ready!=true)
   throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.ASSIGNED_ROOT_TRANSITION_MISMATCH");
  // The financial owner may have published the enabled execution version after
  // the initial prepared deployment. The normal owner verifies that transition;
  // this export uses the actual currently assigned root, never an authored copy.
  var database=provider.GetRequiredService<IConfigurationDbContext>();
  var deployments=provider.GetRequiredService<IStrategyDeploymentReader>();
  var now=clock.GetUtcNow().UtcDateTime;
  var exactDefinition=await owner.RunIoAsync(ct=>provider.GetRequiredService<IDbContextFactory>().SecuritiesDb.GetFuturesContractAsync(session.Contract,ct),token).ConfigureAwait(false)??throw new InvalidDataException("FINANCIAL.PREPARED_EXPORT.ORIGINAL_EXACT_DEFINITION_REQUIRED");
  var targets=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();
  foreach(var snapshot in supplied)
  {
   var target=snapshot.Identity.StrategyCode;
   var parameter=bundle.Children.Select(p=>p.Parameters).OfType<EsDailyStrategyParameterValue>()
    .SingleOrDefault(p=>p.Value.Kind.ToString()==target.ToString())?.Value;
   var reference=parameter?.Workflow??throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.EXACT_WORKFLOW_REQUIRED:"+target);
   var activation=await database.GetEffectiveTradeSelectionActivationAsync(reference.ActivationId,
    reference.ActivationVersion,reference.ActivationSha256,now,token).ConfigureAwait(false);
   if(!activation.DeploymentKeys.Contains(reference.Deployment))
    throw new InvalidOperationException("FINANCIAL.PREPARED_EXPORT.DEPLOYMENT_NOT_IN_ACTIVATION:"+target);
   activation=activation with{DeploymentKeys=[reference.Deployment]};
   var preparationId=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(
    "SnapshotConfigurationPreparation.v1/"+reference.ActivationSha256+"/"+target)).AsSpan(0,16));
   var resolver=new StrategySelectionUniverseResolver(database,deployments);
   var requestEnd=preparedInMemoryBindingEnd??now.AddMinutes(1);
   var binding=await resolver.ResolveAsync(
    activation,preparationId,1,preparationId,now,requestEnd,session.Date,token).ConfigureAwait(false);
   if(preparedInMemoryBindingEnd is not null)
   {
    // The normal resolver already intersects policy retirements. Also constrain the prepared
    // interval by the exact published catalog graph; resolve/seal normally at that smaller cut.
    var catalogEnd=binding.CatalogDefinitions.Where(c=>c.RetiredAtUtc is not null).Select(c=>c.RetiredAtUtc!.Value).Append(binding.ValidUntilUtc).Min();
    if(catalogEnd<binding.ValidUntilUtc)binding=await resolver.ResolveAsync(activation,preparationId,1,preparationId,now,catalogEnd,session.Date,token).ConfigureAwait(false);
   }
   var market=await EsDailyMarketPermission.ResolveAsync(database,
    new(root.Reference.SetId,root.Reference.Version,root.Reference.ComponentCode,root.Reference.PayloadSha256),
    EsDailyPolicyIds.For(parameter!.Kind),now,token).ConfigureAwait(false);
   var basis=snapshot.Configuration is{Status:EsDailyFieldStatus.Present,Value:{} value}?value:
    throw new InvalidDataException("FINANCIAL.PREPARED_EXPORT.CONFIGURATION_BASIS_REQUIRED:"+target);
   targets[target]=EsDailySnapshotWorkflowConfiguration.ProjectResolved(basis,parameter,binding,market,
    portfolio.Value,root.Reference.PayloadSha256,assignment.Revision,assignment.Scope.ToString()!,session.Date,
    provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy>().MaximumLeadMilliseconds,
    limits,funding,token);
   targets[target]=EsDailySnapshotFutureDefinitionProjection.Apply(targets[target],session.Contract,exactDefinition,knowledgeCutNs);
   targets[target]=FinancialPreparedSelectedExitConfiguration.Apply(snapshot,targets[target],preparedFillAtrBinding?.SelectedExitAtrSeed is not null,limits);
  }
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  provider.GetRequiredService<IEsDailyPreparedDeploymentScope>().RequireCurrent(actual.Request);
  if(clock.GetTimestamp()!=knowledgeCutNs)throw new InvalidDataException("FINANCIAL.PREPARED_EXPORT.CUT_CHANGED");
  var boundary=FinancialPreparationClockBoundary.FromOriginal(knowledgeCutNs);
  LastActualPreparationClockBoundary=boundary;
  var values=targets.ToImmutable();
  var authority=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
   new{root.Reference,assignment.AssignmentId,assignment.Revision,Prepared=actual.Request.PreparedConfiguration,
    Targets=values.OrderBy(p=>p.Key).Select(p=>new{p.Key,p.Value.Configuration,p.Value.Catalog}).ToArray()},
   EsDailySnapshotJson.CreateOptions())));
  var projection=new EsDailyAuthorizedSnapshotProjection(session.Contract,session.Date,authority,boundary.LogicalUtcNanoseconds,
   values[EsDailyStrategyCode.MorningBull].Configuration!,null,
   "PreparedCaseConfigurationOnly; original supplied market/guard/H2 facts remain separate; no financial authority.",
   supplied.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).InstrumentSession,values);
  // The ordinary cache-only financial publisher consumes this same configuration.
  provider.GetRequiredService<EsDailySnapshotPreparationMemory>().Publish(projection);
  return projection;
 }
}

