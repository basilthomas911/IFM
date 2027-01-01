namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 BacktestingResidentSaveInput? discardRequest;
 public async Task<BacktestingResidentOutput> DiscardAsync(BacktestingResidentSaveInput input,CancellationToken token=default)
 {
  Task joined;lock(gate){RequireOpen();if(financialScope is not null||financialJoinTask is{IsCompleted:false})throw Failure(409,"BACKTEST.RESIDENT.FINANCIAL_RETAINED");var run=RequireRun(input.RunId);RequireSaveScope(input,run,discardRequest?.OperationId==input.OperationId);if(!run.IsTerminal||Saving||Exporting)throw Failure(409,"BACKTEST.RESIDENT.RESULT_NOT_DISCARDABLE");joined=Task.WhenAll(running??Task.CompletedTask,cancellationCallbacks??Task.CompletedTask);}
  await joined.WaitAsync(token).ConfigureAwait(false);
  lock(gate)
  {
   RequireOpen();var run=RequireRun(input.RunId);RequireSaveScope(input,run,discardRequest?.OperationId==input.OperationId);if(discardRequest?.OperationId==input.OperationId){if(discardRequest!=input)throw Failure(409,"BACKTEST.RESIDENT.DISCARD_OPERATION_CONFLICT");return Output(run.RunId);}if(Saving||Exporting)throw Failure(409,"BACKTEST.RESIDENT.SAVE_IN_PROGRESS");
   discardRequest=input;saveState="Discarded";saveError=null;saveSnapshot=null;saveRequest=null;saving=null;result=null;resultBuffer=null;context=context! with{Results=null};running=null;cancellationCallbacks=null;cancellation?.Dispose();cancellation=null;current=run with{Revision=run.Revision+1};AppendStatus("Result","Current in-memory output explicitly discarded; execution outcome is unchanged.");return Output(run.RunId);
  }
 }
}
