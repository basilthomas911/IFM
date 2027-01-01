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
namespace Ifm.SnapshotFinancialRamRecoveryHost;
public sealed record RamRetainedFinancialExecutionServices(IPostgresEventTransaction Transactions,IEventSourceActorDbReadContext Sources,
 ICommandActorContext<EsDailyTradeExecutionCommandActor> Context,ActorSystemBootstrap Bootstrap,ITradeBroker Broker,ISequenceIdApi Identifiers,
 EsDailyPortfolioRiskEvaluator Evaluator,ILogger<EsDailyTradeExecutionCommandActor> Logger,INatsConnection Connection,EsDailyFillAccounting Accounting,
 TimeProvider BusinessClock,IReplayBusinessScheduler Scheduler,FinancialAuthorityPreparationStore Financial)
{
 public IPortfolioFinancialApi? FinancialApi{get;init;}
 public Func<EsDailyExecutionGrant,BrokerSubmissionRecovery,CancellationToken,Task<int>>? HistoricalAccountingContinuation{get;set;}
}
/// <summary>Closing-only owner of an existing financial lane. No strategy, capital import, grant issuance or fresh resource initialization.</summary>
public sealed class RamRetainedFinancialExecutionOwner:IAsyncDisposable
{
 readonly RamRetainedFinancialRecoveryBinding binding;readonly RamRetainedFinancialExecutionServices services;readonly EsDailyExecutionGrant grant;
 readonly EsDailyExecutionProposal originalProposal;readonly EsDailyExecutionSession session;
 bool stopped;
 RamRetainedFinancialExecutionOwner(RamRetainedFinancialRecoveryBinding b,RamRetainedFinancialExecutionServices s,EsDailyExecutionGrant g,EsDailyExecutionProposal p,EsDailyExecutionSession current)
 {binding=b;services=s;grant=g;originalProposal=p;session=current;}
 public long RecoveredBrokerOwnerEpoch=>session.OwnerEpoch;
 public static async Task<RamRetainedFinancialExecutionOwner> StartAsync(RamRetainedFinancialRecoveryBinding binding,RamRetainedFinancialExecutionServices services,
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
  RamRecoveryFiles.Verify(binding.OriginalCheckpoint);var originalCheckpoint=RamRecoveryFiles.ReadJson<EsDailyTradeExecutionCheckpointEvent>(binding.OriginalCheckpoint.Path,33554432);
  var originalState=await EsDailyExecutionEventStore.LoadCommittedAsync(services.Sources,binding.Lane,token,originalCheckpoint.SourceRevision);
  var proven=originalState.CaptureCheckpoint(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State.EsDailyTradeExecutionCommandState.SourceStream(binding.Lane),binding.RecoveryBusinessUtc);
  if(originalCheckpoint.SourceRevision<=0||OriginalRecoveryCheckpointHash(originalCheckpoint)!=OriginalRecoveryCheckpointHash(proven))throw new InvalidDataException("RECOVERY.ORIGINAL_CHECKPOINT_PREFIX_REQUIRED");
  var ownership=await services.Broker.ReadSubmissionOwnershipAsync(token);
  if(ownership.AccountAlias!=binding.Account||ownership.OwnerEpoch!=binding.OriginalBrokerOwnerEpoch||ownership.CommitRevision<binding.MinimumBrokerCommitRevision)
   throw new InvalidDataException("RECOVERY.FIRST_START_ORIGINAL_BROKER_EPOCH_REQUIRED");
  // The normal session restores durable history, persists exact recovery intent and advances the broker fence before Adopt/Arm.
  var before=await services.Broker.ReadSubmissionCoverageAsync(ownership.OwnerEpoch,100000,token);
  RamRetainedFinancialRecoveryRules.RequireHistory(binding,grant,proposal,before,ownership.OwnerEpoch,false);
  EsDailyExecutionHold? originalPendingHold=null;
  if(binding.OriginalPendingClose is{} pendingPin)
  {
   var pending=RamRetainedPendingCloseIntent.Read(pendingPin);var close=before.Orders.Single(x=>x.Request.IsClosing);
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
 /// <summary>Inspect only the durable original close. This owner cannot submit any order.</summary>
 public async Task<BrokerSubmissionRecovery> InspectExistingCloseAsync(CancellationToken token)
 {
  if(services.BusinessClock.GetUtcNow().UtcDateTime!=binding.RecoveryBusinessUtc)throw new InvalidDataException("RECOVERY.RAM.TRUTHFUL_CLOCK_REQUIRED");
  var coverage=await services.Broker.ReadSubmissionCoverageAsync(session.OwnerEpoch,100000,token);
  RequireCoverage(coverage);
  var close=coverage.Orders.Single(x=>x.Request.IsClosing);
  var reserved=await EsDailyExecutionEventStore.FindReservationAsync(services.Sources,binding.Lane,Guid.Empty,close.Request.OperationId,token);
  RamRetainedPendingCloseIntent.Read(binding.OriginalPendingClose).RequireSameDurableProposal(reserved?.Proposal??throw new InvalidDataException("RECOVERY.RAM.DURABLE_CLOSE_REQUIRED"));
  return coverage;
 }
 public async Task<BrokerSubmissionRecovery> ReadAndReconcileAsync(CancellationToken token)
 {
  await session.DrainCommittedAsync(token);
  var coverage=await services.Broker.ReadSubmissionCoverageAsync(session.OwnerEpoch,100000,token);RequireCoverage(coverage);
  var state=await EsDailyExecutionEventStore.LoadCommittedAsync(services.Sources,binding.Lane,token);
  if(state.Exposure is null||state.Exposure.SnapshotRevision<coverage.CommitRevision)await session.RefreshClosingRecoveryAsync(token);
  else if(state.Exposure.SnapshotRevision!=coverage.CommitRevision||state.Holds.Count!=0)throw new InvalidOperationException("RECOVERY.GENUINE_EXPOSURE_ADVANCE_REQUIRED");
  if(services.HistoricalAccountingContinuation is{} continuation)await continuation(grant,coverage,token);
  else await services.Accounting.ReconcileAsync(grant,coverage,token);
  return coverage;
 }
 public async Task<WorkerPinnedFile> PrepareRetirementIntentAsync(string newPath,CancellationToken token)
 {
  var coverage=await ReadAndReconcileAsync(token);RequireFlat(coverage);
  await session.DisposeAsync();stopped=true;
  var snapshot=await services.Financial.ReadAsync(grant.PortfolioId,token);var entity=new FinancialExecutionId(grant.PortfolioId,grant.OwnerGeneration);
  if(binding.RetirementOperationId!=grant.OwnerGeneration)throw new InvalidDataException("RECOVERY.NORMAL_RETIREMENT_OPERATION_REQUIRED");
  if(RamRecoveryFiles.Exists(newPath))
  {
   var prior=RamRecoveryFiles.ReadJson<RetireEsDailyStandingGrantCommand>(newPath,1048576);RequireRetirement(prior);
   var bytes=RamRecoveryFiles.Read(newPath,1048576);return new(newPath,bytes.Length,WorkerV2Files.Hash(bytes));
  }
  var now=services.BusinessClock.GetUtcNow().UtcDateTime;
  var command=new RetireEsDailyStandingGrantCommand{CommandId=binding.RetirementOperationId,OperationId=binding.RetirementOperationId,PortfolioId=grant.PortfolioId,EntityId=entity,
   CorrelationId=binding.RecoveryOperationId,CausationId=binding.CloseDecisionId,Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),
   ExpectedFinancialRevision=snapshot.Revision,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(2),Access=new("EsDailyPaper",["PortfolioAdministrator"]),
   Body=new(){GrantId=grant.GrantId,ExpectedBrokerOwnerEpoch=session.OwnerEpoch,MinimumBrokerCommitRevision=coverage.CommitRevision,MaximumRecoveryRecords=100000,Reason="Explicit isolated financial recovery close; original lifecycle failure preserved"}};
  command=command with{InputSha256=FinancialCanonicalHash.Request(command)};RequireRetirement(command);RamRecoveryFiles.WriteImmutable(newPath,command);
  var data=RamRecoveryFiles.Read(newPath,1048576);return new(newPath,data.Length,WorkerV2Files.Hash(data));
 }
 public async Task<EsDailyStandingGrantRetiredEvent> RetireAsync(WorkerPinnedFile originalIntent,CancellationToken token)
 {
  if(!stopped)throw new InvalidOperationException("RECOVERY.SESSION_STOP_BEFORE_RETIRE_REQUIRED");
  RamRecoveryFiles.Verify(originalIntent);var command=RamRecoveryFiles.ReadJson<RetireEsDailyStandingGrantCommand>(originalIntent.Path,1048576);RequireRetirement(command);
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
 void RequireCoverage(BrokerSubmissionRecovery coverage)=>RamRetainedFinancialRecoveryRules.RequireHistory(binding,grant,originalProposal,coverage,session.OwnerEpoch,true);
 static string OriginalRecoveryCheckpointHash(EsDailyTradeExecutionCheckpointEvent c)=>FinancialCanonicalHash.Compute(new{c.SourceRevision,c.OwnerGeneration,c.Grant,c.Armed,c.BrokerOwnerEpoch,c.Exposure,c.Holds,c.Consumed});
 public async ValueTask DisposeAsync(){await session.DisposeAsync();stopped=true;}
}
