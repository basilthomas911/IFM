namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 Task RequestCancellation()=>cancellationCallbacks??=cancellation?.CancelAsync()??Task.CompletedTask;
 public async Task<BacktestingRunReceipt> StopAsync(BacktestingStopInput input,CancellationToken token=default)
 {
  Task joined;
  lock(gate)
  {
   var run=RequireRun(input.RunId);
   if(input.OperationId==Guid.Empty||input.Generation!=run.Generation)throw Failure(409,"BACKTEST.RESIDENT.STOP_FENCED");
   if(stopRequest?.OperationId==input.OperationId){if(input!=stopRequest)throw Failure(409,"BACKTEST.RESIDENT.STOP_OPERATION_CONFLICT");}
   else
   {
    // Progress publications advance revision; a same-generation cancellation remains valid.
    if(input.ExpectedRevision<1||input.ExpectedRevision>run.Revision)throw Failure(409,"BACKTEST.RESIDENT.STOP_REVISION_CONFLICT");
    if(run.IsTerminal||!Busy)return run;
    stopRequest=input;current=run with{Revision=run.Revision+1,Stage="Stopping",UpdatedAtUtc=clock.GetUtcNow(),Detail="Cancellation requested; waiting for actual runner and cancellation callbacks to join."};
   }
   joined=Task.WhenAll(running??Task.CompletedTask,RequestCancellation());
  }
  await joined.WaitAsync(token).ConfigureAwait(false);lock(gate)return RequireRun(input.RunId);
 }
 public async Task StopAndJoinAsync(CancellationToken token=default)
 {
  Task joined;lock(gate){closed=true;joined=Task.WhenAll(running??Task.CompletedTask,RequestCancellation(),saving??Task.CompletedTask,exporting??Task.CompletedTask,financialJoinTask??Task.CompletedTask);}
  await joined.WaitAsync(token).ConfigureAwait(false);
  lock(gate)if(financialScope is not null)throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_RETAINED");
  await JoinAuditOwnersAsync(token).ConfigureAwait(false);
 }
 // Host joins with its bounded token first. Disposal never repeats an unbounded join.
 public ValueTask DisposeAsync()
 {
  lock(gate){closed=true;_=RequestCancellation();if(Busy||Saving||Exporting)throw new InvalidOperationException("BACKTEST.RESIDENT.UNJOINED_RUNNER");cancellation?.Dispose();cancellation=null;}
  return ValueTask.CompletedTask;
 }
}

