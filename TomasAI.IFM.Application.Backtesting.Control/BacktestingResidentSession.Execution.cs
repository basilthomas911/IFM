using System.Security.Cryptography;
using System.Diagnostics;
using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed partial class BacktestingResidentSession
{
    async Task ExecuteAsync(BacktestingResidentRunContext active,IBacktestingResidentRunner operation,CancellationToken token)
    {
        var replayTimestamp=Stopwatch.GetTimestamp();BacktestingResidentRunResult? actual=null;string stage="Completed",detail="",evidence="";
        try
        {
            token.ThrowIfCancellationRequested();
            if(operation is IBacktestingResidentFinancialRunner financial)
            {
                IBacktestingResidentFinancialScope owned;
                try{owned=await financial.CreateScopeAsync(active,token).ConfigureAwait(false);}
                catch(BacktestingResidentFinancialScopeCreationFailure failure){RetainFinancialScope(active,failure.Scope);throw;}
                RetainFinancialScope(active,owned);
                token.ThrowIfCancellationRequested();
                actual=await owned.RunAsync(token).ConfigureAwait(false);
            }
            else actual=await operation.RunAsync(active,token).ConfigureAwait(false);
            stage=token.IsCancellationRequested?"Stopped":actual.Outcome==BacktestingResidentOutcome.Error?"Failed":"Completed";detail=actual.Detail;
        }
        catch(BacktestingResidentPartialFailure failure)
        {actual=failure.PartialResult with{Outcome=BacktestingResidentOutcome.Error,IsPartial=true};stage="Failed";detail=failure.Code=="BACKTEST.RESIDENT.RESULT_BYTE_LIMIT"?"BACKTEST.RESIDENT.RESULT_BYTE_LIMIT":"BACKTEST.RESIDENT.PARTIAL_FAILURE";}
        catch(OperationCanceledException)when(token.IsCancellationRequested){stage="Stopped";detail="Run cancelled and the installed runner joined.";}
        catch(Exception error){stage="Failed";detail=error is InvalidOperationException{Message:"BACKTEST.RAM_SOURCE.TIMER_LIMIT"}?error.Message:"BACKTEST.RESIDENT.RUNNER_FAILED:"+error.GetType().Name;}
        lock(gate){admissionComplete=true;measurements=measurements with{ReplayMilliseconds=Stopwatch.GetElapsedTime(replayTimestamp).TotalMilliseconds};}
        var financialFailure=await JoinFinancialScopeAsync(active).ConfigureAwait(false);
        if(financialFailure is not null){stage="Failed";detail=financialFailure;}
        resultBuffer!.Seal();
        try
        {
            if(actual is not null)
            {
                if(!Enum.IsDefined(actual.Outcome)||actual.Detail is null||actual.Detail.Length>4096||actual.Data.ValueKind==JsonValueKind.Undefined)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_INVALID");
                // Typed execution has no content-evidence hash until an explicit export/save boundary.
                if(!resultBuffer.HasRuntime)using(var bounded=new ResultHashStream(active.MaximumResultBytes-resultBuffer.Bytes)){JsonSerializer.Serialize(bounded,actual.Data);evidence=bounded.Complete();}
                actual=actual with{Data=actual.Data.Clone(),IsPartial=actual.IsPartial||token.IsCancellationRequested||stage=="Failed"};
            }
        }
        catch(Exception error){stage="Failed";detail=error is InvalidDataException&&error.Message is "BACKTEST.RESIDENT.RESULT_BYTE_LIMIT" or "BACKTEST.RESIDENT.RESULT_INVALID"?error.Message:"BACKTEST.RESIDENT.RESULT_INVALID";actual=null;}
        while(true)
        {
            Task? callbacks;lock(gate)callbacks=cancellationCallbacks;
            try{if(callbacks is not null)await callbacks.ConfigureAwait(false);}
            catch{stage="Failed";detail="BACKTEST.RESIDENT.CANCELLATION_CALLBACK_FAILED";}
            lock(gate)
            {
                if(!ReferenceEquals(callbacks,cancellationCallbacks))continue;
                if(context?.RunId!=active.RunId)throw new InvalidOperationException("Resident run ownership changed while executing.");
                if(token.IsCancellationRequested&&stage!="Failed"){stage="Stopped";detail="Run cancelled; bounded partial result retained after the runner and callbacks joined.";if(actual is not null)actual=actual with{IsPartial=true};}
                measurements=measurements with{JoinedRunMilliseconds=Stopwatch.GetElapsedTime(acceptedTimestamp).TotalMilliseconds};AppendStatus("Replay",stage=="Completed"?"Workflow replay completed and joined.":stage=="Stopped"?"Workflow replay cancelled and joined; bounded partial output retained.":"Workflow replay failed and joined; see its independent execution outcome.");
                result=actual;current=current! with{Revision=current.Revision+1,Stage=stage,Detail=detail,EvidenceSha256=evidence,UpdatedAtUtc=clock.GetUtcNow(),IsTerminal=true};return;
            }
        }
    }
    public BacktestingRunReceipt Run(Guid id){lock(gate)return RequireRun(id);}
    public BacktestingRunReceipt Operation(Guid id)
    {lock(gate)return current is{} found&&found.OperationId==id?found:throw Failure(404,"BACKTEST.OPERATION.NOT_FOUND");}
    public BacktestingResidentOutput Output(Guid id)
    {
        lock(gate)
        {
            RefreshFinancialView();
            var run=RequireRun(id);var selection=context!;
            var typed=resultBuffer?.RuntimeView(run.Revision,!run.IsTerminal||run.Stage!="Completed");
            return new(run,selection.PreparedSessionId,selection.ConfigurationRevision,selection.Strategies,
                run.Stage=="Stopped"?"Cancelled":run.Stage=="Failed"?"Failed":run.Stage=="Completed"?"Completed":run.Stage,saveState,result,
                result is not null||resultBuffer?.Bytes>0||typed is not null?null:run.IsTerminal?"BACKTEST.RESIDENT.RESULT_UNAVAILABLE":"BACKTEST.RESIDENT.RUN_PENDING",
                resultBuffer?.View(run.Revision,!run.IsTerminal||run.Stage!="Completed"),measurements,statusRows.ToImmutableArray(),saveError,savedArtifact,selection.Input.StartDate,selection.SourceEpoch){ExportState=exportState,ExportError=exportError,ExportArtifact=exportArtifact,RuntimeView=typed,FinancialStatus=financialStatus,AuditStatus=CurrentAuditStatus(),FinancialView=financialView,FinancialViewError=financialViewError};
        }
    }
    sealed class ResultHashStream(long maximum):Stream
    {
        readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long length;
        public string Complete()=>Convert.ToHexStringLower(hash.GetHashAndReset());
        public override void Write(byte[] b,int o,int c)=>Write(b.AsSpan(o,c));
        public override void Write(ReadOnlySpan<byte> bytes){if(bytes.Length>maximum-length)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_BYTE_LIMIT");hash.AppendData(bytes);length+=bytes.Length;}
        protected override void Dispose(bool disposing){if(disposing)hash.Dispose();base.Dispose(disposing);}
        public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>length;
        public override long Position{get=>length;set=>throw new NotSupportedException();}public override void Flush(){}
        public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
}

