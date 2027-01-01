using System.Diagnostics;
using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 public async Task<BacktestingResidentOutput> SaveAsync(BacktestingResidentSaveInput input,bool retry=false,CancellationToken token=default)
 {
  Task joined;lock(gate){RequireOpen();var run=RequireRun(input.RunId);RequireSaveScope(input,run,saveRequest?.OperationId==input.OperationId);if(!run.IsTerminal)throw Failure(409,"BACKTEST.RESIDENT.REPLAY_NOT_JOINED");joined=Task.WhenAll(running??Task.CompletedTask,cancellationCallbacks??Task.CompletedTask);}
  await joined.WaitAsync(token).ConfigureAwait(false);Task operation;
  lock(gate)
  {
   RequireOpen();var run=RequireRun(input.RunId);RequireSaveScope(input,run,saveRequest?.OperationId==input.OperationId);
   if(saveRequest?.OperationId==input.OperationId){if(saveRequest!=input)throw Failure(409,"BACKTEST.RESIDENT.SAVE_OPERATION_CONFLICT");operation=saving??Task.CompletedTask;}
   else
   {
    if(Saving)throw Failure(409,"BACKTEST.RESIDENT.SAVE_IN_PROGRESS");if(saveState=="Saved")return Output(run.RunId);
    if(saveState=="Discarded")throw Failure(409,"BACKTEST.RESIDENT.RESULT_DISCARDED");
    if(saveState=="SaveFailed"&&!retry)throw Failure(409,"BACKTEST.RESIDENT.RETRY_SAVE_REQUIRED");if(retry&&saveState!="SaveFailed")throw Failure(409,"BACKTEST.RESIDENT.SAVE_NOT_FAILED");
    if(resultStore is null)throw Failure(503,"BACKTEST.RESIDENT.RESULT_STORE_NOT_CONFIGURED");
    var output=Output(run.RunId);saveSnapshot??=new(output.Run,output.PreparedSessionId,output.ConfigurationRevision,output.Strategies,output.ExecutionOutcome,output.Result,output.View,measurements with{SaveMilliseconds=null},context!.Input,statusRows.ToImmutableArray()){SourceEpoch=output.SourceEpoch,PreparedProfileId=binding?.PreparedProfileId,RuntimeView=output.RuntimeView,FinancialStatus=output.FinancialStatus,AuditStatus=output.AuditStatus,FinancialView=output.FinancialView,FinancialViewError=output.FinancialViewError};
    saveRequest=input;saveState="Saving";saveError=null;current=run with{Revision=run.Revision+1};AppendStatus("Save",retry?"Retrying save of the same retained result; no replay or preparation.":"Saving the joined replay result.");var started=Stopwatch.GetTimestamp();
    var frozen=saveSnapshot;operation=saving=Task.Run(()=>PersistResultAsync(frozen!,started,token));
   }
  }
  await operation.WaitAsync(token).ConfigureAwait(false);return Output(input.RunId);
 }
 static void RequireSaveScope(BacktestingResidentSaveInput input,BacktestingRunReceipt run,bool duplicate)
 {if(input.OperationId==Guid.Empty||input.Generation!=run.Generation)throw Failure(409,"BACKTEST.RESIDENT.SAVE_FENCED");if(!duplicate&&input.ExpectedRevision!=run.Revision)throw Failure(409,"BACKTEST.RESIDENT.SAVE_REVISION_CONFLICT");}
 async Task PersistResultAsync(BacktestingResidentSaveSnapshot snapshot,long started,CancellationToken token)
 {
  BacktestingResidentSavedArtifact? artifact=null;string? error=null;
  try{artifact=await resultStore!.SaveAsync(snapshot,token).ConfigureAwait(false);if(artifact is null)throw new InvalidDataException("Result store returned no artifact.");}
  catch(OperationCanceledException){error="BACKTEST.RESIDENT.RESULT_SAVE_CANCELLED_RETRY_OR_DISCARD";}
  catch(Exception failure){error="BACKTEST.RESIDENT.RESULT_SAVE_FAILED:"+failure.GetType().Name;
   if(failure is InvalidDataException&&failure.Message.StartsWith("BACKTEST.RESIDENT.",StringComparison.Ordinal)&&failure.Message.Length<=128&&failure.Message.All(c=>char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c is '.' or '_'))error+=":"+failure.Message;}
  lock(gate)
  {
   if(current?.RunId!=snapshot.Run.RunId)throw new InvalidOperationException("Save ownership changed.");saveState=error is null?"Saved":"SaveFailed";saveError=error;savedArtifact=artifact;measurements=measurements with{SaveMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds};current=current with{Revision=current.Revision+1};AppendStatus("Save",error is null?"Result saved; execution outcome is unchanged.":"Result save failed; output retained. Retry Save or explicitly Discard before another run.");
  }
 }
}
