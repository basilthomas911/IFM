using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyPaperOwner
{
 public async Task<EsDailyPartialStartupRetirement> RetireUntradedSnapshotPartialStartupAsync(CancellationToken token)
 {
  if(replay?.Plan is not{} plan||replay.SnapshotSource is not{} source)throw new InvalidOperationException("PRETRADE.PARTIAL.EXACT_BOUND_PLAN_REQUIRED");
  RequireSnapshotBootstrapBinding(source.Session);
  if(running is not null)throw new InvalidOperationException("PRETRADE.PARTIAL.NO_RUNNING_SESSION_REQUIRED");
  if(ExecuteTask is{IsCompleted:false})throw new InvalidOperationException("PRETRADE.PARTIAL.MONITOR_MUST_BE_JOINED");
  await gate.WaitAsync(token);try{
   if(running is not null||openingProposals.Count!=0)throw new InvalidOperationException("PRETRADE.PARTIAL.NO_SUBMISSIONS_REQUIRED");
   if(failedSnapshotStartupSession is{} failed){await failed.DisposeAsync();failedSnapshotStartupSession=null;}
   var ownership=await broker.ReadSubmissionOwnershipAsync(token);var coverage=await broker.ReadSubmissionCoverageAsync(ownership.OwnerEpoch,100000,token);
   RequireUntradedPartialCoverage(coverage,plan.Account);
   var store=new EsDailyStandingGrantStore(tx);var grant=await store.FindActiveAsync(plan.Portfolio,plan.GrantId,token);
   EsDailyStandingGrantRetiredEvent? actualRetirement=null;
   if(grant is not null){
    if(grant.OwnerGeneration!=plan.OwnerGeneration||grant.AccountAlias!=plan.Account||grant.FundId!=plan.Fund||grant.ExactContract!=plan.Contract)throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_GRANT_SCOPE_CHANGED");
    var snapshot=await financial.ReadAsync(plan.Portfolio,token);var entity=new FinancialExecutionId(plan.Portfolio,plan.OwnerGeneration);var now=clock.GetUtcNow().UtcDateTime;
    var request=new RetireEsDailyStandingGrantCommand{CommandId=Guid.NewGuid(),OperationId=plan.OwnerGeneration,PortfolioId=plan.Portfolio,EntityId=entity,CorrelationId=Guid.NewGuid(),CausationId=Guid.NewGuid(),Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),ExpectedFinancialRevision=snapshot.Revision,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(2),Access=new("EsDailyPaper",["PortfolioAdministrator"]),Body=new(){GrantId=grant.GrantId,ExpectedBrokerOwnerEpoch=ownership.OwnerEpoch,MinimumBrokerCommitRevision=ownership.CommitRevision,MaximumRecoveryRecords=100000,Reason="Untraded isolated snapshot startup failed before session assignment"}};
    actualRetirement=await new EsDailyStandingGrantRetirement(tx,broker).RetireAsync(request with{InputSha256=FinancialCanonicalHash.Request(request)},token);
   }else if(ownership.ExclusiveOwnerActive)throw new InvalidOperationException("PRETRADE.PARTIAL.UNACCOUNTED_BROKER_OWNER_RETAINED");
   var final=await EsDailyPartialStartupRetirementReadback.ReadAsync(broker,plan.Account,coverage.Account.CashBalance,token);var finalOwnership=final.Ownership;
   var remaining=await store.FindActiveAsync(plan.Portfolio,plan.GrantId,token);if(remaining is not null||finalOwnership.ExclusiveOwnerActive)throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_RETIREMENT_NOT_OBSERVED");
   workflow.SubmissionRoute=null;return new(grant,ownership,coverage,actualRetirement,finalOwnership,final.Account);
  }finally{gate.Release();}
 }
 static void RequireUntradedPartialCoverage(BrokerSubmissionRecovery coverage,string account)
 {
  if(coverage.AccountAlias!=account||coverage.Account.AccountAlias!=account||!coverage.Account.Complete||coverage.Orders.Length!=0||coverage.Observations.Any(x=>x.Kind==BrokerObservationKind.Execution)||coverage.Account.Positions.Any(x=>x.SignedQuantity!=0)||coverage.Receipts.Length!=0)throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_EMPTY_BROKER_COVERAGE_REQUIRED");
 }
 public async Task RetireUntradedSnapshotStartupAsync(CancellationToken token)
 {
  if(running is not{} active||ExecuteTask is not{IsCompleted:true})throw new InvalidOperationException("PRETRADE.PAPER.STOPPED_ORIGINAL_OWNER_REQUIRED");
  RequireSnapshotBootstrapBinding(active.Id);
  var coverage=await broker.ReadSubmissionCoverageAsync(active.Session.OwnerEpoch,100000,token);
  if(!coverage.Account.Complete||coverage.Orders.Length!=0||coverage.Observations.Any(x=>x.Kind==BrokerObservationKind.Execution)||coverage.Account.Positions.Any(p=>p.SignedQuantity!=0)||coverage.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown)||openingProposals.Count!=0)throw new InvalidOperationException("PRETRADE.PAPER.UNTRADED_OBSERVED_FLAT_REQUIRED");
  workflow.SubmissionRoute=null;await active.Session.DisposeAsync();await RetireAsync(active,token);
  if(await new EsDailyStandingGrantStore(tx).FindActiveAsync(active.Grant.PortfolioId,active.Grant.GrantId,token) is not null||(await broker.ReadSubmissionOwnershipAsync(token)).ExclusiveOwnerActive)throw new InvalidOperationException("PRETRADE.PAPER.ACTUAL_GRANT_RETIREMENT_REQUIRED");
  running=null;
 }
}

public sealed record EsDailyPartialStartupRetirement(EsDailyExecutionGrant? ActualCommittedGrant,BrokerSubmissionOwnership BeforeOwnership,BrokerSubmissionRecovery BeforeCoverage,EsDailyStandingGrantRetiredEvent? ActualRetirement,BrokerSubmissionOwnership AfterOwnership,BrokerAccountSnapshot AfterAccount);
