using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentIndependentAuditTests
{
    sealed class Owner(BacktestingResidentRunContext run):IBacktestingResidentFinancialScope,IBacktestingResidentAuditOwner
    {
        public Guid RunId=>run.RunId;public Guid SourceEpoch=>run.SourceEpoch;
        public readonly TaskCompletionSource Released=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool AuditFailed;
        public Task AuditCompletion=>Released.Task;
        public BacktestingResidentAuditStatus AuditStatus=>new(RunId,SourceEpoch,AuditFailed?"Failed":Released.Task.IsCompleted?"Complete":"Pending",Released.Task.IsCompleted?0:1,Released.Task.IsCompleted?7:0,Released.Task.IsCompleted?1:0,AuditFailed?1:0,0);
        public BacktestingResidentFinancialStatus FinancialStatus{get;private set;}=new(run.RunId,run.SourceEpoch,"Owned",true,false,false,false);
        public Task<BacktestingResidentRunResult> RunAsync(CancellationToken token)=>Task.FromResult(new BacktestingResidentRunResult(BacktestingResidentOutcome.NoTrade,"Fixture",JsonSerializer.SerializeToElement(new{fixture=true})));
        public Task CompleteAsync(CancellationToken token){FinancialStatus=FinancialStatus with{Phase="Joined",Flat=true,Drained=true,Joined=true};return Task.CompletedTask;}
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }
    sealed class Runner:IBacktestingResidentFinancialRunner
    {
        public Owner? Scope;
        public ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingResidentRunContext run,CancellationToken token)=>ValueTask.FromResult<IBacktestingResidentFinancialScope>(Scope=new(run));
        public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)=>throw new InvalidOperationException();
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task Financial_completion_does_not_wait_for_or_infer_audit_completion(bool auditFailed)
    {
        var day=new DateOnly(2026,11,4);var runner=new Runner();await using var session=new BacktestingResidentSession(TimeProvider.System);
        session.Bind(new(Guid.NewGuid(),1,new("Fixture",new('b',64),new('c',64),day,day),["MorningBull"],128),runner);
        var run=session.Start(new(Guid.NewGuid(),day,day,100000,new('b',64),new('c',64)));
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(3));var owner=runner.Scope!;
        Assert.False(owner.Released.Task.IsCompleted);Assert.Equal("Completed",session.Output(run.RunId).ExecutionOutcome);
        Assert.True(session.Status().FinancialStatus!.ReleaseQualified);Assert.Equal("Pending",session.Output(run.RunId).AuditStatus!.Phase);
        try{using var stop=new CancellationTokenSource(TimeSpan.FromMilliseconds(25));await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>session.StopAndJoinAsync(stop.Token));}
        finally{owner.AuditFailed=auditFailed;owner.Released.TrySetResult();}
        await session.StopAndJoinAsync();Assert.Equal(auditFailed?"Failed":"Complete",session.Output(run.RunId).AuditStatus!.Phase);
        Assert.Equal("Completed",session.Output(run.RunId).ExecutionOutcome);Assert.True(session.Status().FinancialStatus!.ReleaseQualified);
    }
}
