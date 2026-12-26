using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
public sealed class OriginalOwnerTests
{
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();public readonly AttemptSupervisor Owner;public readonly SnapshotFinancialClock Clock;public readonly FinancialCausalWorkRegistry Work;public readonly SnapshotFinancialBrokerObservationContext Observations;
  public Fixture(){var p=new SupervisionProfile(new('a',64),"ControlledOriginalRegistryComponent",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);FinancialCausalWorkRegistry? work=null;Clock=MakeClock(ct=>work!.JoinCurrentFrameChildrenAsync(ct));Work=work=new(Clock,Owner,32,4,32);Observations=new(Clock,Work,"Owned",16);}
  public SnapshotFinancialClock MakeClock(Func<CancellationToken,ValueTask>? join=null){EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);return new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Run,Generation,new(16,64),join??(_=>ValueTask.CompletedTask),1000);}
  public async ValueTask DisposeAsync(){Observations.Dispose();await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();}
 }
 sealed class GenericTracker(TimeProvider clock):IReplayDeferredWorkTracker,IReplayClockBinding
 {public TimeProvider BusinessClock=>clock;public int Calls;public IReplayDeferredWork RegisterDeferredWork(MessageOrigin? origin,string owner){Calls++;throw new InvalidOperationException("Generic tracker cannot substitute");}}
 [Fact]public async Task Genuine_shared_registry_waits_for_actual_order_and_account_receipts(){await using var f=new Fixture();f.Observations.RequireOriginalOwner(f.Clock,f.Owner,f.Work);var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){var fact=new FrameworkBrokerObservation{Kind=FrameworkObservationKind.Acknowledged,ObservationId=Guid.NewGuid(),AccountAlias="Owned",BrokerOrderId="Controlled",SourceEpoch=19,SourceSequence=17,OccurredAtUtc=f.Clock.GetUtcNow().UtcDateTime};f.Observations.Prepare([fact],3,1)!.ConfirmCommitted();var join=f.Observations.JoinActualCurrentFrameAsync(f.Clock,f.Owner,default).AsTask();Assert.False(join.IsCompleted);using(f.Observations.EnterOrder(fact.ObservationId)){}f.Observations.ConfirmOrderPublished(fact.ObservationId);Assert.False(join.IsCompleted);using(f.Observations.EnterAccountSnapshot(3,1)){}f.Observations.ConfirmAccountSnapshotPublished(3,1);await join;Assert.Equal(0,f.Work.CaptureUsage().PendingReceipts);await f.Work.CompleteCurrentFrameAsync(default);}Assert.Equal(0,f.Work.CaptureUsage().CurrentPendingCausalWork);}
 [Fact]public async Task Another_clock_with_identical_identity_is_rejected(){await using var f=new Fixture();await using var other=f.MakeClock();Assert.Throws<InvalidOperationException>(()=>f.Observations.RequireOriginalOwner(other,f.Owner,f.Work));}
 [Fact]public async Task Another_supervisor_with_identical_budget_is_rejected(){await using var f=new Fixture();using var other=new AttemptSupervisor(f.Owner.Profile,f.Owner.Identity,_=>{});Assert.Throws<InvalidDataException>(()=>f.Observations.RequireOriginalOwner(f.Clock,other,f.Work));}
 [Fact]public async Task Generic_tracker_with_matching_clock_is_rejected_before_registration(){await using var f=new Fixture();var generic=new GenericTracker(f.Clock);using var observations=new SnapshotFinancialBrokerObservationContext(f.Clock,generic,"Owned");Assert.Throws<InvalidOperationException>(()=>observations.RequireOriginalOwner(f.Clock,f.Owner,generic));Assert.Equal(0,generic.Calls);}
 [Fact]public async Task Second_genuine_registry_with_same_clock_and_supervisor_is_rejected(){await using var f=new Fixture();var second=new FinancialCausalWorkRegistry(f.Clock,f.Owner,32,4,32);var error=Assert.Throws<InvalidDataException>(()=>f.Observations.RequireOriginalOwner(f.Clock,f.Owner,second));Assert.Equal("FINANCIAL.BROKER.ORIGINAL_CALLBACK_TRACKER_REPLACED",error.Message);f.Observations.RequireOriginalOwner(f.Clock,f.Owner,f.Work);}
}
