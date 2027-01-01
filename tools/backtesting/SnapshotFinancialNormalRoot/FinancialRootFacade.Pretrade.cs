using System.Text.Json;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using Ifm.SnapshotFinancialOwnedInvocation;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 FinancialPretradeInspection? lastPretrade;bool actualPretradeRetired;
 void RequireOriginalPretrade()
 {if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl c||c.BusinessAdmissionEstablished||c.RunId!=invocation.Subject.RunId||c.Generation!=invocation.Subject.ControlGeneration)throw new InvalidOperationException("PRETRADE.ORIGINAL_NONEXECUTING_CONTROL_REQUIRED");c.RequireStartupQualification(profile);}
 public async Task<JsonElement> StopActualUnadmittedStartupAsync(CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualFinancialFrameWorkAsync(token,allowPretradeCleanup:true);
  if(paper?.ActiveGrant is not null){var current=await ReadActualPretradeInspectionAsync(token);var stopped=await StopActualUntradedPretradeOwnersAsync(current,token);return JsonSerializer.SerializeToElement(new{Contract="FinancialPartialStartupCleanup.v1",ActualCompleteOwner=stopped});}
  var broker=FinancialRootBrokerConstruction.ReadAlreadyConstructed(injector);
  if(broker is null){
   if(actualSchemaInitializationEntered||actualSchemasInitialized||startup is not null||actors is not null||paper is not null||monitorStarted||auditStarted||sourceActivationEntered||actualNativeSourceOwners is not null||orderObservations is not null||accountObservations is not null||replay.Plan is not null||File.Exists(ledgerPath)||observations.Inspect() is{UnsettledOrders:>0} or{UnsettledAccounts:>0})throw new InvalidOperationException("PRETRADE.PARTIAL.NEVER_CONSTRUCTED_FINANCIAL_STARTUP_REQUIRED");
   return JsonSerializer.SerializeToElement(new{Contract="FinancialPartialStartupNeverConstructed.v1",Subject=invocation.Subject,ActualBrokerConstructed=false,OriginalSingletonFactoryEntered=false,LedgerFileAbsent=true,BusinessAdmissionEstablished=false,FinancialRetirementClaimed=false,NativeOwnerReleaseSeparate=true});
  }
  if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=invocation.Subject.AccountId)throw new InvalidOperationException("PRETRADE.PARTIAL.OWNED_EMULATOR_REQUIRED");
  var before=await broker.ReadSubmissionOwnershipAsync(token);BrokerSubmissionRecovery? coverage=null;FinancialRawBrokerRead? initial=null;FinancialPartialOpeningRead? partialOpening=null;
  if(!before.ExclusiveOwnerActive){
   if(before.OwnerEpoch!=0||before.CommitRevision!=0)throw new InvalidOperationException("PRETRADE.INITIAL.UNACQUIRED_BROKER_REQUIRED");
   var ledger=injector.GetInstance<EmulatorLedger>();var store=injector.GetInstance<IEmulatorLedgerStore>();ledger.VerifyBacktestingClock(emulatorClock);
   if(store is not IEmulatorLedgerFileEvidence file||Path.GetFullPath(file.EffectivePath)!=Path.GetFullPath(ledgerPath))throw new InvalidOperationException("PRETRADE.INITIAL.ORIGINAL_FILE_OWNER_REQUIRED");
   initial=await FinancialReleasedBrokerRead.ReadInitialAsync(broker,ledger,store,invocation.Subject.AccountId,injector.GetInstance<EmulatorScenario>().StartingCash,token);
   if(actualSchemaInitializationEntered||actualSchemasInitialized||startup is not null||actors is not null||paper is not null||monitorStarted||auditStarted||sourceActivationEntered||actualNativeSourceOwners is not null||orderObservations is not null||accountObservations is not null||replay.Plan is not null)partialOpening=await ReadActualUnacquiredOpeningForCleanupAsync(initial,token);
  }else{coverage=await broker.ReadSubmissionCoverageAsync(before.OwnerEpoch,100000,token);
   if(!coverage.Account.Complete||coverage.AccountAlias!=invocation.Subject.AccountId||coverage.Orders.Length!=0||coverage.Receipts.Length!=0||coverage.Observations.Any(x=>x.Kind==BrokerObservationKind.Execution)||coverage.Account.Positions.Any(x=>x.SignedQuantity!=0))throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_UNUSED_ACCOUNT_REQUIRED");}

  object? retirement=null;
  if(paper is not null){await paper.StopAsync(token);retirement=await paper.RetireUntradedSnapshotPartialStartupAsync(token);}
  else if(before.ExclusiveOwnerActive)throw new InvalidOperationException("PRETRADE.PARTIAL.UNBOUND_ACTIVE_BROKER_OWNER_RETAINED");
  var after=await broker.ReadSubmissionOwnershipAsync(token);if(after.ExclusiveOwnerActive||initial is not null&&(after.OwnerEpoch!=0||after.CommitRevision!=0))throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_RELEASE_REQUIRED");
  monitorStarted=false;monitorLifetime.TrySetResult();
  if(orderObservations is not null){await orderObservations.StopAsync();orderObservations=null;}if(accountObservations is not null){await accountObservations.StopAsync();accountObservations=null;}brokerLifetime.TrySetResult();
  if(auditStarted&&!auditStopped)await StopSnapshotAuditAsync(token);
  if(partialOpening is not null)await StopJoinedFailedPretradeEventTransportAsync(token);
  if(startup is not null){try{await startup.WaitAsync(token);}catch when(startup.IsCompleted){}await actors!.ShutdownAsync(token);startup=null;actorLifetime.TrySetResult();}
  await StopJoinedNormalEventTransportAsync(token);
  if(observations.Inspect() is{UnsettledOrders:>0} or{UnsettledAccounts:>0})throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_CALLBACKS_UNJOINED");
  FinancialPartialOpeningRead? partialAfter=null;if(partialOpening is not null){partialAfter=await ReadActualUnacquiredOpeningForCleanupAsync(initial!,token);if(partialAfter.FinancialRevision!=partialOpening.FinancialRevision)throw new InvalidOperationException("PRETRADE.PARTIAL.FINANCIAL_REVISION_CHANGED_DURING_JOIN");}
  actualPretradeRetired=true;
  return JsonSerializer.SerializeToElement(new{Contract="FinancialPartialStartupCleanup.v1",Subject=invocation.Subject,ActualBeforeOwnership=before,ActualBeforeCoverage=coverage,ActualInitialUnacquiredObservation=initial,ActualPartialOpeningBefore=partialOpening,ActualPartialOpeningAfter=partialAfter,UnresolvedFinancialIntentReplayed=false,ActualRetirement=retirement,ActualAfterOwnership=after,Callbacks=FinancialPretradeCallbackEvidence.From(observations.Inspect()),BusinessAdmissionEstablished=false});
 }
 public async Task<FinancialPretradeInspection> ReadActualPretradeInspectionAsync(CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualFinancialFrameWorkAsync(token,allowPretradeCleanup:true);if(paper?.ActiveGrant is not{} grant)throw new InvalidOperationException("PRETRADE.ACTUAL_PAPER_GRANT_REQUIRED");
  var broker=FinancialRootBrokerResolution.Resolve(injector,invocation.Subject.AccountId);if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=invocation.Subject.AccountId||grant.AccountAlias!=broker.AccountAlias||grant.PortfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)!=invocation.Subject.PortfolioId||grant.FundId.ToString(System.Globalization.CultureInfo.InvariantCulture)!=invocation.Subject.FundId||grant.ExactContract!=invocation.Subject.Contract||grant.GrantId==Guid.Empty||accountObservations?.IsHealthy!=true)throw new InvalidOperationException("PRETRADE.ACTUAL_OWNED_SCOPE_REQUIRED");
  var ownership=await broker.ReadSubmissionOwnershipAsync(token);var coverage=await broker.ReadSubmissionCoverageAsync(ownership.OwnerEpoch,4096,token);
  var scope=new FinancialReadScope{PortfolioId=grant.PortfolioId,FundId=grant.FundId,Access=new("OwnedPretradeInspection",["LedgerRead"],[grant.PortfolioId])};
  var queries=new FinancialQueryStore(provider.GetRequiredService<IPostgresEventTransaction>(),timeProvider:clock);var date=DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
  var ledger=await queries.ReadObserverSnapshotAsync(scope,new(date,date),token);var trial=await queries.ReadAsync(scope,new GetTrialBalanceRequest(),token);var capacity=await queries.ReadAsync(scope with{FundId=null},new GetCapacityUsageRequest(),token);var hold=await FinancialPretradeGrantReadbackRules.ReadAsync(provider.GetRequiredService<IPostgresEventTransaction>(),grant,token);var callbacks=observations.Inspect();
  if(ledger.Status!=FinancialReadStatus.Found||ledger.Value is not{} actual||trial.Status!=FinancialReadStatus.Found||trial.Value is null||ledger.FinancialRevision!=trial.FinancialRevision||capacity.Status!=FinancialReadStatus.Found||capacity.Value is null||capacity.FinancialRevision!=ledger.FinancialRevision||!FinancialPretradeGrantReadbackRules.Matches(grant,hold,ledger.FinancialRevision,coverage.Account.CashBalance,false)||actual.Balances.AvailableCash+FinancialPretradeGrantReadbackRules.OwnFunding(grant)!=coverage.Account.CashBalance||actual.Balances.PendingWithdrawals!=FinancialPretradeGrantReadbackRules.OwnFunding(grant)||!FinancialPretradeStandingGrantCapacity.Matches(grant,capacity.Value with{ReservedFundLossCapital=actual.Capacity.ReservedFundLossCapital})||ownership.BrokerGeneration!=coverage.BrokerGeneration||ownership.CommitRevision!=coverage.CommitRevision)throw new InvalidOperationException("PRETRADE.ACTUAL_BALANCED_UNUSED_LEDGER_REQUIRED");
  var result=new FinancialPretradeInspection(invocation.Subject,clock.GetTimestamp(),grant.GrantId,ledger.FinancialRevision,coverage.Orders.Length,coverage.Observations.Count(o=>o.Kind==BrokerObservationKind.Execution),coverage.Account.Positions.Count(p=>p.SignedQuantity!=0),coverage.Orders.Count(o=>!o.Filled&&!o.Cancelled),coverage.Receipts.LongCount(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown),callbacks.UnsettledOrders+callbacks.UnsettledAccounts,coverage.Account.Complete,trial.Value.Balanced,coverage.Account.CashBalance,JsonSerializer.SerializeToElement(new{Grant=grant,Ownership=ownership,Coverage=coverage,Ledger=ledger,TrialBalance=trial,CompleteCapacity=capacity,OriginalGrantReadback=hold,Callbacks=FinancialPretradeCallbackEvidence.From(callbacks)}));
  FinancialPretradeInspectionRules.RequireFlat(result,invocation.Subject);RequireOriginalPretrade();return lastPretrade=result;
 }
 public async Task<FinancialPretradeInspection> ReadActualRetiredPretradeInspectionAsync(FinancialPretradeInspection before,CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualFinancialFrameWorkAsync(token,allowPretradeCleanup:true);
  if(!actualPretradeRetired||before.Subject!=invocation.Subject||paper?.ActiveGrant is not null)throw new InvalidOperationException("PRETRADE.RETIRED.ACTUAL_RETIRED_OWNER_REQUIRED");
  var originalGrant=before.Evidence.GetProperty("Grant").Deserialize<TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionGrant>()??throw new InvalidDataException("PRETRADE.RETIRED.ORIGINAL_COMMITTED_GRANT_REQUIRED");
  var broker=FinancialRootBrokerResolution.Resolve(injector,invocation.Subject.AccountId);var emulator=injector.GetInstance<EmulatorLedger>();var store=injector.GetInstance<IEmulatorLedgerStore>();emulator.VerifyBacktestingClock(emulatorClock);
  if(store is not IEmulatorLedgerFileEvidence file||Path.GetFullPath(file.EffectivePath)!=Path.GetFullPath(ledgerPath))throw new InvalidOperationException("PRETRADE.RETIRED.ORIGINAL_FILE_OWNER_REQUIRED");
  var released=await FinancialReleasedBrokerRead.ReadReleasedAsync(broker,emulator,store,invocation.Subject.AccountId,token);var ownership=released.Ownership;var checkpoint=released.Checkpoint!;var account=released.Account;var transaction=provider.GetRequiredService<IPostgresEventTransaction>();
  var remaining=await new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence.EsDailyStandingGrantStore(transaction).FindActiveAsync(originalGrant.PortfolioId,originalGrant.GrantId,token);
  var scope=new FinancialReadScope{PortfolioId=originalGrant.PortfolioId,FundId=originalGrant.FundId,Access=new("OwnedRetiredPretradeInspection",["LedgerRead"],[originalGrant.PortfolioId])};var queries=new FinancialQueryStore(transaction,timeProvider:clock);var date=DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);var ledger=await queries.ReadObserverSnapshotAsync(scope,new(date,date),token);var trial=await queries.ReadAsync(scope,new GetTrialBalanceRequest(),token);var capacity=await queries.ReadAsync(scope with{FundId=null},new GetCapacityUsageRequest(),token);var hold=await FinancialPretradeGrantReadbackRules.ReadAsync(transaction,originalGrant,token);var callbacks=observations.Inspect();
  if(remaining is not null||ownership.OwnerEpoch<=before.Evidence.GetProperty("Ownership").GetProperty("OwnerEpoch").GetInt64()||ledger.Status!=FinancialReadStatus.Found||ledger.Value is not{} actual||trial.Status!=FinancialReadStatus.Found||trial.Value is null||ledger.FinancialRevision!=trial.FinancialRevision||ledger.FinancialRevision<=before.FinancialRevision||actual.Balances.AvailableCash!=account.CashBalance||actual.Balances.PendingWithdrawals!=0||actual.Capacity.ReservedFundLossCapital is not 0||capacity.Status!=FinancialReadStatus.Found||capacity.Value is null||capacity.FinancialRevision!=ledger.FinancialRevision||!FinancialPretradeGrantReadbackRules.Matches(originalGrant,hold,ledger.FinancialRevision,account.CashBalance,true)||capacity.Value.Scopes.Any(x=>x.Held!=0||x.Working!=0||x.Position!=0)||checkpoint.Orders.Length!=0||checkpoint.Positions.Any(x=>x.SignedQuantity!=0)||checkpoint.Observations.Any(x=>x.Kind==FrameworkObservationKind.Execution)||checkpoint.PendingReplayOperations is {Length:>0})throw new InvalidOperationException("PRETRADE.RETIRED.ACTUAL_RELEASED_DURABLE_LEDGER_REQUIRED");
  var result=new FinancialPretradeInspection(invocation.Subject,clock.GetTimestamp(),originalGrant.GrantId,ledger.FinancialRevision,checkpoint.Orders.Length,checkpoint.Observations.Count(x=>x.Kind==FrameworkObservationKind.Execution),checkpoint.Positions.Count(x=>x.SignedQuantity!=0),checkpoint.Orders.Count(x=>!x.Filled&&!x.Cancelled),checkpoint.Operations.LongCount(x=>x.Receipt.Outcome==FrameworkDispatchOutcome.OutcomeUnknown),callbacks.UnsettledOrders+callbacks.UnsettledAccounts,account.Complete,trial.Value.Balanced,account.CashBalance,JsonSerializer.SerializeToElement(new{ActualGrantRetired=true,BeforeFinancialRevision=before.FinancialRevision,OriginalCommittedGrant=originalGrant,Ownership=ownership,ReleasedBroker=released,Ledger=ledger,TrialBalance=trial,CompleteCapacity=capacity,OriginalGrantReadback=hold,Callbacks=FinancialPretradeCallbackEvidence.From(callbacks)}));FinancialPretradeInspectionRules.RequireFlat(result,invocation.Subject);return result;
 }
 public async Task<FinancialPretradeInspection> StopActualUntradedPretradeOwnersAsync(FinancialPretradeInspection prior,CancellationToken token)
 {
  RequireOriginalPretrade();if(!ReferenceEquals(prior,lastPretrade)||prior.OriginalClockNs!=clock.GetTimestamp())throw new InvalidOperationException("PRETRADE.ORIGINAL_CURRENT_INSPECTION_REQUIRED");
  var current=await ReadActualPretradeInspectionAsync(token);FinancialPretradeInspectionRules.RequireFlat(current,invocation.Subject);
  await paper!.StopAsync(CancellationToken.None);await paper.RetireUntradedSnapshotStartupAsync(token);monitorStarted=false;monitorLifetime.TrySetResult();actualPretradeRetired=true;
  await orderObservations!.StopAsync();await accountObservations!.StopAsync();orderObservations=null;accountObservations=null;brokerLifetime.TrySetResult();
  if(auditStarted&&!auditStopped)await StopSnapshotAuditAsync(token);await startup!;await actors!.ShutdownAsync(CancellationToken.None);await StopJoinedNormalEventTransportAsync(token);startup=null;actorLifetime.TrySetResult();
  if(observations.Inspect() is{UnsettledOrders:>0} or{UnsettledAccounts:>0})throw new InvalidOperationException("PRETRADE.CALLBACKS_NOT_JOINED");return await ReadActualRetiredPretradeInspectionAsync(current,token);
 }
}
