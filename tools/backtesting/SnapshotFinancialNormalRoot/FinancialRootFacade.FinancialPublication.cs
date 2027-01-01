using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;

public sealed record FinancialActualAuthorityExport(string Contract,string Namespace,string EvaluationScopeId,
 DateOnly Session,long OriginalKnowledgeCutNs,long LogicalUtcKnowledgeCutNs,string Publisher,
 EsDailySnapshotAuxiliaryPublication? Publication);

public sealed partial class FinancialRootFacade
{
 /// <summary>Refresh the genuine cache-only portfolio publisher inside the current original frame.
 /// Missing portfolio state remains the production publisher's missing authority; this never grants entry.</summary>
 public async Task<FinancialActualAuthorityExport> ExportActualFinancialAuthorityAsync(string snapshotNamespace,
  string evaluationScopeId,DateOnly session,long originalKnowledgeCutNs,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(snapshotNamespace!=actualSnapshotNamespace||evaluationScopeId!=invocation.Subject.RunId.ToString("D")||RequireActualConfigurationDeployment().Request.SessionId.Date!=session)
   throw new InvalidDataException("FINANCIAL.AUTHORITY.ACTUAL_PREPARED_SCOPE_REQUIRED");
  var boundary=FinancialAuthorityExportRules.RequireCurrentCut(originalKnowledgeCutNs,clock.GetTimestamp());
  var request=new EsDailyFinancialPublicationRequest(snapshotNamespace,evaluationScopeId,invocation.Subject.Contract,session);
  var portfolio=int.Parse(invocation.Subject.PortfolioId,System.Globalization.CultureInfo.InvariantCulture);
  var state=await owner.RunIoAsync(ct=>provider.GetRequiredService<PortfolioOrderCompositionStore>().ReadDecisionStateAsync(portfolio,ct),token).ConfigureAwait(false);
  provider.GetRequiredService<PortfolioDecisionStateCache>().Publish(state);
  var actualOwner=provider.GetRequiredService<EsDailySnapshotFinancialOwner>();
  if(actualOwner.ExecuteTask is not null)throw new InvalidOperationException("FINANCIAL.AUTHORITY.PHYSICAL_POLLING_FORBIDDEN");
  actualOwner.Refresh(request);
  FinancialAuthorityExportRules.RequireCurrentCut(originalKnowledgeCutNs,clock.GetTimestamp());
  var publication=provider.GetRequiredService<EsDailySnapshotFinancialMemory>().Read(request,boundary.LogicalUtcNanoseconds);
  if(publication is not null&&(publication.Namespace!=snapshotNamespace||publication.EvaluationScopeId!=evaluationScopeId||publication.Contract!=invocation.Subject.Contract||publication.SessionDate!=session.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)||publication.AvailableNs>boundary.LogicalUtcNanoseconds))
   throw new InvalidDataException("FINANCIAL.AUTHORITY.PUBLISHER_SCOPE_OR_LOGICAL_CUT_CHANGED");
  if(!FinancialOwnedStandingGrantProjection.HasCompleteGenericPublication(request,publication,boundary.LogicalUtcNanoseconds))
   return new("FinancialActualAuthorityExport.v1",snapshotNamespace,evaluationScopeId,session,originalKnowledgeCutNs,boundary.LogicalUtcNanoseconds,typeof(EsDailySnapshotFinancialOwner).AssemblyQualifiedName!,publication);
  if(paper?.Ready!=true||paper.ActiveGrant is not{} grant||replay.Plan is not{} plan)
   throw new InvalidOperationException("FINANCIAL.AUTHORITY.READY_OWNED_STANDING_GRANT_REQUIRED");
  FinancialOwnedStandingGrantProjection.RequirePlan(plan,grant);
  AssignedEsDailyPublicationBundle? bundle=null;
  if(preparedInMemoryPolicies is null)
  {
  var scope=EsDailyParameterScopeModel.Create(invocation.Subject.AccountId,grant.FundId,grant.PortfolioId);
  var assigned=await provider.GetRequiredService<IParameterSetsApi>().AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(!assigned.Success||assigned.Value is not{Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:true},Root:{Status:ParameterVersionStatus.Published}} assignedBundle)
   throw new InvalidOperationException("FINANCIAL.AUTHORITY.ACTUAL_ASSIGNED_BUNDLE_REQUIRED");
   bundle=assignedBundle;
  }
  var snapshot=await owner.RunIoAsync(ct=>provider.GetRequiredService<FinancialAuthorityPreparationStore>().ReadAsync(portfolio,ct),token).ConfigureAwait(false);
  var hold=await owner.RunIoAsync(ct=>FinancialPretradeGrantReadbackRules.ReadAsync(provider.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>(),grant,ct),token).ConfigureAwait(false);
  var fund=state.Funds.Single(f=>f.FundId==grant.FundId);
  var used=new FinancialCapacityUsage(fund.Usage.ToArray()){ReservedFundLossCapital=fund.Usage.Where(u=>u.ScopeKind==CapacityScopeKind.Fund&&u.ScopeKey==FinancialScopeKeys.Fund(grant.FundId)&&u.Measure==CapacityMeasure.LossCharge&&u.Unit==CapacityUnit.Usd).Sum(u=>u.Held)};
  if(snapshot.Revision!=state.FinancialRevision||snapshot.Epoch!=grant.AuthorityEpoch||
   !FinancialPretradeStandingGrantCapacity.Matches(grant,used)||
   !FinancialPretradeGrantReadbackRules.Matches(grant,hold,state.FinancialRevision,grant.AvailableCash,false))
  {
   if(preparedInMemoryPolicies is not null)
    return new("FinancialActualAuthorityExport.v1",snapshotNamespace,evaluationScopeId,session,originalKnowledgeCutNs,boundary.LogicalUtcNanoseconds,typeof(EsDailySnapshotFinancialOwner).AssemblyQualifiedName!,publication);
   throw new InvalidOperationException("FINANCIAL.AUTHORITY.EXACT_UNUSED_ORIGINAL_GRANT_REQUIRED");
  }
  var normal=EsDailyExecutionStage.WithinStandingGrant(snapshot,grant);
  var policies=preparedInMemoryPolicies is null
   ? await owner.RunIoAsync(ct=>EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle!.Children,normal,
      provider.GetRequiredService<IDbContextFactory>(),clock.GetUtcNow().UtcDateTime,_=>{},ct),token).ConfigureAwait(false)
   : FinancialPreparedPolicyRefresh.Refresh(preparedInMemoryPolicies,normal,grant.FundId,clock.GetUtcNow().UtcDateTime).ToList();
  if(preparingInMemoryPolicies)preparedInMemoryPolicies=policies.ToArray();
  FinancialAuthorityExportRules.RequireCurrentCut(originalKnowledgeCutNs,clock.GetTimestamp());
  publication=FinancialOwnedStandingGrantProjection.Create(request,state,grant,policies,boundary.LogicalUtcNanoseconds);
  return new("FinancialActualAuthorityExport.v1",snapshotNamespace,evaluationScopeId,session,originalKnowledgeCutNs,boundary.LogicalUtcNanoseconds,typeof(FinancialOwnedStandingGrantProjection).AssemblyQualifiedName!,publication);
 }
}
public static class FinancialAuthorityExportRules
{
 public static FinancialPreparationClockBoundary RequireCurrentCut(long original,long current)
 {
  if(original<=0||original!=current)throw new InvalidDataException("FINANCIAL.AUTHORITY.CURRENT_EXACT_ORIGINAL_CUT_REQUIRED");
  return FinancialPreparationClockBoundary.FromOriginal(original);
 }
}
