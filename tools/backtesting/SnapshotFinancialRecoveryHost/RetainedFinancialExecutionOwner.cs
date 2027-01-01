using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Identity;
using NATS.Client.Core;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Text.Json;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Identity;
namespace Ifm.SnapshotFinancialRecoveryHost;
public sealed record RetainedFinancialExecutionServices(IPostgresEventTransaction Transactions,IEventSourceActorDbReadContext Sources,
 ICommandActorContext<EsDailyTradeExecutionCommandActor> Context,ActorSystemBootstrap Bootstrap,ITradeBroker Broker,ISequenceIdApi Identifiers,
 EsDailyPortfolioRiskEvaluator Evaluator,ILogger<EsDailyTradeExecutionCommandActor> Logger,INatsConnection Connection,EsDailyFillAccounting Accounting,
 TimeProvider BusinessClock,IReplayBusinessScheduler Scheduler,FinancialAuthorityPreparationStore Financial);
/// <summary>Closing-only owner of an existing financial lane. No strategy, capital import, grant issuance or fresh resource initialization.</summary>
public sealed class RetainedFinancialExecutionOwner:IAsyncDisposable
{
 readonly RetainedFinancialRecoveryBinding binding;readonly RetainedFinancialExecutionServices services;readonly EsDailyExecutionGrant grant;
 readonly EsDailyExecutionProposal originalProposal;readonly EsDailyExecutionSession session;
 bool stopped;
 RetainedFinancialExecutionOwner(RetainedFinancialRecoveryBinding b,RetainedFinancialExecutionServices s,EsDailyExecutionGrant g,EsDailyExecutionProposal p,EsDailyExecutionSession current)
 {binding=b;services=s;grant=g;originalProposal=p;session=current;}
 public long RecoveredBrokerOwnerEpoch=>session.OwnerEpoch;
 public static async Task<RetainedFinancialExecutionOwner> StartAsync(RetainedFinancialRecoveryBinding binding,RetainedFinancialExecutionServices services,
  EsDailySingleActorExecutionProfile originalProfile,CancellationToken token)
 {
  binding.RequireOriginalPinsAndPhysicalExclusion();
  var grant=await new EsDailyStandingGrantStore(services.Transactions).ReadActiveAsync(binding.PortfolioId,binding.GrantId,token);
  binding.RequireIdentity(grant,originalProfile);
  if(services.BusinessClock.GetUtcNow().UtcDateTime!=binding.RecoveryBusinessUtc||!ReferenceEquals(services.Scheduler.BusinessClock,services.BusinessClock))
   throw new InvalidDataException("RECOVERY.ACTUAL_ORIGINAL_BUSINESS_CLOCK_REQUIRED");
  var state=await EsDailyExecutionEventStore.LoadCommittedAsync(services.Sources,binding.Lane,token);
  if(state.Grant is null||FinancialCanonicalHash.Compute(state.Grant)!=FinancialCanonicalHash.Compute(grant)||state.OwnerGeneration!=binding.OwnerGeneration||state.BrokerOwnerEpoch<binding.OriginalBrokerOwnerEpoch)
   throw new InvalidDataException("RECOVERY.COMMITTED_LANE_GRANT_REQUIRED");
  var reservation=await EsDailyExecutionEventStore.FindReservationAsync(services.Sources,binding.Lane,Guid.Empty,binding.OpeningOperationId,token);
  var proposal=reservation?.Proposal??throw new InvalidDataException("RECOVERY.ORIGINAL_RESERVATION_REQUIRED");
  if(proposal.IntentId!=binding.OpeningOperationId||proposal.DecisionId!=binding.OpeningDecisionId||proposal.Contract!=binding.Contract||proposal.SignedQuantity is not(-1 or 1))
   throw new InvalidDataException("RECOVERY.ORIGINAL_OPENING_PROPOSAL_REQUIRED");
  binding.RequireDeclaredOriginals(grant,originalProfile,proposal);
  WorkerV2Files.Verify(binding.OriginalCheckpoint);var originalCheckpoint=WorkerV2Files.ReadJson<EsDailyTradeExecutionCheckpointEvent>(binding.OriginalCheckpoint.Path,33554432);
  var originalState=await EsDailyExecutionEventStore.LoadCommittedAsync(services.Sources,binding.Lane,token,originalCheckpoint.SourceRevision);
  var proven=originalState.CaptureCheckpoint(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State.EsDailyTradeExecutionCommandState.SourceStream(binding.Lane),binding.RecoveryBusinessUtc);
  if(originalCheckpoint.SourceRevision<=0||OriginalRecoveryCheckpointHash(originalCheckpoint)!=OriginalRecoveryCheckpointHash(proven))throw new InvalidDataException("RECOVERY.ORIGINAL_CHECKPOINT_PREFIX_REQUIRED");
  var ownership=await services.Broker.ReadSubmissionOwnershipAsync(token);
  if(ownership.AccountAlias!=binding.Account||ownership.OwnerEpoch!=binding.OriginalBrokerOwnerEpoch||ownership.CommitRevision<binding.MinimumBrokerCommitRevision)
   throw new InvalidDataException("RECOVERY.FIRST_START_ORIGINAL_BROKER_EPOCH_REQUIRED");
  // The normal session restores durable history, persists exact recovery intent and advances the broker fence before Adopt/Arm.
  var before=await services.Broker.ReadSubmissionCoverageAsync(ownership.OwnerEpoch,100000,token);
  RetainedFinancialRecoveryRules.RequireHistory(binding,grant,proposal,before,ownership.OwnerEpoch,false);
  EsDailyExecutionHold? originalPendingHold=null;
  if(binding.OriginalPendingClose is{} pendingPin)
  {
   var pending=RetainedPendingCloseIntent.Read(pendingPin);var close=before.Orders.Single(x=>x.Request.IsClosing);
   var committed=await EsDailyExecutionEventStore.FindReservationAsync(services.Sources,binding.Lane,Guid.Empty,close.Request.OperationId,token);
   pending.RequireSameDurableProposal(committed?.Proposal??throw new InvalidDataException("RECOVERY.ORIGINAL_CLOSE_RESERVATION_REQUIRED"));
   if(!close.Filled){var holds=originalCheckpoint.Holds.Where(x=>x.IsClosing&&x.IntentId==close.Request.OperationId&&x.OrderId==close.Identity!.OrderId&&x.TradeId==binding.TradeId&&x.DecisionId==binding.CloseDecisionId&&x.PayloadHash==pending.Proposal.PayloadHash&&x.SignedQuantity==-proposal.SignedQuantity).ToArray();
    if(originalCheckpoint.Holds.Length!=1||holds.Length!=1)throw new InvalidDataException("RECOVERY.EXACT_ORIGINAL_PENDING_HOLD_REQUIRED");originalPendingHold=holds[0];}
  }
  var session=originalPendingHold is{} hold?await EsDailyExecutionSession.StartExistingPendingCloseRecoveryAsync(originalProfile,grant,binding.RecoveryOperationId,hold,services.Context,services.Bootstrap,services.Broker,
   services.Identifiers,services.Evaluator,services.Logger,new(services.Sources,services.Transactions),new(services.Transactions,services.Broker),services.Connection,
   (_,_)=>Task.CompletedTask,token,services.BusinessClock,services.Scheduler,originalCheckpoint):await EsDailyExecutionSession.StartClosingRecoveryAsync(originalProfile,grant,binding.RecoveryOperationId,services.Context,services.Bootstrap,services.Broker,
   services.Identifiers,services.Evaluator,services.Logger,new(services.Sources,services.Transactions),new(services.Transactions,services.Broker),services.Connection,
   (_,_)=>Task.CompletedTask,token,services.BusinessClock,services.Scheduler,originalCheckpoint);
  return new(binding,services,grant,proposal,session);
 }
 public Task<EsDailySubmissionResult?> RequestMatchedCloseAsync(CancellationToken token)
  =>RequestMatchedCloseCoreAsync(binding.ReadOriginalRecordedCloseLimit(originalProposal.SignedQuantity),token);
 async Task<EsDailySubmissionResult?> RequestMatchedCloseCoreAsync(decimal recordedLimitPrice,CancellationToken token)
 {
  if(services.BusinessClock.GetUtcNow().UtcDateTime!=binding.RecoveryBusinessUtc)throw new InvalidDataException("RECOVERY.TRUTHFUL_FINANCIAL_CLOCK_REQUIRED");
  var coverage=await services.Broker.ReadSubmissionCoverageAsync(session.OwnerEpoch,100000,token);
  RequireCoverage(coverage);
  // A lost reply must inspect the existing immutable matched close; never generate a second close intent.
  var closes=coverage.Orders.Where(x=>x.Request.IsClosing&&x.Identity?.GrantId==grant.GrantId&&x.Identity.TradeId==binding.TradeId).ToArray();
  if(closes.Length>1||closes.Any(x=>x.Identity!.DecisionId!=binding.CloseDecisionId))throw new InvalidDataException("RECOVERY.FOREIGN_OR_DUPLICATE_CLOSE");
  if(closes.Length==1)
  {
   var prior=closes[0];var reserved=await EsDailyExecutionEventStore.FindReservationAsync(services.Sources,binding.Lane,Guid.Empty,prior.Request.OperationId,token);
   if(reserved?.Proposal is not{} priorProposal||priorProposal.IntentId!=prior.Request.OperationId||priorProposal.DecisionId!=binding.CloseDecisionId||priorProposal.ExistingTradeId!=binding.TradeId||priorProposal.SignedQuantity!=-originalProposal.SignedQuantity||priorProposal.Contract!=binding.Contract)
    throw new InvalidDataException("RECOVERY.PERSISTED_MATCHED_CLOSE_REQUIRED");
   if(binding.OriginalPendingClose is{} pending){var proof=RetainedPendingCloseIntent.Read(pending);proof.Require(binding,originalProposal,prior);proof.RequireSameDurableProposal(priorProposal);}
   return null;
  }
  if(binding.OriginalPendingClose is not null)throw new InvalidDataException("RECOVERY.EXISTING_CLOSE_MISSING_NO_RESUBMISSION");
  var result=await session.SubmitClosingAsync(binding.CloseDecisionId,originalProposal.Strategy,binding.LastAcknowledgedRawOrdinal,recordedLimitPrice);
  await session.DrainCommittedAsync(token);
  if(result.Outcome is "Unresolved" or "Rejected")throw new InvalidOperationException("RECOVERY.NORMAL_MATCHED_CLOSE_NOT_ACCEPTED:"+result.Category);
  return result;
 }
 public async Task<BrokerSubmissionRecovery> ReadAndReconcileAsync(CancellationToken token)
 {
  await session.DrainCommittedAsync(token);
  var coverage=await services.Broker.ReadSubmissionCoverageAsync(session.OwnerEpoch,100000,token);RequireCoverage(coverage);
  var state=await EsDailyExecutionEventStore.LoadCommittedAsync(services.Sources,binding.Lane,token);
  if(state.Exposure is null||state.Exposure.SnapshotRevision<coverage.CommitRevision)await session.RefreshClosingRecoveryAsync(token);
  else if(state.Exposure.SnapshotRevision!=coverage.CommitRevision||state.Holds.Count!=0)throw new InvalidOperationException("RECOVERY.GENUINE_EXPOSURE_ADVANCE_REQUIRED");
  await services.Accounting.ReconcileAsync(grant,coverage,token);return coverage;
 }
 public async Task<WorkerPinnedFile> PrepareRetirementIntentAsync(string newPath,CancellationToken token)
 {
  var coverage=await ReadAndReconcileAsync(token);RequireFlat(coverage);
  await session.DisposeAsync();stopped=true;
  var snapshot=await services.Financial.ReadAsync(grant.PortfolioId,token);var entity=new FinancialExecutionId(grant.PortfolioId,grant.OwnerGeneration);
  if(binding.RetirementOperationId!=grant.OwnerGeneration)throw new InvalidDataException("RECOVERY.NORMAL_RETIREMENT_OPERATION_REQUIRED");
  if(File.Exists(newPath))
  {
   var prior=WorkerV2Files.ReadJson<RetireEsDailyStandingGrantCommand>(newPath,1048576);RequireRetirement(prior);
   var bytes=WorkerV2Files.Read(newPath,1048576);return new(newPath,bytes.Length,WorkerV2Files.Hash(bytes));
  }
  var now=services.BusinessClock.GetUtcNow().UtcDateTime;
  var command=new RetireEsDailyStandingGrantCommand{CommandId=binding.RetirementOperationId,OperationId=binding.RetirementOperationId,PortfolioId=grant.PortfolioId,EntityId=entity,
   CorrelationId=binding.RecoveryOperationId,CausationId=binding.CloseDecisionId,Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),
   ExpectedFinancialRevision=snapshot.Revision,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(2),Access=new("EsDailyPaper",["PortfolioAdministrator"]),
   Body=new(){GrantId=grant.GrantId,ExpectedBrokerOwnerEpoch=session.OwnerEpoch,MinimumBrokerCommitRevision=coverage.CommitRevision,MaximumRecoveryRecords=100000,Reason="Explicit isolated financial recovery close; original lifecycle failure preserved"}};
  command=command with{InputSha256=FinancialCanonicalHash.Request(command)};RequireRetirement(command);WorkerV2Files.WriteImmutable(newPath,command);
  var data=WorkerV2Files.Read(newPath,1048576);return new(newPath,data.Length,WorkerV2Files.Hash(data));
 }
 public async Task<EsDailyStandingGrantRetiredEvent> RetireAsync(WorkerPinnedFile originalIntent,CancellationToken token)
 {
  if(!stopped)throw new InvalidOperationException("RECOVERY.SESSION_STOP_BEFORE_RETIRE_REQUIRED");
  WorkerV2Files.Verify(originalIntent);var command=WorkerV2Files.ReadJson<RetireEsDailyStandingGrantCommand>(originalIntent.Path,1048576);RequireRetirement(command);
  return await new EsDailyStandingGrantRetirement(services.Transactions,services.Broker).RetireAsync(command,token);
 }
 void RequireRetirement(RetireEsDailyStandingGrantCommand c)
 {
  if(c.OperationId!=binding.RetirementOperationId||c.OperationId!=grant.OwnerGeneration||c.PortfolioId!=grant.PortfolioId||c.Body.GrantId!=grant.GrantId||c.Body.ExpectedBrokerOwnerEpoch!=session.OwnerEpoch||c.InputSha256!=FinancialCanonicalHash.Request(c))
   throw new InvalidDataException("RECOVERY.EXACT_NORMAL_RETIREMENT_INTENT_REQUIRED");
 }
 static void RequireFlat(BrokerSubmissionRecovery c)
 {
  if(c.Account.Positions.Any(x=>x.SignedQuantity!=0)||c.Orders.Length!=2||c.Orders.Any(x=>!x.Filled||x.Cancelled)||c.Orders.Count(x=>x.Request.IsClosing)!=1||c.Receipts.Any(x=>x.Outcome==BrokerDispatchOutcome.OutcomeUnknown))
   throw new InvalidOperationException("RECOVERY.ACTUAL_MATCHED_FLAT_COVERAGE_REQUIRED");
 }
 void RequireCoverage(BrokerSubmissionRecovery coverage)=>RetainedFinancialRecoveryRules.RequireHistory(binding,grant,originalProposal,coverage,session.OwnerEpoch,true);
 static string OriginalRecoveryCheckpointHash(EsDailyTradeExecutionCheckpointEvent c)=>FinancialCanonicalHash.Compute(new{c.SourceRevision,c.OwnerGeneration,c.Grant,c.Armed,c.BrokerOwnerEpoch,c.Exposure,c.Holds,c.Consumed});
 public async ValueTask DisposeAsync(){await session.DisposeAsync();stopped=true;}
}
