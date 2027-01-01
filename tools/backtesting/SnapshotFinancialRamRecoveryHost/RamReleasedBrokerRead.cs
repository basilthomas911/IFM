using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialRamRecoveryHost;
internal sealed record RamRawBrokerRead(BrokerSubmissionOwnership Ownership,BrokerAccountSnapshot Account,EmulatorLedgerCheckpoint? Checkpoint,EmulatorOwnerCheckpointStatus LedgerStatus,string LedgerHash)
{public string CommittedCheckpointHash{get;init;}=LedgerHash;}
internal static class RamReleasedBrokerRead
{
 internal static async Task<RamRawBrokerRead> ReadReleasedAsync(ITradeBroker broker,EmulatorLedger ledger,IEmulatorLedgerStore store,string account,CancellationToken token)
 {var r=await ReadAsync(broker,ledger,store,account,token);if(r.Ownership.ExclusiveOwnerActive||r.Ownership.OwnerEpoch<=0||r.Checkpoint is not{} p||p.SubmissionOwnerEpoch!=r.Ownership.OwnerEpoch||p.ReleasedSubmissionEpoch!=r.Ownership.OwnerEpoch)throw new InvalidOperationException("PRETRADE.RELEASED.ACTUAL_COMMITTED_RELEASE_REQUIRED");return r;}
 static async Task<RamRawBrokerRead> ReadAsync(ITradeBroker broker,EmulatorLedger ledger,IEmulatorLedgerStore store,string expectedAccount,CancellationToken token)
 {
  var before=await broker.ReadSubmissionOwnershipAsync(token);var committed=ledger.ReadCommittedCheckpointStatus();var status=committed.Status;var hash=ledger.LedgerHash;var checkpoint=store.Load();var account=await broker.GetAccountSnapshotAsync(token);var direct=ledger.Snapshot();
  if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=expectedAccount||before.AccountAlias!=expectedAccount||status.AccountAlias!=expectedAccount||ledger.AccountAlias!=expectedAccount||status.PendingCommit||ledger.HasPendingCommit||!account.Complete||!direct.Complete||account.AccountAlias!=expectedAccount||account.Currency!="USD"||broker.Generation!=status.Generation||before.BrokerGeneration!=status.Generation||account.Generation!=status.Generation||direct.Generation!=status.Generation||account.SourceSequence!=status.CommitRevision||before.CommitRevision!=status.CommitRevision||direct.SourceSequence!=status.CommitRevision||direct.CashBalance!=account.CashBalance)throw new InvalidOperationException("PRETRADE.RAW.ACTUAL_ORIGINAL_COMMITTED_CUT_REQUIRED");
  if(checkpoint is not null&&(checkpoint.AccountAlias!=expectedAccount||checkpoint.Generation!=status.Generation||checkpoint.CommitRevision!=status.CommitRevision||checkpoint.Sequence!=status.Sequence||checkpoint.Cash!=account.CashBalance||EmulatorCheckpointScope.Hash(checkpoint)!=committed.CheckpointHash))throw new InvalidOperationException("PRETRADE.RAW.STORE_AND_OWNER_CUT_CHANGED");
  var after=await broker.ReadSubmissionOwnershipAsync(token);var committedAfter=ledger.ReadCommittedCheckpointStatus();var checkpointAfter=store.Load();if(after.AccountAlias!=before.AccountAlias||after.OwnerEpoch!=before.OwnerEpoch||after.BrokerGeneration!=before.BrokerGeneration||after.CommitRevision!=before.CommitRevision||after.ExclusiveOwnerActive!=before.ExclusiveOwnerActive||hash!=ledger.LedgerHash||committedAfter!=committed||(checkpoint is null)!=(checkpointAfter is null)||checkpointAfter is not null&&EmulatorCheckpointScope.Hash(checkpointAfter)!=committedAfter.CheckpointHash)throw new InvalidOperationException("PRETRADE.RAW.READ_CUT_CHANGED");
  return new(before,account,checkpoint,status,hash){CommittedCheckpointHash=committed.CheckpointHash};
 }
}
