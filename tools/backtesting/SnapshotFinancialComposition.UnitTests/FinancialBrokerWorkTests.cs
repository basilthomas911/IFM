using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
public sealed class FinancialBrokerWorkTests
{
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();public readonly AttemptSupervisor Owner;
  public readonly SnapshotFinancialClock Clock;public readonly SnapshotFinancialDeferredWorkOwner Work;
  public readonly SnapshotFinancialBrokerObservationContext Observations;public readonly IDisposable Frame;
  public Fixture(int maximum=4)
  {
   var p=new SupervisionProfile(new('a',64),"ControlledCallbackComponent",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
   Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);
   EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);SnapshotFinancialDeferredWorkOwner? work=null;
   Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Run,Generation,new(16,64),ct=>work!.JoinCurrentFrameAsync(ct),1000);
   Work=work=new(Clock,Owner,maximum);Observations=new(Clock,Work,"Owned",16);Frame=Clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());
  }
  public FrameworkBrokerObservation Fact(long n,FrameworkObservationKind kind)=>new(){Kind=kind,ObservationId=Guid.NewGuid(),AccountAlias="Owned",BrokerOrderId="Controlled",SourceEpoch=19,SourceSequence=n,OccurredAtUtc=Clock.GetUtcNow().UtcDateTime};
  public async ValueTask DisposeAsync(){Observations.Dispose();Work.Dispose();if(Clock.ReplayFrameId is not null)Frame.Dispose();await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();}
 }
 [Fact]public async Task Actual_callback_confirmations_release_only_the_original_order_and_covered_account_heads()
 {
  await using var f=new Fixture();var order=f.Fact(17,FrameworkObservationKind.Acknowledged);var account=f.Fact(18,FrameworkObservationKind.AccountSnapshot);
  // Controlled commit-port stimulus only, not a claim that a financial store committed.
  f.Observations.Prepare([order],3,1)!.ConfirmCommitted();f.Observations.Prepare([account],3,2)!.ConfirmCommitted();Assert.Equal(3,f.Work.Inspect().Unsettled);
  var pending=f.Work.JoinCurrentFrameAsync(default).AsTask();Assert.False(pending.IsCompleted);
  using(f.Observations.EnterOrder(order.ObservationId)){}f.Observations.ConfirmOrderPublished(order.ObservationId);Assert.Equal(2,f.Work.Inspect().Unsettled);
  using(f.Observations.EnterAccountSnapshot(3,1)){}f.Observations.ConfirmAccountSnapshotPublished(3,1);Assert.False(pending.IsCompleted);
  using(f.Observations.EnterAccountSnapshot(3,2)){}f.Observations.ConfirmAccountSnapshotPublished(3,2);await pending;Assert.Equal(0,f.Work.Inspect().Unsettled);
 }
 [Fact]public async Task Unconfirmed_callbacks_prevent_disposal_instead_of_faking_completion()
 {
  await using var f=new Fixture();var fact=f.Fact(1,FrameworkObservationKind.Execution);f.Observations.Prepare([fact],1,1)!.ConfirmCommitted();
  Assert.Throws<InvalidOperationException>(f.Observations.Dispose);Assert.Throws<InvalidOperationException>(f.Work.Dispose);Assert.Equal(2,f.Owner.Snapshot().UnjoinedEffects);
  using(f.Observations.EnterOrder(fact.ObservationId)){}f.Observations.ConfirmOrderPublished(fact.ObservationId);using(f.Observations.EnterAccountSnapshot(1,1)){}f.Observations.ConfirmAccountSnapshotPublished(1,1);await f.Work.JoinCurrentFrameAsync(default);
 }
 [Fact]public async Task A_precommit_rejection_releases_only_work_that_was_never_admitted_to_a_store()
 {
  await using var f=new Fixture();var commit=f.Observations.Prepare([f.Fact(1,FrameworkObservationKind.Acknowledged)],1,1)!;commit.ConfirmNotCommitted();
  Assert.Equal(0,f.Work.Inspect().Unsettled);Assert.False(f.Observations.HasPendingAccountSnapshots);Assert.Throws<InvalidOperationException>(commit.ConfirmCommitted);
 }
 [Fact]public async Task Bounded_partial_prepare_failure_rejects_its_first_work_before_any_commit()
 {
  await using var f=new Fixture(1);Assert.Throws<InvalidOperationException>(()=>f.Observations.Prepare([f.Fact(1,FrameworkObservationKind.Acknowledged)],1,1));Assert.Equal(0,f.Work.Inspect().Unsettled);Assert.Equal(0,f.Observations.Inspect().Observations);
 }
 [Fact]public async Task No_original_frame_can_never_prepare_broker_observations()
 {
  await using var f=new Fixture();f.Frame.Dispose();Assert.Throws<InvalidOperationException>(()=>f.Observations.Prepare([f.Fact(1,FrameworkObservationKind.Execution)],1,1));Assert.Equal(0,f.Work.Inspect().Unsettled);
 }
 [Fact]public async Task A_second_budget_instance_cannot_replace_the_original_owner_even_with_the_same_pinned_identity()
 {
  await using var f=new Fixture();using var clone=new AttemptSupervisor(f.Owner.Profile,f.Owner.Identity,_=>{});
  Assert.Throws<InvalidDataException>(()=>f.Work.RequireOriginalOwner(f.Clock,clone));Assert.Throws<InvalidDataException>(()=>f.Observations.RequireOriginalOwner(f.Clock,clone));
  f.Observations.RequireOriginalOwner(f.Clock,f.Owner);Assert.Equal(0,f.Work.Inspect().Unsettled);
 }
}
