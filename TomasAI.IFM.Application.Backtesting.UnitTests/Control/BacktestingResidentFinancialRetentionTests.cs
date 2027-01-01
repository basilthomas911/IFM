using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingResidentFinancialRetentionTests
{
    static readonly DateOnly Day=new(2026,11,3);
    static BacktestingStartInput Input()=>new(Guid.NewGuid(),Day,Day,100000,new('b',64),new('c',64));
    static BacktestingResidentPreparedBinding Binding()=>new(Guid.NewGuid(),1,new("Pure financial ownership fixture",new('b',64),new('c',64),Day,Day),["MorningBull"],128);
    static BacktestingResidentRunResult Result()=>new(BacktestingResidentOutcome.NoTrade,"Pure ownership fixture",JsonSerializer.SerializeToElement(new{fixture=true}));
    static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    sealed class Store:IBacktestingResidentResultStore
    {
        public BacktestingResidentSaveSnapshot? Captured;
        public Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
        {Captured=snapshot;return Task.FromResult(new BacktestingResidentSavedArtifact(new('d',64),128,new('d',64)));}
    }
    sealed class Scope(BacktestingResidentRunContext run):IBacktestingResidentFinancialScope
    {
        public Guid RunId{get;}=run.RunId;
        public Guid SourceEpoch{get;}=run.SourceEpoch;
        public BacktestingResidentFinancialStatus FinancialStatus{get;set;}=new(run.RunId,run.SourceEpoch,"Open",true,false,false,false,EvidencePath:"pure-test-evidence");
        public readonly TaskCompletionSource RunEntered=Signal(),JoinEntered=Signal(),JoinRelease=Signal();
        public Func<CancellationToken,Task<BacktestingResidentRunResult>>? RunOperation;
        public bool Qualify=true,ThrowJoin;public Exception? JoinError;public int RunCalls,JoinCalls,DisposeCalls;public CancellationToken MaterialToken;
        public Task<BacktestingResidentRunResult> RunAsync(CancellationToken token)
        {RunCalls++;RunEntered.TrySetResult();return RunOperation?.Invoke(token)??Task.FromResult(Result());}
        public async Task CompleteAsync(CancellationToken token)
        {
            JoinCalls++;MaterialToken=token;JoinEntered.TrySetResult();
            if(ThrowJoin)throw new IOException("test-owner-still-open");
            if(JoinError is{} error)throw error;
            await JoinRelease.Task.WaitAsync(token);
            if(Qualify)FinancialStatus=FinancialStatus with{Phase="Joined",Flat=true,Drained=true,Joined=true,RetentionReason=null};
        }
        public ValueTask DisposeAsync(){Assert.True(FinancialStatus.ReleaseQualified);DisposeCalls++;return ValueTask.CompletedTask;}
    }
    sealed class Runner(Action<Scope>? configure=null,bool constructionFailure=false,Task? creationWait=null):IBacktestingResidentFinancialRunner
    {
        public Scope? Owned;public int CreateCalls;
        public async ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingResidentRunContext run,CancellationToken token)
        {
            CreateCalls++;Owned=new(run);configure?.Invoke(Owned);
            if(creationWait is not null)await creationWait;
            if(constructionFailure)throw new BacktestingResidentFinancialScopeCreationFailure("TEST.PARTIAL_CREATION",Owned);
            return Owned;
        }
        public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)=>throw new Exception("Financial scope must own Run.");
    }
    static async Task<Scope> Owned(Runner runner)
    {for(var i=0;i<1000 && runner.Owned is null;i++)await Task.Delay(1);return Assert.IsType<Scope>(runner.Owned);}

    [Fact]public async Task Original_source_timer_limit_survives_independent_join_failure_without_releasing_the_owner()
    {
        const string code="BACKTEST.RAM_SOURCE.TIMER_LIMIT";
        var runner=new Runner(s=>{s.RunOperation=_=>Task.FromException<BacktestingResidentRunResult>(new InvalidOperationException(code));s.JoinError=new InvalidOperationException(code);});
        await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(code,session.Run(run.RunId).Detail);Assert.Equal(code,session.Status().FinancialStatus!.RetentionReason);Assert.False(session.Status().CanStart);
        var scope=Assert.IsType<Scope>(runner.Owned);Assert.Equal(0,scope.DisposeCalls);scope.JoinError=null;scope.JoinRelease.SetResult();await session.JoinRetainedFinancialAsync(run.RunId);
    }

    [Fact]public async Task Stop_cancels_admission_but_waits_for_independent_material_join()
    {
        var runner=new Runner(s=>s.RunOperation=async token=>{await Task.Delay(Timeout.InfiniteTimeSpan,token);return Result();});
        await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());var scope=await Owned(runner);await scope.RunEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var request=new CancellationTokenSource();request.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>session.StopAsync(new(run.RunId,run.Generation,run.Revision,Guid.NewGuid()),request.Token));
        await scope.JoinEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(scope.MaterialToken.CanBeCanceled);Assert.False(session.Status().CanStart);Assert.False(session.Status().CanStop);Assert.False(session.Run(run.RunId).IsTerminal);Assert.Equal(0,scope.DisposeCalls);
        scope.JoinRelease.SetResult();await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Stopped",session.Run(run.RunId).Stage);Assert.Equal(1,scope.DisposeCalls);Assert.True(session.Status().FinancialStatus!.ReleaseQualified);
    }

    [Theory]
    [InlineData(false,true,true)]
    [InlineData(true,false,true)]
    [InlineData(true,true,false)]
    [InlineData(false,false,false)]
    public async Task Successful_completion_callback_without_actual_flat_drain_join_keeps_gate_closed(bool flat,bool drained,bool joined)
    {
        var runner=new Runner(s=>{s.Qualify=false;s.FinancialStatus=s.FinancialStatus with{Flat=flat,Drained=drained,Joined=joined};s.JoinRelease.SetResult();});var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));var scope=Assert.IsType<Scope>(runner.Owned);
        Assert.Equal("Failed",session.Run(run.RunId).Stage);Assert.Equal("BACKTEST.RESIDENT.FINANCIAL_RETAINED",session.Status().UnavailableReason);Assert.Equal(0,scope.DisposeCalls);
        Assert.Equal(409,Assert.Throws<BacktestingControlFailure>(()=>session.Start(Input())).Status);
        Assert.Throws<BacktestingControlFailure>(()=>session.AcquireConfigurationChange());
        await Assert.ThrowsAsync<BacktestingControlFailure>(()=>session.DiscardAsync(new(run.RunId,run.Generation,session.Run(run.RunId).Revision,Guid.NewGuid())));
        Assert.Throws<InvalidOperationException>(()=>session.DisposeAsync());
        scope.Qualify=true;var recovered=await session.JoinRetainedFinancialAsync(run.RunId);Assert.True(recovered.ReleaseQualified);Assert.Equal(1,scope.RunCalls);Assert.Equal(1,runner.CreateCalls);Assert.Equal(1,scope.DisposeCalls);await session.DisposeAsync();
    }

    [Fact]public async Task Failed_join_retains_exact_scope_and_retry_has_no_strategy_replay()
    {
        var runner=new Runner(s=>s.ThrowJoin=true);await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));var scope=Assert.IsType<Scope>(runner.Owned);
        Assert.Equal("Retained",session.Status().FinancialStatus!.Phase);Assert.Equal("pure-test-evidence",session.Output(run.RunId).FinancialStatus!.EvidencePath);Assert.Equal(0,scope.DisposeCalls);
        var retainedRevision=session.Run(run.RunId).Revision;
        scope.ThrowJoin=false;scope.JoinRelease.SetResult();var observed=await session.JoinRetainedFinancialAsync(run.RunId);
        Assert.True(observed.ReleaseQualified);Assert.True(session.Run(run.RunId).Revision>retainedRevision);Assert.Equal(2,scope.JoinCalls);Assert.Equal(1,scope.RunCalls);Assert.Equal(1,runner.CreateCalls);Assert.Equal(1,scope.DisposeCalls);
    }

    [Fact]public async Task Request_cancellation_during_retained_join_never_cancels_material_owner()
    {
        var runner=new Runner(s=>s.ThrowJoin=true);await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));var scope=Assert.IsType<Scope>(runner.Owned);scope.ThrowJoin=false;
        using var request=new CancellationTokenSource();request.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>session.JoinRetainedFinancialAsync(run.RunId,request.Token));
        Assert.False(session.Status().CanStart);scope.JoinRelease.SetResult();await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(scope.MaterialToken.CanBeCanceled);Assert.Equal(1,scope.DisposeCalls);Assert.Equal(1,scope.RunCalls);
    }

    [Fact]public async Task Partial_creation_failure_carries_allocated_owner_into_recovery_without_running_strategy()
    {
        var runner=new Runner(s=>s.ThrowJoin=true,constructionFailure:true);await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));var scope=Assert.IsType<Scope>(runner.Owned);
        Assert.Equal("Failed",session.Run(run.RunId).Stage);Assert.Equal(0,scope.RunCalls);Assert.Equal(0,scope.DisposeCalls);Assert.False(session.Status().CanStart);
        scope.ThrowJoin=false;scope.JoinRelease.SetResult();Assert.True((await session.JoinRetainedFinancialAsync(run.RunId)).ReleaseQualified);Assert.Equal(0,scope.RunCalls);Assert.Equal(1,runner.CreateCalls);
    }

    [Fact]public async Task Stop_during_scope_creation_joins_allocated_owner_without_starting_strategy()
    {
        var release=Signal();var runner=new Runner(s=>s.JoinRelease.SetResult(),creationWait:release.Task);
        await using var session=new BacktestingResidentSession(TimeProvider.System);session.Bind(Binding(),runner);
        var run=session.Start(Input());var scope=await Owned(runner);
        using var request=new CancellationTokenSource();request.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>session.StopAsync(new(run.RunId,run.Generation,run.Revision,Guid.NewGuid()),request.Token));
        Assert.False(session.Status().CanStart);Assert.Equal(0,scope.DisposeCalls);
        release.SetResult();await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0,scope.RunCalls);Assert.Equal(1,scope.JoinCalls);Assert.Equal(1,scope.DisposeCalls);Assert.False(scope.MaterialToken.CanBeCanceled);Assert.Equal("Stopped",session.Run(run.RunId).Stage);
    }

    [Fact]public async Task Saving_retained_evidence_does_not_release_owner_or_rewrite_saved_history_after_recovery()
    {
        var store=new Store();var runner=new Runner(s=>s.ThrowJoin=true);await using var session=new BacktestingResidentSession(TimeProvider.System,[store]);session.Bind(Binding(),runner);
        var run=session.Start(Input());await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));var scope=Assert.IsType<Scope>(runner.Owned);
        await session.SaveAsync(new(run.RunId,run.Generation,session.Run(run.RunId).Revision,Guid.NewGuid()));
        Assert.Equal("Retained",store.Captured!.FinancialStatus!.Phase);Assert.Equal("pure-test-evidence",store.Captured.FinancialStatus.EvidencePath);Assert.False(session.Status().CanStart);Assert.Equal(0,scope.DisposeCalls);
        scope.ThrowJoin=false;scope.JoinRelease.SetResult();await session.JoinRetainedFinancialAsync(run.RunId);
        Assert.Equal("Retained",store.Captured.FinancialStatus.Phase);Assert.True(session.Output(run.RunId).FinancialStatus!.ReleaseQualified);Assert.Equal("Failed",session.Output(run.RunId).ExecutionOutcome);Assert.True(session.Status().CanStart);Assert.Equal(1,scope.RunCalls);
    }
}
