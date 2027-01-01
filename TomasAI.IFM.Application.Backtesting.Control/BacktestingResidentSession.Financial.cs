namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed partial class BacktestingResidentSession
{
    IBacktestingResidentFinancialScope? financialScope;
    BacktestingResidentFinancialStatus? financialStatus;
    BacktestingResidentFinancialView? financialView;
    string? financialViewError;
    Task<BacktestingResidentFinancialStatus>? financialJoinTask;
    string? financialRetentionReason;
    bool admissionComplete;

    // Query-only refresh from the exact owner's cached immutable publication.
    // A later fill can advance presentation without producing another strategy row.
    void RefreshFinancialView()
    {
        try
        {
        if(financialScope?.FinancialView is not{} observed)return;
        if(context is null||observed.RunId!=context.RunId||observed.SourceEpoch!=context.SourceEpoch)
            throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_VIEW_SCOPE_MISMATCH");
        if(observed.Receipts.IsDefault||observed.Receipts.Length>3072)
            throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_VIEW_INVALID");
        if(financialView is not null&&observed.PublicationSequence<=financialView.PublicationSequence)return;
        financialView=observed;financialViewError=null;FinancialObservationUpdated();
        }
        catch(Exception error)
        {
            // Presentation failure cannot prevent financial completion/disposal or
            // change a completed trade into a failed financial lifecycle.
            var reason="BACKTEST.RESIDENT.FINANCIAL_VIEW_UNAVAILABLE:"+error.GetType().Name;
            if(financialViewError==reason)return;
            financialView=null;financialViewError=reason;FinancialObservationUpdated();
            AppendStatus("FinancialRead","Current financial presentation is unavailable; financial ownership and completion remain independent. "+reason);
        }
    }

    void RetainFinancialScope(BacktestingResidentRunContext active, IBacktestingResidentFinancialScope scope)
    {
        lock(gate)
        {
            if(financialScope is not null && !ReferenceEquals(financialScope,scope))
                throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_OWNER_CONFLICT");
            financialScope=scope;
            financialStatus=new(active.RunId,active.SourceEpoch,"Owned",false,false,false,false);
        }
        RequireFinancialIdentity(active,scope);
        var observed=scope.FinancialStatus;
        if(observed.RunId!=active.RunId || observed.SourceEpoch!=active.SourceEpoch)
            throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_OWNER_MISMATCH");
        lock(gate){financialStatus=observed;FinancialObservationUpdated();}
    }

    static void RequireFinancialIdentity(BacktestingResidentRunContext active, IBacktestingResidentFinancialScope scope)
    {
        if(scope.RunId!=active.RunId || scope.SourceEpoch!=active.SourceEpoch)
            throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_OWNER_MISMATCH");
    }

    async Task<string?> JoinFinancialScopeAsync(BacktestingResidentRunContext active)
    {
        IBacktestingResidentFinancialScope? scope;
        lock(gate)
        {
            scope=financialScope;
            if(scope is null)return null;
            if(current is {IsTerminal:false})
                current=current with{Revision=current.Revision+1,Stage="JoiningFinancial",Detail="Strategy admission finished; waiting for the actual financial owner to become flat, drain and join.",UpdatedAtUtc=clock.GetUtcNow()};
        }
        try
        {
            RequireFinancialIdentity(active,scope);
            var before=scope.FinancialStatus;
            if(before.RunId!=active.RunId || before.SourceEpoch!=active.SourceEpoch)
                throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_OWNER_MISMATCH");
            lock(gate){financialStatus=before with{Phase="JoiningFinancial"};if(current is{IsTerminal:true})FinancialObservationUpdated();}
            // Neither UI Stop nor a disconnected request owns this material lifetime.
            await scope.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
            var observed=scope.FinancialStatus;
            if(observed.RunId!=active.RunId || observed.SourceEpoch!=active.SourceEpoch || !observed.ReleaseQualified)
                throw new InvalidOperationException("BACKTEST.RESIDENT.FINANCIAL_JOIN_NOT_QUALIFIED");
            lock(gate)RefreshFinancialView(); // Preserve final facts before releasing the owning services.
            await scope.DisposeAsync().ConfigureAwait(false);
            if(scope is IBacktestingResidentAuditOwner audit)OwnAudit(audit,active);
            lock(gate)
            {
                financialStatus=observed;financialScope=null;financialRetentionReason=null;
                FinancialObservationUpdated();
                AppendStatus("Financial","Actual financial owner is flat, drained and joined; its scope was released.");
            }
            return null;
        }
        catch(Exception error)
        {
            var reason=error is InvalidOperationException && error.Message is "BACKTEST.RESIDENT.FINANCIAL_OWNER_MISMATCH" or "BACKTEST.RESIDENT.FINANCIAL_JOIN_NOT_QUALIFIED" or "BACKTEST.RAM_SOURCE.TIMER_LIMIT"
                ?error.Message:"BACKTEST.RESIDENT.FINANCIAL_JOIN_FAILED:"+error.GetType().Name;
            BacktestingResidentFinancialStatus observed;
            try{observed=scope.FinancialStatus;}
            catch{observed=new(active.RunId,active.SourceEpoch,"Unknown",false,false,false,false);}
            lock(gate)
            {
                financialRetentionReason=reason;
                financialStatus=observed with{Phase="Retained",RetentionReason=reason};
                FinancialObservationUpdated();
                AppendStatus("Financial","Financial owner and evidence retained; new Run and discard remain blocked until actual recovery joins this owner.");
            }
            return reason;
        }
    }

    void FinancialObservationUpdated()
    {if(current is not null)current=current with{Revision=current.Revision+1,UpdatedAtUtc=clock.GetUtcNow()};}

    /// <summary>Retries only the retained owner's financial join. No strategy or source event is replayed.
    /// Request cancellation cancels the wait, never the material completion operation.</summary>
    public async Task<BacktestingResidentFinancialStatus> JoinRetainedFinancialAsync(Guid runId,CancellationToken token=default)
    {
        Task<BacktestingResidentFinancialStatus> joined;
        lock(gate)
        {
            _=RequireRun(runId);
            if(StrategyBusy)throw Failure(409,"BACKTEST.RESIDENT.RUN_ACTIVE");
            if(financialScope is null)
                return financialStatus??throw Failure(404,"BACKTEST.RESIDENT.FINANCIAL_OWNER_NOT_FOUND");
            if(financialJoinTask is not{IsCompleted:false})
            {
                var active=context!;
                financialJoinTask=Task.Run(async()=>
                {
                    _=await JoinFinancialScopeAsync(active).ConfigureAwait(false);
                    lock(gate)return financialStatus!;
                });
            }
            joined=financialJoinTask;
        }
        return await joined.WaitAsync(token).ConfigureAwait(false);
    }
}
