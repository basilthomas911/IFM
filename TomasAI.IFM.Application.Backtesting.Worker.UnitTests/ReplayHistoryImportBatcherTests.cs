using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayHistoryImportBatcherTests
{
    [Fact]
    public async Task Bounds_imports_and_requires_each_complete_handoff_group_before_the_next_group()
    {
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=0;var verified=new List<int[]>();
        var run=ReplayHistoryImportBatcher.ExecuteAsync(Enumerable.Range(0,17),async (item,_)=>
        {
            if(Interlocked.Increment(ref started)==8)entered.SetResult();
            if(item<8)await release.Task;
        },(batch,_)=>{verified.Add(batch);Assert.Equal(batch[^1]+1,started);return Task.CompletedTask;},default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(8,started);Assert.Empty(verified);release.SetResult();await run;
        Assert.Equal(new[]{8,8,1},verified.Select(x=>x.Length));Assert.Equal(17,started);
    }

    [Fact]
    public async Task Joins_the_whole_group_even_when_an_import_fails_synchronously()
    {
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var joined=false;var verified=false;var started=0;
        async Task Pending(){await release.Task;joined=true;}
        var run=ReplayHistoryImportBatcher.ExecuteAsync(Enumerable.Range(0,16),(item,_)=>
        {started++;return item==1 ? throw new IOException("controlled import failure") : item==0 ? Pending() : Task.CompletedTask;},
        (_,_)=>{verified=true;return Task.CompletedTask;},default);
        Assert.False(run.IsCompleted);Assert.Equal(8,started);release.SetResult();
        await Assert.ThrowsAsync<IOException>(()=>run);Assert.True(joined);Assert.False(verified);Assert.Equal(8,started);
    }

    [Fact]
    public async Task Handoff_failure_prevents_later_imports_and_readiness()
    {
        var started=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayHistoryImportBatcher.ExecuteAsync(Enumerable.Range(0,16),
            (_,_)=>{started++;return Task.CompletedTask;},(_,_)=>throw new InvalidDataException(),default));
        Assert.Equal(8,started);
    }
}
