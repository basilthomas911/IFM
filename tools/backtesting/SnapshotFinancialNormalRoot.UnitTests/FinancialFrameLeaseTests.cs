using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialFrameLeaseTests
{
 sealed class ControlledDatabaseLease:IDisposable{public int Disposals;public void Dispose()=>Disposals++;}
 [Fact]public async Task Durable_join_retains_same_original_lease_for_native_ack_then_final_release()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var db=new ControlledDatabaseLease();var held=new HashSet<Guid>{root.FrameId};var lease=new FinancialRootFrameLease(root.FrameId,db,f.Work,f.Observations,f.Clock,f.Owner,held);await lease.JoinBeforeNativeAcknowledgementAsync(default);Assert.False(lease.JoinedAndReleased);Assert.Equal(0,db.Disposals);Assert.Contains(root.FrameId,held);
   using(f.Clock.EnterReplayFrame(f.Run,f.Generation,Guid.NewGuid()))await Assert.ThrowsAsync<InvalidOperationException>(()=>lease.JoinBeforeNativeAcknowledgementAsync(default).AsTask());Assert.Contains(root.FrameId,held);await lease.DrainAndReleaseAsync(default);Assert.True(lease.JoinedAndReleased);Assert.Equal(1,db.Disposals);Assert.Empty(held);await Assert.ThrowsAsync<InvalidOperationException>(()=>lease.JoinBeforeNativeAcknowledgementAsync(default).AsTask());await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 internal sealed class Fixture:IAsyncDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();public readonly AttemptSupervisor Owner;public readonly SnapshotFinancialClock Clock;public readonly FinancialCausalWorkRegistry Work;public readonly SnapshotFinancialDeferredWorkOwner Broker;public readonly SnapshotFinancialBrokerObservationContext Observations;
  public Fixture(){var p=new SupervisionProfile(new('a',64),"ControlledFrameOnly",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);EsDailyNumber N(string s,string u)=>new(EsDailyNumericType.Int64,u,"Controlled",s);FinancialCausalWorkRegistry? work=null;Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Run,Generation,new(16,64),ct=>work!.JoinCurrentFrameChildrenAsync(ct),1001);Work=work=new(Clock,Owner,16,4,32);Work.RequireFrames();Broker=new(Clock,Owner,Owner.Profile.InFlight);Observations=new(Clock,Broker,"ControlledAccount");}
  public async ValueTask DisposeAsync(){Observations.Dispose();Broker.Dispose();await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();}
 }
 [Fact]public async Task Actual_callback_and_message_descendants_hold_database_frame_lease_until_joined()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var db=new ControlledDatabaseLease();var held=new HashSet<Guid>{root.FrameId};var lease=new FinancialRootFrameLease(root.FrameId,db,f.Work,f.Observations,f.Clock,f.Owner,held);
   var origin=MessageOrigins.Capture(new object(),f.Clock);var broker=f.Broker.RegisterDeferredWork(origin,"ControlledObservedCallback");broker.ConfirmAdmitted();var message=f.Work.RegisterDeferredWork(origin,"ControlledActualMessage")!;message.ConfirmAdmitted();
   var join=lease.DrainAndReleaseAsync(default).AsTask();Assert.False(join.IsCompleted);Assert.Equal(0,db.Disposals);broker.ConfirmCompleted();Assert.Equal(0,db.Disposals);message.ConfirmCompleted();await join;Assert.True(lease.JoinedAndReleased);Assert.Equal(1,db.Disposals);Assert.Empty(held);Assert.Equal(root.FrameId,f.Work.RequireCurrentRootFrame(f.Clock,f.Owner));await lease.DisposeAsync();Assert.Equal(1,db.Disposals);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Canceled_drain_retains_original_frame_and_can_only_release_after_real_settlement()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var db=new ControlledDatabaseLease();var held=new HashSet<Guid>{root.FrameId};var lease=new FinancialRootFrameLease(root.FrameId,db,f.Work,f.Observations,f.Clock,f.Owner,held);var work=f.Work.RegisterDeferredWork(MessageOrigins.Capture(new object(),f.Clock),"ControlledPendingMessage")!;work.ConfirmAdmitted();using var stop=new CancellationTokenSource();var join=lease.DrainAndReleaseAsync(stop.Token).AsTask();stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>join);Assert.False(lease.JoinedAndReleased);Assert.Equal(0,db.Disposals);Assert.Contains(root.FrameId,held);work.ConfirmCompleted();await lease.DisposeAsync();Assert.Equal(1,db.Disposals);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Clock_frame_alone_cannot_release_a_real_coordinator_frame_lease()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var db=new ControlledDatabaseLease();var held=new HashSet<Guid>{root.FrameId};var lease=new FinancialRootFrameLease(root.FrameId,db,f.Work,f.Observations,f.Clock,f.Owner,held);using(f.Clock.EnterReplayFrame(f.Run,f.Generation,Guid.NewGuid()))await Assert.ThrowsAsync<InvalidOperationException>(()=>lease.DrainAndReleaseAsync(default).AsTask());Assert.Equal(0,db.Disposals);await lease.DisposeAsync();await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
}
