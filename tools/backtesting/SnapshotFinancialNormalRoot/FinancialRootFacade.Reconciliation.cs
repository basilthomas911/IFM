using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using System.Globalization;
using System.Text.Json;
using Ifm.SnapshotFinancialReadback;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 readonly SemaphoreSlim readbackSerial=new(1,1);int actualReadbacks;FinancialActualReconciliationReadback? lastFinancialReadback;Task? actualFinancialOwnerStop;
 public FinancialActualReadbackLimits DescribeFinancialReadbackPolicy()
 {
  ObjectDisposedException.ThrowIf(disposed,this);var limits=FinancialActualReadbackLimits.ComponentPolicy;limits.Require();
  if(checked(limits.MaximumReadbackBytes*limits.MaximumReadbacks)>profile.Resources.OriginalRetentionBytes||checked(limits.MaximumReadbackBytes*2+65536)>profile.Resources.ProcessMemoryBytes)throw new InvalidDataException("FINANCIAL.ROOT.READBACK_POLICY_EXCEEDS_ORIGINAL_RESOURCE_BUDGET");return limits;
 }
 void RequireActualFinancialCut(WorkerV2FinalCut cut,FinancialNativeDrainBoundary? drain=null)
 {
  if(drain is not null){if(nativeLifetimeSource is null)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_NATIVE_SOURCE_REQUIRED");FinancialNativeDrainRules.Require(invocation.Subject,nativeLifetimeSource.SourceBinding.NativeTradeEpoch,cut,drain);var observed=nativeLifetimeSource.ObservedEpoch.Acknowledged.LastOrDefault();if(clock.GetTimestamp()!=drain.OriginalClockNanoseconds||observed is null||observed.OriginalRawOrdinal!=drain.LastAcknowledgedOriginalRawOrdinal||observed.ActualApplySequence!=drain.LastAcknowledgedApplySequence||observed.ActualSourceReplayFrameId!=drain.LastActualSourceCausalFrameId)throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_DRAIN_SOURCE_AND_CLOCK_REQUIRED");}
  var actual=drain?.ActualDrainCut??cut;
  if(clock.ReplayFrameId is null||clock.GetUtcNow()!=actual.BusinessUtc||nativeLifetimeSource is null||nativeLifetimeSource.ObservedEpoch.HasUnconfirmedFrame||nativeLifetimeSource.ObservedEpoch.LastObservedAcknowledgedSequence!=actual.NativeAcknowledgedSequence)throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_ESTABLISHED_CUT_AND_FRAME_REQUIRED");
 }
 /// <summary>Actual broker/paper evidence and normal ledger queries. No expected trade/PnL input,
 /// order, exit policy, posting, clock movement or fabricated zero is supplied.</summary>
 public Task<FinancialActualReconciliationReadback> ReadActualFinancialReconciliationAsync(WorkerV2FinalCut cut,CancellationToken token)=>ReadFinancialCoreAsync(cut,null,token);
 public Task<FinancialActualReconciliationReadback> ReadActualFinancialReconciliationAsync(FinancialNativeDrainBoundary actualDrain,CancellationToken token)=>ReadFinancialCoreAsync(actualDrain.EntrySeal.Cut??throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_ENTRY_CUT_REQUIRED"),actualDrain,token);
 async Task<FinancialActualReconciliationReadback> ReadFinancialCoreAsync(WorkerV2FinalCut cut,FinancialNativeDrainBoundary? drain,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);var limits=DescribeFinancialReadbackPolicy();RequireActualFinancialCut(cut,drain);
  if(!await readbackSerial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.ROOT.READBACK_BUSY");
  try{
   if(actualFinancialOwnerStop is{IsCompleted:false})throw new InvalidOperationException("FINANCIAL.ROOT.FINANCIAL_OWNERS_STILL_STOPPING");if(actualReadbacks>=limits.MaximumReadbacks)throw new InvalidDataException("FINANCIAL.ROOT.READBACK_COUNT_BOUND");
   var broker=FinancialRootBrokerResolution.Resolve(injector,invocation.Subject.AccountId);if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=invocation.Subject.AccountId)throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_OWNED_EMULATOR_REQUIRED");
   var (ownership,coverage)=await FinancialReconciliationBrokerRead.ReadAsync(broker,limits.MaximumObservations,async ct=>{var emulator=injector.GetInstance<EmulatorLedger>();var store=injector.GetInstance<IEmulatorLedgerStore>();emulator.VerifyBacktestingClock(emulatorClock);if(store is not IEmulatorLedgerFileEvidence file||Path.GetFullPath(file.EffectivePath)!=Path.GetFullPath(ledgerPath))throw new InvalidOperationException("FINANCIAL.ROOT.RELEASED_ORIGINAL_FILE_OWNER_REQUIRED");return await FinancialReleasedBrokerRead.ReadReleasedAsync(broker,emulator,store,invocation.Subject.AccountId,ct).ConfigureAwait(false);},emulatorClock.IsolationScope,token).ConfigureAwait(false);RequireActualFinancialCut(cut,drain);if(coverage.Orders.Length>limits.MaximumOrders)throw new InvalidDataException("FINANCIAL.ROOT.READBACK_ORDER_BOUND");
   var portfolio=int.Parse(invocation.Subject.PortfolioId,NumberStyles.None,CultureInfo.InvariantCulture);var fund=int.Parse(invocation.Subject.FundId,NumberStyles.None,CultureInfo.InvariantCulture);
   var scope=new FinancialReadScope{PortfolioId=portfolio,FundId=fund,Access=new("OwnedFinancialReadback/"+invocation.Subject.RunId.ToString("N"),["LedgerRead"],[portfolio])};
   // Same normal repository implementations and verified original transaction owner; no alternate SQL.
   // Readback remains available after actual actor writers have been joined.
   var queries=new FinancialQueryStore(provider.GetRequiredService<IPostgresEventTransaction>(),timeProvider:clock);var date=DateOnly.FromDateTime((drain?.ActualDrainCut??cut).BusinessUtc.UtcDateTime);
   var ledger=await queries.ReadObserverSnapshotAsync(scope,new(date,date),token).ConfigureAwait(false);var trial=await queries.ReadAsync(scope,new GetTrialBalanceRequest(),token).ConfigureAwait(false);
   var posting=new List<FinancialActualPostingReceipt>();foreach(var operation in coverage.Orders.Where(o=>o.Filled).Select(o=>o.Request.OperationId).Distinct()){
    await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);RequireActualFinancialCut(cut,drain);posting.Add(new(operation,await queries.ReadAsync(scope,new GetPostingReceiptRequest(operation),token).ConfigureAwait(false)));
   }
   var callbacks=observations.Inspect();var joined=actualFinancialOwnerStop is{IsCompletedSuccessfully:true}&&actorLifetime.Task.IsCompletedSuccessfully&&brokerLifetime.Task.IsCompletedSuccessfully&&monitorLifetime.Task.IsCompletedSuccessfully;
   var inputs=new FinancialActualReadbackInputs(invocation.Subject,cut,paper?.ReplayEvidence,ownership,coverage,ledger,trial,posting.ToArray(),new(callbacks.UnsettledOrders,callbacks.UnsettledAccounts,accountObservations?.IsHealthy==true,joined),nativeLifetimeSource!.ObservedEpoch.LastObservedAcknowledgedSequence,nativeLifetimeSource.ObservedEpoch.HasUnconfirmedFrame){ActualDrainBoundary=drain is null?null:FinancialNativeDrainRules.Copy(drain)};
   var assessment=FinancialActualReadback.Assess(inputs,limits);await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);RequireActualFinancialCut(cut,drain);
   WorkerV2Files.Within(invocation.Worker.MutableDirectory,invocation.Worker.ProtocolDirectory);var directory=Path.Combine(invocation.Worker.ProtocolDirectory,"financial-reconciliation-originals");WorkerV2Files.Within(invocation.Worker.MutableDirectory,directory);WorkerV2Files.RequireSafePath(directory);Directory.CreateDirectory(directory);var path=Path.Combine(directory,"actual-financial-readback-"+(++actualReadbacks).ToString("D2",CultureInfo.InvariantCulture)+".json");
   var pin=await FinancialActualReadbackFile.WriteAsync(path,inputs,assessment,limits,token).ConfigureAwait(false);await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);RequireActualFinancialCut(cut,drain);return lastFinancialReadback=new(invocation.Subject,cut,assessment,pin){ActualDrainBoundary=drain is null?null:FinancialNativeDrainRules.Copy(drain)};
  }finally{readbackSerial.Release();}
 }
 /// <summary>Joins only actual flat financial owners. Native and clock ownership remains intact.</summary>
 public Task StopActualReconciledFinancialOwnersAsync(WorkerV2FinalCut cut,CancellationToken token)=>StopFinancialCoreAsync(cut,null,token);
 public Task StopActualReconciledFinancialOwnersAsync(FinancialNativeDrainBoundary actualDrain,CancellationToken token)=>StopFinancialCoreAsync(actualDrain.EntrySeal.Cut??throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_ENTRY_CUT_REQUIRED"),actualDrain,token);
 async Task StopFinancialCoreAsync(WorkerV2FinalCut cut,FinancialNativeDrainBoundary? drain,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);RequireActualFinancialCut(cut,drain);
  if(!await readbackSerial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.ROOT.READBACK_BUSY");
  try{
   var proof=lastFinancialReadback??throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FLAT_READBACK_REQUIRED_BEFORE_WRITER_STOP");WorkerV2Files.Verify(proof.ActualReadback);
   var sameCut=JsonSerializer.SerializeToUtf8Bytes(proof.Cut,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(cut,WorkerV2Files.Json));
   if(proof.Subject!=invocation.Subject||!sameCut||!JsonSerializer.SerializeToUtf8Bytes(proof.ActualDrainBoundary,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(drain,WorkerV2Files.Json))||!proof.Assessment.FlatObserved||proof.Assessment.RemainingPosition is not 0||proof.Assessment.PendingObligations.Length!=0||proof.Assessment.UnconfirmedBrokerWrites!=0||paper?.ReplayEvidence is not{Retired:true}||observations.Inspect() is{UnsettledOrders:>0}or{UnsettledAccounts:>0})throw new InvalidOperationException("FINANCIAL.ROOT.OPEN_OR_UNCERTAIN_FINANCIAL_OWNERS_MUST_BE_RETAINED");
   if(actualFinancialOwnerStop is not null){await actualFinancialOwnerStop.ConfigureAwait(false);return;}
   if(!monitorStarted||orderObservations is null||accountObservations is null||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_STARTED_FINANCIAL_OWNERS_REQUIRED");
   actualFinancialOwnerStop=StopActualFlatOwnersCoreAsync(token);await actualFinancialOwnerStop.ConfigureAwait(false);
  }finally{readbackSerial.Release();}
 }
 async Task StopActualFlatOwnersCoreAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);
  var execution=paper!.ExecuteTask??throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_EXECUTION_TASK_REQUIRED");if(execution.IsFaulted)await execution.ConfigureAwait(false);
  // Once real shutdown has begun, keep the same physical task awaiting it. A caller/deadline
  // cancellation must never turn an unfinished shared shutdown into joined writer evidence.
  await paper.StopAsync(CancellationToken.None).ConfigureAwait(false);if(!execution.IsCompleted)throw new InvalidOperationException("FINANCIAL.ROOT.PAPER_EXECUTION_NOT_JOINED");if(execution.IsFaulted)await execution.ConfigureAwait(false);monitorStarted=false;monitorLifetime.TrySetResult();
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);
  await orderObservations!.StopAsync().ConfigureAwait(false);await accountObservations!.StopAsync().ConfigureAwait(false);orderObservations=null;accountObservations=null;brokerLifetime.TrySetResult();
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);
  if(auditStarted&&!auditStopped)await StopSnapshotAuditAsync(token).ConfigureAwait(false);
  await startup!.ConfigureAwait(false);await actors!.ShutdownAsync(CancellationToken.None).ConfigureAwait(false);await StopJoinedNormalEventTransportAsync(token).ConfigureAwait(false);startup=null;actorLifetime.TrySetResult();
  if(observations.Inspect() is{UnsettledOrders:>0}or{UnsettledAccounts:>0})throw new InvalidOperationException("FINANCIAL.ROOT.CALLBACKS_NOT_JOINED_AFTER_STOP");
  // Do not stop the native process, virtual clock, database owner or their physical leases here.
 }
}

