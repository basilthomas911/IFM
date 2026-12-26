using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
public sealed class FinancialCausalityTests
{
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();public readonly AttemptSupervisor Owner;
  public readonly SnapshotFinancialClock Clock;public readonly FinancialCausalWorkRegistry Work;
  public Fixture(int maximum=16)
  {
   var p=new SupervisionProfile(new('a',64),"ControlledFinancialCausality",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
   Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);
   EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);FinancialCausalWorkRegistry? work=null;
   Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Run,Generation,new(16,64),ct=>work!.JoinCurrentFrameChildrenAsync(ct),1001);
   Work=work=new(Clock,Owner,maximum,4,32);Work.RequireFrames();
  }
  public MessageOrigin Origin()=>MessageOrigins.Capture(new object(),Clock);
  public async ValueTask DisposeAsync(){await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();}
 }
 [Fact]public async Task Original_financial_clock_and_control_generation_remain_distinct_and_exact()
 {
  await using var f=new Fixture();Assert.Same(f.Clock,((IReplayClockBinding)f.Work).BusinessClock);f.Work.RequireOriginalOwner(f.Clock,f.Owner);
  using var clone=new AttemptSupervisor(f.Owner.Profile,f.Owner.Identity,_=>{});Assert.Throws<InvalidDataException>(()=>f.Work.RequireOriginalOwner(f.Clock,clone));
  var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){var o=f.Origin();Assert.Equal(f.Run,o.RunId);Assert.Equal(f.Generation,o.Generation);Assert.Equal(f.Clock.ClockDomainId,o.ClockDomainId);Assert.Equal(7,f.Work.CapturePendingWork().Generation.Generation);Assert.Equal(1001,f.Clock.GetTimestamp());await f.Work.CompleteCurrentFrameAsync(default);}
 }
 [Fact]public async Task Current_fill_descendants_hold_frame_until_actual_confirmation_not_future_order_lifetime()
 {
  await using var f=new Fixture();var futureFill=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);f.Owner.TrackEstablishedEffect(futureFill.Task);
  var first=f.Work.BeginFrame(1);using(f.Work.EnterRoot(first)){await f.Work.CompleteCurrentFrameAsync(default);Assert.False(futureFill.Task.IsCompleted);}
  var next=f.Work.BeginFrame(2);using(f.Work.EnterRoot(next))
  {
   var callback=f.Work.RegisterDeferredWork(f.Origin(),"ControlledObservedFillCallback")!;callback.ConfirmAdmitted();
   var drain=f.Work.JoinCurrentFrameChildrenAsync(default).AsTask();Assert.False(drain.IsCompleted);
   using(callback.EnterProcessingContext()){Assert.Equal(next.FrameId,f.Clock.ReplayFrameId);}callback.ConfirmCompleted();await drain;
   await f.Work.CompleteCurrentFrameAsync(default);Assert.Equal(0,f.Work.CaptureUsage().CurrentPendingCausalWork);
  }
  futureFill.SetResult();
 }
 [Fact]public async Task Cancellation_joins_only_waiter_and_never_falsely_settles_current_work()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var child=f.Work.RegisterDeferredWork(f.Origin(),"ObservedCallback")!;child.ConfirmAdmitted();using var canceled=new CancellationTokenSource();var wait=f.Work.JoinCurrentFrameChildrenAsync(canceled.Token).AsTask();canceled.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>wait);
   Assert.Equal(1,f.Work.CaptureUsage().PendingReceipts);Assert.Equal(0,f.Owner.Snapshot().OwnedExpectedWaits);
   child.ConfirmCompleted();await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Foreign_clock_scope_and_missing_origins_fail_closed()
 {
  await using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Work.RegisterDeferredWork(null,"Missing"));var root=f.Work.BeginFrame(1);MessageOrigin old;
  using(f.Work.EnterRoot(root)){old=f.Origin();Assert.Throws<InvalidOperationException>(()=>f.Work.RegisterDeferredWork(new MessageOrigin(old.OriginatedAtUtc,old.ClockDomainId,old.RunId,Guid.NewGuid(),replayFrameId:old.ReplayFrameId,replayMessageId:old.ReplayMessageId),"Foreign"));await f.Work.CompleteCurrentFrameAsync(default);}
  var next=f.Work.BeginFrame(2);using(f.Work.EnterRoot(next)){Assert.Throws<InvalidOperationException>(()=>f.Work.RegisterDeferredWork(old,"StaleFrame"));await f.Work.CompleteCurrentFrameAsync(default);}
 }
 [Fact]public async Task Original_queue_limits_cannot_be_expanded_by_frame_override()
 {
  await using var f=new Fixture(1);var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   Assert.Throws<InvalidOperationException>(()=>f.Work.ConfigureFrameReceiptLimit(root,f.Owner.Profile.QueueItems+1));var first=f.Work.RegisterDeferredWork(f.Origin(),"One")!;Assert.Throws<InvalidOperationException>(()=>f.Work.RegisterDeferredWork(f.Origin(),"Two"));first.RejectBeforeAdmission();await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Next_sequence_is_read_from_actual_quiescent_owner_and_busy_frame_cannot_skip()
 {await using var f=new Fixture();Assert.Equal(0,f.Work.ReadQuiescentFrameSequence());var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){Assert.Equal(root.FrameId,f.Work.RequireCurrentRootFrame(f.Clock,f.Owner));Assert.Throws<InvalidOperationException>(()=>f.Work.ReadQuiescentFrameSequence());await f.Work.CompleteCurrentFrameAsync(default);}Assert.Equal(1,f.Work.ReadQuiescentFrameSequence());}
 [Fact]public async Task Clock_scope_alone_does_not_create_a_registered_financial_root()
 {await using var f=new Fixture();using(f.Clock.EnterReplayFrame(f.Run,f.Generation,Guid.NewGuid()))Assert.Throws<InvalidOperationException>(()=>f.Work.RequireCurrentRootFrame(f.Clock,f.Owner));}
 const string Hash="1111111111111111111111111111111111111111111111111111111111111111";
 static ActorSubject Source=>new(ActorType.Event,"ActualSourceContract","Changed","42");
 static ActorSubject Target(string name)=>new(ActorType.Event,name,"Changed","42");
 [Fact]public async Task Real_transport_receipt_contract_holds_all_fanout_until_successful_handler_settlement()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var origin=f.Origin();var send=f.Work.PreparePublication(origin,Source,Hash)!;Assert.Same(send,f.Work.PreparePublication(origin,Source,Hash));send.ConfirmPublished();
   var arrival=f.Work.AdmitPublication(origin,Source,Hash,[Target("A"),Target("B")])!;arrival.ConfirmAdmitted();
   var drain=f.Work.JoinCurrentFrameChildrenAsync(default).AsTask();Assert.False(drain.IsCompleted);
   f.Work.CompleteProcessing(new Message(origin,Target("A")),true);Assert.False(drain.IsCompleted);
   f.Work.CompleteProcessing(new Message(origin,Target("B")),false);Assert.False(drain.IsCompleted);
   f.Work.CompleteProcessing(new Message(origin,Target("B")),true);await drain;await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Received_actor_scope_propagates_same_clock_frame_to_actual_registered_descendants()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var parent=f.Origin();f.Work.PreparePublication(parent,Source,Hash)!.ConfirmPublished();f.Work.AdmitPublication(parent,Source,Hash,[Target("A")])!.ConfirmAdmitted();var received=new Message(parent,Target("A"));MessageOrigin child;
   using(f.Work.Enter(received)){await Task.Yield();child=f.Origin();Assert.Equal(parent.ReplayFrameId,child.ReplayFrameId);Assert.NotEqual(parent.ReplayMessageId,child.ReplayMessageId);f.Work.PreparePublication(child,Source,Hash)!.ConfirmPublished();}
   f.Work.CompleteProcessing(received,true);var drain=f.Work.JoinCurrentFrameChildrenAsync(default).AsTask();Assert.False(drain.IsCompleted);
   f.Work.AdmitPublication(child,Source,Hash,[Target("B")])!.ConfirmAdmitted();f.Work.CompleteProcessing(new Message(child,Target("B")),true);await drain;await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Committed_outbox_cannot_release_before_real_dispatch_marker_and_child_handler()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var o=f.Origin();var staged=f.Work.PrepareEffect(o,"projector/42/7",Hash)!;Assert.Throws<InvalidOperationException>(()=>staged.EnterDispatchContext());staged.ConfirmCommitted();Assert.Throws<InvalidOperationException>(staged.ConfirmRolledBack);
   var actual=f.Work.ClaimCommittedEffect(o,"projector/42/7",Hash)!;using(actual.EnterDispatchContext())f.Work.PreparePublication(o,Source,Hash)!.ConfirmPublished();
   f.Work.AdmitPublication(o,Source,Hash,[Target("A")])!.ConfirmAdmitted();f.Work.CompleteProcessing(new Message(o,Target("A")),true);var drain=f.Work.JoinCurrentFrameChildrenAsync(default).AsTask();Assert.False(drain.IsCompleted);actual.ConfirmDispatched();await drain;await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Conflicting_wire_or_destination_cannot_forge_matching_transport_receipt()
 {
  await using var f=new Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var o=f.Origin();var send=f.Work.PreparePublication(o,Source,Hash)!;Assert.Throws<InvalidOperationException>(()=>f.Work.PreparePublication(o,Source,new('2',64)));send.ConfirmPublished();var arrival=f.Work.AdmitPublication(o,Source,Hash,[Target("A")])!;
   Assert.Throws<InvalidOperationException>(()=>f.Work.AdmitPublication(o,Source,Hash,[Target("B")]));arrival.ConfirmAdmitted();f.Work.CompleteProcessing(new Message(o,Target("A")),true);f.Work.CompleteProcessing(new Message(o,Target("A")),true);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }

 [Fact]public async Task Genuine_consumer_resolves_with_same_financial_clock_and_explicit_caller_logger_without_connecting()
 {
  await using var f=new Fixture();await using var manager=new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager();
  var options=new FinancialLogicalNatsOptions("nats://127.0.0.1:14222",manager,f.Owner.PhysicalTime,f.Clock,f.Work,new(1,8,8,8,8,4),f.Owner.Profile,"controlled-financial");
  Assert.Same(f.Clock,options.BusinessClock);Assert.Same(f.Work,options.ReplayWork);Assert.Same(f.Owner.PhysicalTime,options.PhysicalClock);
  var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsConsumerOptions>(options);services.AddSingleton(manager);services.AddSingleton<TimeProvider>(f.Clock);services.AddSingleton<Microsoft.Extensions.Logging.ILogger>(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
  await using var provider=services.BuildServiceProvider();await using var consumer=Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsActorConsumer>(provider);Assert.Null(manager.BoundEndpoint);
 }
 [Fact]public async Task Transport_rejects_physical_business_clock_and_foreign_logical_clock()
 {
  await using var f=new Fixture();await using var foreign=new Fixture();await using var manager=new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager();
  Assert.Throws<InvalidDataException>(()=>new FinancialLogicalNatsOptions("nats://127.0.0.1:14222",manager,f.Owner.PhysicalTime,f.Owner.PhysicalTime,f.Work,new(1,8,8,8,8,4),f.Owner.Profile,"wrong"));
  Assert.Throws<InvalidDataException>(()=>new FinancialLogicalNatsOptions("nats://127.0.0.1:14222",manager,f.Owner.PhysicalTime,foreign.Clock,f.Work,new(1,8,8,8,8,4),f.Owner.Profile,"foreign"));
 }
 [Fact]public async Task Broker_callback_and_transport_children_both_drain_before_frame_completion()
 {
  await using var f=new Fixture();using var broker=new Ifm.SnapshotFinancialComposition.SnapshotFinancialDeferredWorkOwner(f.Clock,f.Owner,4);var drainOwner=new FinancialCausalDrain(f.Clock,f.Owner,f.Work,broker);var root=f.Work.BeginFrame(1);
  using(f.Work.EnterRoot(root))
  {
   var origin=f.Origin();var callback=broker.RegisterDeferredWork(origin,"ActualObservationContract");callback.ConfirmAdmitted();var drain=drainOwner.CompleteCurrentFrameAsync(default).AsTask();Assert.False(drain.IsCompleted);
   // A broker callback emits its genuine downstream event before acknowledging its own callback.
   using(callback.EnterProcessingContext())f.Work.PreparePublication(origin,Source,Hash)!.ConfirmPublished();callback.ConfirmCompleted();Assert.False(drain.IsCompleted);
   f.Work.AdmitPublication(origin,Source,Hash,[Target("Accounting")])!.ConfirmAdmitted();f.Work.CompleteProcessing(new Message(origin,Target("Accounting")),true);await drain;Assert.Equal(0,broker.Inspect().Unsettled);Assert.Equal(0,f.Work.CaptureUsage().CurrentPendingCausalWork);
  }
 }
 sealed class Message(MessageOrigin origin,ActorSubject subject):IActorMessage
 {
  public MessageOrigin Origin=>origin;public ActorSubject Subject=>subject;public ActorSubject ReplySubject{get;set;}=default!;
  public TCommand? AsCommand<TCommand>() where TCommand:class,TomasAI.IFM.Shared.EventSourcing.ICommand=>null;
  public TEvent? AsEvent<TEvent>() where TEvent:class,TomasAI.IFM.Shared.EventSourcing.IEvent=>null;
  public TQuery? AsQuery<TQuery,TResult>() where TQuery:class,TomasAI.IFM.Shared.EventSourcing.IQuery<TResult> where TResult:class=>null;
  public ValueTask ReplyAsync<TResult>(TResult result) where TResult:class=>ValueTask.CompletedTask;public void ReleasePayload(){}public void Dispose(){}
 }

}
