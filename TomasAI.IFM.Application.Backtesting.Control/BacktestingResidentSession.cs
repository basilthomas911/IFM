namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>One already prepared selection and one fresh cancellable in-memory run.
/// No gateway, worker, preparer, filesystem, database or messaging dependency.</summary>
public sealed partial class BacktestingResidentSession(TimeProvider clock,IEnumerable<IBacktestingResidentResultStore>? resultStores=null):IAsyncDisposable
{
    public const long MaximumPreparedInputBytes=64L*1024*1024;
    public const int MaximumResultBytes=16*1024*1024;
    readonly object gate=new();BacktestingResidentPreparedBinding? binding;IBacktestingResidentRunner? runner;string? runnerUnavailableReason;BacktestingResidentResultBuffer? resultBuffer;
    BacktestingRunReceipt? current;BacktestingResidentRunContext? context;BacktestingResidentRunResult? result;
    CancellationTokenSource? cancellation;Task? running;Task? cancellationCallbacks;BacktestingStopInput? stopRequest;long generation;bool closed;bool maintenance;
    static readonly HashSet<string> AllowedStrategies=["MorningBull","MorningBear","AfternoonBullFade","AfternoonBearExtension"];
    bool StrategyBusy=>running is{IsCompleted:false}||cancellationCallbacks is{IsCompleted:false};
    bool Busy=>StrategyBusy||financialScope is not null||financialJoinTask is{IsCompleted:false};
    internal Task Completion{get{lock(gate)return Task.WhenAll(running??Task.CompletedTask,cancellationCallbacks??Task.CompletedTask,saving??Task.CompletedTask,exporting??Task.CompletedTask,financialJoinTask??Task.CompletedTask);}}

    internal bool HasRunner{get{lock(gate)return runner is not null;}}

    public void Bind(BacktestingResidentPreparedBinding prepared,IBacktestingResidentRunner preparedRunner)
    {
        ArgumentNullException.ThrowIfNull(prepared);ArgumentNullException.ThrowIfNull(preparedRunner);
        if(prepared.PreparedSessionId==Guid.Empty||prepared.ConfigurationRevision<=0||prepared.PreparedInputBytes is<1 or>MaximumPreparedInputBytes
            ||prepared.MaximumResultBytes is <1 or >MaximumResultBytes||prepared.Choice.FirstDate!=prepared.Choice.LastDate||prepared.Strategies.IsDefaultOrEmpty||prepared.Strategies.Length>4||prepared.Strategies.Distinct(StringComparer.Ordinal).Count()!=prepared.Strategies.Length
            ||prepared.Strategies.Any(s=>!AllowedStrategies.Contains(s))||string.IsNullOrWhiteSpace(prepared.Choice.Name)||prepared.Choice.Name.Length>256)
            throw new ArgumentException("A bounded, already prepared explicit selection is required.",nameof(prepared));
        _=BacktestingInputFingerprint.Compute(new(Guid.NewGuid(),prepared.Choice.FirstDate,prepared.Choice.LastDate,1,
            prepared.Choice.SourceManifestSha256,prepared.Choice.StrategyPresetSha256));
        var frozen=prepared with{Choice=prepared.Choice with{EffectiveSettings=prepared.Choice.EffectiveSettings?.Clone()}};
        lock(gate)
        {
            RequireOpen();if(Busy||maintenance)throw Failure(409,"BACKTEST.RESIDENT.RUN_ACTIVE");
            if(Saving||Exporting||ResolutionRequired)throw Failure(409,"BACKTEST.RESIDENT.RESULT_RESOLUTION_REQUIRED");binding=frozen;runner=preparedRunner;runnerUnavailableReason=null;
        }
    }
    public BacktestingResidentStatus Status()
    {
        lock(gate)
        {
            RefreshFinancialView();
            var busy=Busy;var auditBusy=auditOwners.Values.Count(o=>!o.AuditCompletion.IsCompletedSuccessfully)>=2;var reason=closed?"BACKTEST.RESIDENT.CLOSED":financialRetentionReason is not null?"BACKTEST.RESIDENT.FINANCIAL_RETAINED":maintenance?"BACKTEST.RESIDENT.CONFIGURATION_CHANGING":auditBusy?"BACKTEST.RESIDENT.AUDIT_CAPACITY_BUSY":Saving?"BACKTEST.RESIDENT.SAVING_RESULT":Exporting?"BACKTEST.RESIDENT.EXPORTING_RESULT":ResolutionRequired?saveState=="SaveFailed"?"BACKTEST.RESIDENT.SAVE_FAILED_RETRY_OR_DISCARD":"BACKTEST.RESIDENT.RESULT_SAVE_OR_DISCARD_REQUIRED":binding is null?"BACKTEST.RESIDENT.CONFIGURATION_REQUIRED":runner is null?runnerUnavailableReason??"BACKTEST.RESIDENT.RUNNER_NOT_BOUND":null;
            return new("Backtesting",true,!closed&&!maintenance&&!auditBusy&&!Saving&&!Exporting&&!ResolutionRequired&&binding is not null&&runner is not null&&!busy,StrategyBusy&&!admissionComplete&&current?.Stage!="Stopping",reason,current,busy?current:null,
                null,null,binding?.PreparedSessionId,binding?.ConfigurationRevision,
                closed?"Closed":financialRetentionReason is not null?"FinancialRetained":maintenance?"Configuring":Saving?"Saving":Exporting?"Exporting":ResolutionRequired?saveState=="SaveFailed"?"SaveFailed":"SaveRequired":binding is null?"ConfigurationRequired":busy?current?.Stage??"Running":runner is null?"DataReady":"Ready","ResidentInMemory",saveState){ExportState=exportState,ExportError=exportError,ExportArtifact=exportArtifact,FinancialStatus=financialStatus,AuditStatus=CurrentAuditStatus()};
        }
    }
    public IReadOnlyList<BacktestingInputChoice> Inputs(){lock(gate)return binding is null?[]:[binding.Choice];}
    public BacktestingRunReceipt Start(BacktestingStartInput input)
    {
        var fingerprint=BacktestingInputFingerprint.Compute(input);
        lock(gate)
        {
            RequireOpen();
            if(maintenance)throw Failure(409,"BACKTEST.RESIDENT.CONFIGURATION_CHANGING");
            if(current?.OperationId==input.OperationId)
            {if(current.RequestSha256!=fingerprint)throw Failure(409,"BACKTEST.START.OPERATION_CONFLICT");return current;}
            RequireAuditCapacity();
            if(financialScope is not null||financialJoinTask is{IsCompleted:false})throw Failure(409,"BACKTEST.RESIDENT.FINANCIAL_RETAINED");
            if(Saving||Exporting||ResolutionRequired)throw Failure(409,"BACKTEST.RESIDENT.RESULT_RESOLUTION_REQUIRED");
            if(binding is null)throw Failure(503,"BACKTEST.RESIDENT.CONFIGURATION_REQUIRED");
            if(runner is null)throw Failure(503,runnerUnavailableReason??"BACKTEST.RESIDENT.RUNNER_NOT_BOUND");
            if(Busy)throw Failure(409,"BACKTEST.RESIDENT.RUN_ACTIVE");
            var choice=binding.Choice;
            if(input.StartDate!=input.EndDateInclusive||input.StartDate<choice.FirstDate||input.StartDate>choice.LastDate
                ||input.SourceManifestSha256!=choice.SourceManifestSha256||input.StrategyPresetSha256!=choice.StrategyPresetSha256)
                throw Failure(422,"BACKTEST.RESIDENT.SELECTION_MISMATCH");
            BeginRunMeasurements(runner is IBacktestingResidentFinancialRunner);cancellation?.Dispose();cancellation=new();cancellationCallbacks=null;stopRequest=null;result=null;admissionComplete=false;financialStatus=null;financialView=null;financialViewError=null;financialRetentionReason=null;financialJoinTask=null;
            context=new(Guid.NewGuid(),++generation,binding.PreparedSessionId,binding.ConfigurationRevision,binding.Strategies,input){MaximumResultBytes=binding.MaximumResultBytes};
            var ownedRunId=context.RunId;
            resultBuffer=new(context,()=>{lock(gate){if(current?.RunId==ownedRunId&&!current.IsTerminal){FirstDecisionPublished();current=current with{Revision=current.Revision+1,UpdatedAtUtc=clock.GetUtcNow()};}}});
            context=context with{Results=resultBuffer};
            var now=clock.GetUtcNow();current=new(context.RunId,context.Generation,1,input.OperationId,"Running",fingerprint,"","",
                "Running the explicitly installed prepared session.",now,now,false);
            var accepted=current;var activeContext=context;var activeRunner=runner;var token=cancellation.Token;
            running=Task.Run(()=>ExecuteAsync(activeContext,activeRunner,token));return accepted;
        }
    }
    public IDisposable AcquireConfigurationChange()
    {
        lock(gate){RequireOpen();if(Busy||maintenance)throw Failure(409,"BACKTEST.RESIDENT.RUN_ACTIVE");if(Saving||Exporting||ResolutionRequired)throw Failure(409,"BACKTEST.RESIDENT.RESULT_RESOLUTION_REQUIRED");maintenance=true;return new ConfigurationChange(this);}
    }
    sealed class ConfigurationChange(BacktestingResidentSession owner):IDisposable
    {BacktestingResidentSession? current=owner;public void Dispose(){var s=Interlocked.Exchange(ref current,null);if(s is not null)lock(s.gate)s.maintenance=false;}}
    BacktestingRunReceipt RequireRun(Guid id)=>current is{} run&&run.RunId==id?run:throw Failure(404,"BACKTEST.RUN.NOT_FOUND");
    void RequireOpen(){if(closed)throw Failure(503,"BACKTEST.RESIDENT.CLOSED");}
    static BacktestingControlFailure Failure(int code,string detail)=>new(code,detail);
}


