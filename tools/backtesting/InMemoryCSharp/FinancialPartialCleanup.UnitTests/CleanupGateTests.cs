using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;

public sealed class CleanupGateTests
{
    sealed class Fixture
    {
        public readonly FinancialOwnedSubject Subject=new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"original-source","101","701","SyntheticControlled.CleanupComponent","ES20261218");
        public readonly Guid Operation=Guid.NewGuid();public readonly string Request=new('a',64);public readonly AttemptBudgetIdentity Budget;
        public int Calls;
        public Fixture()=>Budget=new(Operation,Request,DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch.AddSeconds(120),new('b',64),Subject.RunId,Subject.ControlGeneration);
        public Task<bool> Try(Task? preparation,bool business=false,bool admissionClosed=true,FinancialOwnedSubject? expected=null,AttemptBudgetIdentity? budget=null,Guid? controlRun=null,long controlGeneration=1)
            =>FinancialUnadmittedCleanupGate.TryRunAsync(Subject,expected??Subject,budget??Budget,Operation,Request,controlRun??Subject.RunId,controlGeneration,()=>business,()=>admissionClosed,preparation,()=>{Calls++;return Task.CompletedTask;});
    }
    [Fact]public async Task Completed_original_preparation_allows_cleanup_without_changing_failed_budget_identity()
    {var f=new Fixture();var failure=Task.FromException(new InvalidOperationException("original-startup-failure"));Assert.True(await f.Try(failure));Assert.Equal(1,f.Calls);Assert.True(failure.IsFaulted);Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(120),f.Budget.HardDeadlineUtc);}
    [Fact]public async Task Active_or_absent_preparation_is_never_awaited_or_cleaned()
    {var f=new Fixture();var active=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Assert.False(await f.Try(active.Task).WaitAsync(TimeSpan.FromSeconds(1)));Assert.False(await f.Try(null));Assert.Equal(0,f.Calls);Assert.False(active.Task.IsCompleted);}
    [Fact]public async Task Gate_called_inside_original_preparation_does_not_self_join()
    {
        var f=new Fixture();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Task<bool>? original=null;
        original=Task.Run(async()=>{await release.Task;return await f.Try(original);});release.SetResult();
        Assert.False(await original.WaitAsync(TimeSpan.FromSeconds(1)));Assert.Equal(0,f.Calls);
        Assert.True(await f.Try(original));Assert.Equal(1,f.Calls);
    }
    [Theory][InlineData(true,true)][InlineData(false,false)]
    public async Task Business_admission_or_unclosed_admission_blocks_cleanup(bool business,bool closed)
    {var f=new Fixture();Assert.False(await f.Try(Task.CompletedTask,business,closed));Assert.Equal(0,f.Calls);}
    [Theory][InlineData("subject")][InlineData("budgetRun")][InlineData("budgetGeneration")][InlineData("operation")][InlineData("request")][InlineData("controlRun")][InlineData("controlGeneration")]
    public async Task Every_original_identity_binding_is_required(string mutation)
    {
        var f=new Fixture();var expected=f.Subject;var budget=f.Budget;var control=f.Subject.RunId;long generation=1;
        switch(mutation){case "subject":expected=expected with{AccountId="foreign-account"};break;case "budgetRun":budget=budget with{RunId=Guid.NewGuid()};break;case "budgetGeneration":budget=budget with{Generation=2};break;case "operation":budget=budget with{StartOperationId=Guid.NewGuid()};break;case "request":budget=budget with{SubmittedRequestSha256=new string('c',64)};break;case "controlRun":control=Guid.NewGuid();break;case "controlGeneration":generation=2;break;}
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Try(Task.CompletedTask,expected:expected,budget:budget,controlRun:control,controlGeneration:generation));Assert.Equal(0,f.Calls);
    }
    [Fact]public async Task Cleanup_error_remains_failure_instead_of_a_successful_join()
    {
        var f=new Fixture();var original=new InvalidOperationException("actual-cleanup-failed");
        var observed=await Assert.ThrowsAsync<InvalidOperationException>(()=>FinancialUnadmittedCleanupGate.TryRunAsync(f.Subject,f.Subject,f.Budget,f.Operation,f.Request,f.Subject.RunId,1,()=>false,()=>true,Task.CompletedTask,()=>Task.FromException(original)));
        Assert.Same(original,observed);
    }
}
