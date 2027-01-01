using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentSessionTests
{
 static readonly DateOnly Day=new(2026,11,3);
 static BacktestingStartInput Input()=>new(Guid.NewGuid(),Day,Day,50_000,new('b',64),new('c',64));
 static BacktestingResidentPreparedBinding Binding(long revision=1)=>new(Guid.NewGuid(),revision,new("Unit-only prepared",new('b',64),new('c',64),Day,Day),["MorningBull"],128);
 static BacktestingResidentRunResult NoTrade()=>new(BacktestingResidentOutcome.NoTrade,"Unit-only result",JsonSerializer.SerializeToElement(new{noTradeReason="UnitData"}));
 sealed class Runner(Func<BacktestingResidentRunContext,CancellationToken,Task<BacktestingResidentRunResult>> operation):IBacktestingResidentRunner
 {public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext context,CancellationToken token)=>operation(context,token);}
 static TaskCompletionSource<T> Signal<T>()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 [Fact]public async Task Default_registration_requires_configuration_without_preparing_or_running()
 {
  await using var services=new ServiceCollection().AddBacktestingResidentSession().BuildServiceProvider();var s=services.GetRequiredService<BacktestingResidentSession>();Assert.Same(s,services.GetRequiredService<BacktestingResidentSession>());
  var status=s.Status();Assert.Equal("ConfigurationRequired",status.SessionState);Assert.False(status.CanStart);Assert.Empty(s.Inputs());Assert.Null(status.Worker);Assert.Null(status.WorkerDiscoveryError);Assert.Equal(503,Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input())).Status);
 }
 [Fact]public async Task Exact_day_and_source_identity_are_fenced()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var b=Binding();var calls=0;var runner=new Runner((_,_)=>{calls++;return Task.FromResult(NoTrade());});
  Assert.Throws<ArgumentException>(()=>s.Bind(b with{Choice=b.Choice with{LastDate=Day.AddDays(1)}},runner));s.Bind(b,runner);
  Assert.Equal(422,Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input() with{StartDate=Day.AddDays(1),EndDateInclusive=Day.AddDays(1)})).Status);Assert.Equal(422,Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input() with{SourceManifestSha256=new('d',64)})).Status);Assert.Equal(0,calls);
 }
 [Fact]public async Task Fresh_runs_and_idle_same_revision_profile_switch_keep_only_latest_result()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var contexts=new List<BacktestingResidentRunContext>();var runner=new Runner((c,_)=>{contexts.Add(c);return Task.FromResult(NoTrade());});var b=Binding(5);s.Bind(b,runner);
  var first=s.Start(Input());await s.Completion;Assert.Equal("Completed",s.Output(first.RunId).ExecutionOutcome);Assert.Equal(BacktestingResidentOutcome.NoTrade,s.Output(first.RunId).Result!.Outcome);Assert.Equal("NotRequested",s.Output(first.RunId).SaveState);
  var secondBinding=Binding(1);s.Bind(secondBinding,runner);var second=s.Start(Input());await s.Completion;Assert.NotEqual(first.RunId,second.RunId);Assert.True(second.Generation>first.Generation);Assert.Equal(b.PreparedSessionId,contexts[0].PreparedSessionId);Assert.Equal(secondBinding.PreparedSessionId,contexts[1].PreparedSessionId);Assert.Equal(404,Assert.Throws<BacktestingControlFailure>(()=>s.Output(first.RunId)).Status);s.Bind(Binding(1),runner);Assert.True(s.Status().CanStart);
 }
 [Fact]public async Task Duplicate_start_and_inflight_stop_retry_join_the_same_actual_runner()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var entered=Signal<bool>();var cancelSeen=Signal<bool>();var release=Signal<BacktestingResidentRunResult>();var calls=0;var runner=new Runner(async(_,t)=>{calls++;using var reg=t.Register(()=>cancelSeen.TrySetResult(true));entered.TrySetResult(true);return await release.Task;});s.Bind(Binding(),runner);
  var input=Input();var run=s.Start(input);await entered.Task;Assert.Equal(run.RunId,s.Start(input).RunId);Assert.Equal(1,calls);Assert.Equal(409,Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input())).Status);Assert.Equal(409,Assert.Throws<BacktestingControlFailure>(()=>s.Bind(Binding(),runner)).Status);
  var request=new BacktestingStopInput(run.RunId,run.Generation,run.Revision,Guid.NewGuid());var first=s.StopAsync(request);await cancelSeen.Task;var second=s.StopAsync(request);Assert.False(first.IsCompleted);Assert.False(second.IsCompleted);Assert.Equal(2,s.Run(run.RunId).Revision);Assert.False(s.Run(run.RunId).IsTerminal);await Assert.ThrowsAsync<BacktestingControlFailure>(()=>s.StopAsync(request with{ExpectedRevision=99}));
  release.SetResult(NoTrade());await Task.WhenAll(first,second);var output=s.Output(run.RunId);Assert.Equal("Cancelled",output.ExecutionOutcome);Assert.True(output.Result!.IsPartial);Assert.Equal(BacktestingResidentOutcome.NoTrade,output.Result.Outcome);
 }
 [Fact]public async Task Bounded_join_timeout_does_not_become_an_unbounded_disposal_or_false_join()
 {
  var s=new BacktestingResidentSession(TimeProvider.System);var entered=Signal<bool>();var release=Signal<BacktestingResidentRunResult>();s.Bind(Binding(),new Runner((_,_)=>{entered.SetResult(true);return release.Task;}));var run=s.Start(Input());await entered.Task;using var cancelled=new CancellationTokenSource();cancelled.Cancel();
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>s.StopAndJoinAsync(cancelled.Token));Assert.False(s.Run(run.RunId).IsTerminal);Assert.False(s.Status().CanStart);Assert.Contains("UNJOINED_RUNNER",Assert.Throws<InvalidOperationException>(()=>s.DisposeAsync()).Message);release.SetResult(NoTrade());await s.Completion;await s.StopAndJoinAsync();await s.DisposeAsync();Assert.Equal("Cancelled",s.Output(run.RunId).ExecutionOutcome);
 }
 [Fact]public async Task Unexpected_failure_is_failed_without_leaking_exception_payload()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);s.Bind(Binding(),new Runner((_,_)=>throw new InvalidOperationException("sensitive-payload")));var run=s.Start(Input());await s.Completion;var output=s.Output(run.RunId);Assert.Equal("Failed",output.ExecutionOutcome);Assert.Null(output.Result);Assert.DoesNotContain("sensitive-payload",output.Run.Detail);
 }
 [Fact]public async Task Oversized_result_preserves_the_specific_memory_limit_reason()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var huge=JsonSerializer.SerializeToElement(new{data=new string('x',BacktestingResidentSession.MaximumResultBytes)});s.Bind(Binding(),new Runner((_,_)=>Task.FromResult(new BacktestingResidentRunResult(BacktestingResidentOutcome.Completed,"unit",huge))));var run=s.Start(Input());await s.Completion;Assert.Equal("Failed",s.Output(run.RunId).ExecutionOutcome);Assert.Equal("BACKTEST.RESIDENT.RESULT_BYTE_LIMIT",s.Run(run.RunId).Detail);Assert.Null(s.Output(run.RunId).Result);
 }
 [Fact]public async Task Input_memory_bound_and_frozen_effective_settings_are_enforced()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var runner=new Runner((_,_)=>Task.FromResult(NoTrade()));Assert.Throws<ArgumentException>(()=>s.Bind(Binding() with{PreparedInputBytes=BacktestingResidentSession.MaximumPreparedInputBytes+1},runner));using(var json=JsonDocument.Parse("{\"selected\":true}")){var b=Binding();s.Bind(b with{Choice=b.Choice with{EffectiveSettings=json.RootElement}},runner);}Assert.True(s.Inputs()[0].EffectiveSettings!.Value.GetProperty("selected").GetBoolean());
 }
}
