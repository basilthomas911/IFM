using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamFinancialSourceOwner
{
 // Distinct cold seed shutdown: no strategy row, grant, order or financial owner ever existed.
 internal async Task JoinUnusedPreparationAsync(CancellationToken token)
 {
  if(rows!=0||lastRow!=0||current is not null||fault is not null||drained||resources.Paper.ActiveGrant is not null)
   throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_SOURCE_NOT_UNUSED");
  using(EnterCurrentFrame()){
   var account=await resources.Broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
   var owner=await resources.Broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
   if(!account.Complete||account.Positions.Any(p=>p.SignedQuantity!=0)||owner.ExclusiveOwnerActive)
    throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_MATERIAL_OWNER_PRESENT");
  }
  await resources.Barrier.WaitForChildrenAsync(frame!,token).ConfigureAwait(false);
  frame!.CompleteAfterDurableEffectsRegistered();await resources.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
  frame=null;drained=true;
 }
 public async ValueTask PrepareCompletionAsync(CancellationToken token)
 {
  Enter(token);
  try{
   if(drained||completing)return;
   if(fault is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault).Throw();
   if(current is not null)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.UNCONFIRMED_SOURCE_RETAINED");
   while(resources.Clock.NextTimerUtc<=resources.Clock.GetUtcNow())await DispatchTimersAsync(token).ConfigureAwait(false);
   using(EnterCurrentFrame())await resources.AwaitCurrentMaterialBoundaryAsync!(token).ConfigureAwait(false);
   completing=true;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 public async Task JoinAsync(CancellationToken token)
 {
  Enter(token);
  try{
   if(drained)return;
   if(fault is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault).Throw();
   if(!completing)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.COMPLETION_REQUIRED");
   using(EnterCurrentFrame()){
    var owner=await resources.Broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
    var account=await resources.Broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
    if(resources.Paper.ReplayEvidence is not{Retired:true} result||result.Session!=resources.Source.Identity.Session||
       !account.Complete||account.Positions.Any(p=>p.SignedQuantity!=0)||owner.ExclusiveOwnerActive||owner.AccountAlias!=account.AccountAlias)
     throw new InvalidOperationException("BACKTEST.RAM_SOURCE.ACTUAL_FINANCIAL_CLOSURE_PENDING");
   }
   await resources.Barrier.WaitForChildrenAsync(frame!,token).ConfigureAwait(false);
   frame!.CompleteAfterDurableEffectsRegistered();await resources.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
   var report=JsonSerializer.SerializeToUtf8Bytes(new{Schema="Backtesting.PreparedRamSourceJoin.v1",RunId,SourceEpoch,SourceKind="PreparedHistorical",
    AdmittedRows=rows,MonitoringObservations=resources.Source.LastSequence,FinancialRetired=true,QuotesSynthesized=false,
    IdleCoalescedPeriodicCallbacks,IdleCoalescingPasses,DispatchedTimerInstants,
    NativeReplayProfileSelected=false,SourceJournalProfileSelected=false,StrategyReplay=false});
   if(report.Length>settings.MaximumEvidenceBytes)throw new InvalidDataException("BACKTEST.RAM_SOURCE.EVIDENCE_LIMIT");
   using(var file=new FileStream(settings.EvidencePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){file.Write(report);file.Flush(true);}
   evidence=settings.EvidencePath;drained=true;frame=null;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
}
