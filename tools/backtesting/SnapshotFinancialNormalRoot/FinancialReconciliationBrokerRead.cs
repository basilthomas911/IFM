using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.TradeBroker.Mapping;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Reads an active owner's normal coverage, or the same complete committed history
/// after normal ownership release. This never obtains or changes submission ownership.</summary>
internal static class FinancialReconciliationBrokerRead
{
 internal static async Task<(BrokerSubmissionOwnership Ownership,BrokerSubmissionRecovery Coverage)> ReadAsync(
  ITradeBroker broker,int maximumRecords,Func<CancellationToken,Task<FinancialRawBrokerRead>> readReleased,string isolationScope,CancellationToken token)
 {
  var ownership=await broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
  if(ownership.ExclusiveOwnerActive)
   return (ownership,await broker.ReadSubmissionCoverageAsync(ownership.OwnerEpoch,maximumRecords,token).ConfigureAwait(false));
  var released=await readReleased(token).ConfigureAwait(false);
  if(ownership.AccountAlias!=released.Ownership.AccountAlias||ownership.OwnerEpoch!=released.Ownership.OwnerEpoch||ownership.BrokerGeneration!=released.Ownership.BrokerGeneration||ownership.CommitRevision!=released.Ownership.CommitRevision||released.Ownership.ExclusiveOwnerActive)
   throw new InvalidDataException("FINANCIAL.ROOT.RELEASED_BROKER_CUT_CHANGED");
  return (released.Ownership,MapReleased(released,isolationScope,maximumRecords));
 }
 internal static BrokerSubmissionRecovery MapReleased(FinancialRawBrokerRead read,string isolationScope,int maximumRecords)
 {
  var p=read.Checkpoint??throw new InvalidDataException("FINANCIAL.ROOT.RELEASED_CHECKPOINT_REQUIRED");var o=read.Ownership;var a=read.Account;
  if(maximumRecords<1||o.ExclusiveOwnerActive||o.OwnerEpoch<=0||p.SubmissionOwnerEpoch!=o.OwnerEpoch||p.ReleasedSubmissionEpoch!=o.OwnerEpoch||p.IsolationScope!=isolationScope||p.AccountAlias!=o.AccountAlias||a.AccountAlias!=o.AccountAlias||!a.Complete||a.Currency!="USD"||p.Generation!=o.BrokerGeneration||a.Generation!=o.BrokerGeneration||p.CommitRevision!=o.CommitRevision||a.SourceSequence!=o.CommitRevision||p.Cash!=a.CashBalance||EmulatorCheckpointScope.Hash(p)!=read.CommittedCheckpointHash||read.LedgerStatus.PendingCommit||read.LedgerStatus.AccountAlias!=o.AccountAlias||read.LedgerStatus.Generation!=p.Generation||read.LedgerStatus.CommitRevision!=p.CommitRevision||read.LedgerStatus.Sequence!=p.Sequence)
   throw new InvalidDataException("FINANCIAL.ROOT.RELEASED_CHECKPOINT_IDENTITY_OR_CUT_INVALID");
  if(p.Orders is null||p.Operations is null||p.Observations is null||p.Journal is null||p.Positions is null||p.PendingReplayOperations is{Length:>0}||p.Quarantines is{Length:>0}||p.HistoricalCashReconciliations is{Length:>0}||p.PositionRecoveries is{Length:>0}||p.Journal.LongLength!=p.Sequence||p.Journal.Where((entry,index)=>entry.Sequence!=index+1L).Any())
   throw new InvalidDataException("FINANCIAL.ROOT.RELEASED_FULL_HISTORY_REQUIRED");
  var identities=p.SubmissionIdentities??[];
  if((long)p.Orders.Length+p.Operations.Length+p.Observations.Length+identities.Length>maximumRecords)
   throw new InvalidDataException("FINANCIAL.ROOT.RELEASED_HISTORY_BOUND");
  var indexed=identities.ToDictionary(i=>i.OperationId);
  // These are exactly the normal ReadHistory fields, mapped by the normal application mapper.
  return new(o.AccountAlias,o.OwnerEpoch,o.BrokerGeneration,o.CommitRevision,p.Sequence,a,
   [..p.Orders.Select(order=>new BrokerRecoveredSubmission(TradeBrokerMapper.ToApplication(order.Request),indexed.TryGetValue(order.Request.OperationId,out var identity)?TradeBrokerMapper.ToApplication(identity):null,order.Revision,order.FilledStrategyUnits,order.Filled,order.Cancelled))],
   [..p.Observations.Select(TradeBrokerMapper.ToApplication)],[..identities.Select(TradeBrokerMapper.ToApplication)],[..p.Operations.Select(operation=>TradeBrokerMapper.ToApplication(operation.Receipt))]);
 }
}
