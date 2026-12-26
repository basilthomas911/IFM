using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
public partial class OrderingTests
{
 [Fact]public async Task Yielded_future_obligation_remains_pending_and_byte_accounted_until_real_resume_completion()
 {
  var f=new Fixture();var p=PendingRegistryBudgetTests.Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),H,TimeProvider.System.GetUtcNow(),p,TimeProvider.System),_=>{});f.Registry.BindPendingBudget(owner);
  IReplayDeferredWork? work=null;long before=0,after=0;var driver=f.Driver((input,root,_)=>{if(input.Payload==1){var origin=MessageOrigins.Capture(new object(),f.Clock);work=f.Registry.RegisterDeferredWork(origin,"future-budget")!;before=f.Registry.CapturePendingQueueUsage()!.Bytes;var dependencies=new[]{"input:x#2"};((IReplayDeferredDependencyWork)work).YieldUntil(new("budget-defer",N+100,dependencies,true,origin.ReplayMessageId!.Value.ToString("N")));after=f.Registry.CapturePendingQueueUsage()!.Bytes;dependencies[0]="invalid-after-registration";Assert.True(after>before);}else{Assert.Equal(1,f.Registry.CapturePendingQueueUsage()!.Items);Assert.Equal(after,f.Registry.CapturePendingQueueUsage()!.Bytes);}return ValueTask.CompletedTask;});
  var waiter=Task.Run(async()=>{while(work is null||f.Ordering.Ledger.Pending().FirstOrDefault()?.State!="Admitted")await Task.Yield();using(work.EnterProcessingContext())work.ConfirmCompleted();});await driver.RunAsync(Inputs(f.Input(1),f.Input(2,N+100)),Start.AddTicks(2),default);await waiter;Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Items);Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Bytes);Assert.Equal(after,f.Registry.CapturePendingQueueUsage()!.HighWaterBytes);
 }
}
