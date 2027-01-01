using System.Diagnostics;
using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 readonly IBacktestingResidentExportStore? exportStore;
 Task? exporting;string exportState="NotRequested";string? exportError;BacktestingResidentSavedArtifact? exportArtifact;BacktestingResidentSaveInput? exportRequest;BacktestingResidentSaveSnapshot? exportSnapshot;
 bool Exporting=>exporting is{IsCompleted:false};
 public BacktestingResidentSession(TimeProvider clock,IEnumerable<IBacktestingResidentResultStore>? resultStores,IEnumerable<IBacktestingResidentExportStore>? exportStores):this(clock,resultStores){exportStore=exportStores?.SingleOrDefault();}
 public async Task<BacktestingResidentOutput> ExportAsync(BacktestingResidentSaveInput input,bool retry=false,CancellationToken token=default)
 {
  Task operation;lock(gate){RequireOpen();var run=RequireRun(input.RunId);RequireSaveScope(input,run,exportRequest?.OperationId==input.OperationId);
   if(CurrentAuditStatus()?.AuditEncodingVersion=="EsDaily.BinaryAudit.MessagePack.v1")throw Failure(409,"BACKTEST.RESIDENT.BINARY_EXPORT_UNSUPPORTED");
   if(exportRequest?.OperationId==input.OperationId){if(exportRequest!=input)throw Failure(409,"BACKTEST.RESIDENT.EXPORT_OPERATION_CONFLICT");operation=exporting??Task.CompletedTask;}
   else{
    if(!run.IsTerminal||saveState!="Saved"||Saving||Exporting)throw Failure(409,"BACKTEST.RESIDENT.EXPORT_REQUIRES_SAVED_RESULT");
    if(exportStore is null)throw Failure(503,"BACKTEST.RESIDENT.EXPORT_STORE_NOT_CONFIGURED");
    if(exportState=="Exported")return Output(run.RunId);
    if(retry!=(exportState=="ExportFailed"))throw Failure(409,"BACKTEST.RESIDENT.EXPORT_RETRY_STATE_CONFLICT");
    var output=Output(run.RunId);exportSnapshot??=new(output.Run,output.PreparedSessionId,output.ConfigurationRevision,output.Strategies,output.ExecutionOutcome,output.Result,output.View,output.Measurements??new(),context!.Input,output.StatusRows){SourceEpoch=output.SourceEpoch,PreparedProfileId=binding?.PreparedProfileId,RuntimeView=output.RuntimeView,FinancialStatus=output.FinancialStatus,AuditStatus=output.AuditStatus,FinancialView=output.FinancialView,FinancialViewError=output.FinancialViewError};
    exportRequest=input;exportState="Exporting";exportError=null;current=run with{Revision=run.Revision+1};AppendStatus("Export","Exporting optional files from retained results; database Save is unchanged.");operation=exporting=Task.Run(()=>PersistExportAsync(exportSnapshot,token));
   }
  }
  await operation.WaitAsync(token);return Output(input.RunId);
 }
 async Task PersistExportAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {
  BacktestingResidentSavedArtifact? artifact=null;string? error=null;
  try{artifact=await exportStore!.SaveAsync(snapshot,token);if(artifact is null)throw new InvalidDataException("Export store returned no artifact");artifact=artifact with{StorageKind="FileExport"};}
  catch(OperationCanceledException){error="BACKTEST.RESIDENT.EXPORT_CANCELLED_RETRY_AVAILABLE";}
  catch(Exception e){error="BACKTEST.RESIDENT.EXPORT_FAILED:"+e.GetType().Name;}
  lock(gate){if(current?.RunId!=snapshot.Run.RunId)throw new InvalidOperationException("Export ownership changed");exportArtifact=artifact;exportError=error;exportState=error is null?"Exported":"ExportFailed";current=current with{Revision=current.Revision+1};AppendStatus("Export",error is null?"Optional result files exported; database Save remains confirmed.":"Optional export failed; database Save remains confirmed.");}
 }
}