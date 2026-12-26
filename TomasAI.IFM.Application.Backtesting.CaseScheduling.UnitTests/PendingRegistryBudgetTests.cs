using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
public sealed class PendingRegistryBudgetTests
{
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 internal static SupervisionProfile Profile(int count=2,long bytes=100000)=>new(H,"test",120,20,20,90,30,90,10,5,count,bytes,1,100000000,2,100000000,100000000,100000000,1000000,100,1000000,100,new(1,1,100,1000,1,2,100,200,10000,10000),10000,10000);
 sealed class Fixture:IDisposable
 {
  public ReplayGeneration Generation=new(Guid.NewGuid(),1);public ReplayTimeProvider Clock;public ReplayCausalBarrier Barrier;public ReplayCausalWorkRegistry Registry;public AttemptSupervisor Supervisor;public ReplayCausalBarrier.Work Root;
  public Fixture(int count=2,long bytes=100000){var p=Profile(count,bytes);Supervisor=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),H,TimeProvider.System.GetUtcNow(),p,TimeProvider.System),_=>{});Clock=new(DateTimeOffset.Parse("2026-11-04T14:00Z"),Generation);Barrier=new(Generation);Registry=new(Clock,Barrier);Registry.BindPendingBudget(Supervisor);Registry.RequireFrames();Root=Barrier.BeginFrame(Generation,1);}
  public MessageOrigin Capture()=>MessageOrigins.Capture(new object(),Clock);public void Dispose()=>Supervisor.Dispose();
 }
 static ActorSubject Notify=>new(ActorType.Notify,"Source","Changed","42");static ActorSubject Event=>new(ActorType.Event,"Source","Changed","42");static ActorSubject Target=>new(ActorType.Event,"Target","Changed","42");
 [Fact]public void Settled_receipts_do_not_consume_pending_queue_and_metadata_bytes_are_exact()
 {using var f=new Fixture();using var scope=f.Registry.EnterRoot(f.Root);for(var i=0;i<1000;i++){var origin=f.Capture();var work=f.Registry.PreparePublication(origin,Notify,H)!;var expected=JsonSerializer.SerializeToUtf8Bytes(new{Kind="Publication",Origin=origin,Owner=Notify.ToString(),Hash=H,Future=(object?)null}).LongLength;Assert.Equal(expected,f.Registry.CapturePendingQueueUsage()!.Bytes);work.ConfirmPublished();Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Items);Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Bytes);}Assert.Equal(1000,f.Registry.CaptureUsage().SettledReceipts);Assert.Equal(1,f.Registry.CapturePendingQueueUsage()!.HighWaterItems);}
 [Fact]public void Count_limit_fails_before_new_child_is_registered()
 {using var f=new Fixture(count:1);using var scope=f.Registry.EnterRoot(f.Root);f.Registry.PreparePublication(f.Capture(),Notify,H);var prior=f.Barrier.OutstandingCount;var ex=Assert.Throws<SupervisionException>(()=>f.Registry.PreparePublication(f.Capture(),Notify,H));Assert.Equal("SUPERVISION.CAUSAL_QUEUE_ITEMS",ex.Code);Assert.Equal(prior,f.Barrier.OutstandingCount);Assert.Equal(1,f.Registry.CaptureUsage().RetainedPublications);}
 [Fact]public void Byte_limit_fails_before_any_child_or_receipt_is_registered()
 {using var f=new Fixture(bytes:1);using var scope=f.Registry.EnterRoot(f.Root);Assert.Throws<SupervisionException>(()=>f.Registry.PreparePublication(f.Capture(),Notify,H));Assert.Equal(1,f.Barrier.OutstandingCount);Assert.Equal(0,f.Registry.CaptureUsage().RetainedPublications);Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Bytes);}
 [Fact]public void Receiving_thread_uses_admitted_arrival_parent_and_releases_only_after_handler_settlement()
 {using var f=new Fixture();MessageOrigin origin;using(f.Registry.EnterRoot(f.Root)){origin=f.Capture();f.Registry.PreparePublication(origin,Event,H);}f.Root.CompleteAfterDurableEffectsRegistered();var arrival=f.Registry.AdmitPublication(origin,Event,H,[Target])!;Assert.Equal(2,f.Registry.CapturePendingQueueUsage()!.Items);arrival.ConfirmAdmitted();Assert.Equal(2,f.Registry.CapturePendingQueueUsage()!.Items);f.Registry.CompleteProcessing(new Message(origin,Target),false);Assert.Equal(2,f.Registry.CapturePendingQueueUsage()!.Items);f.Registry.CompleteProcessing(new Message(origin,Target),true);Assert.Equal(0,f.Registry.CapturePendingQueueUsage()!.Items);Assert.Equal(0,f.Barrier.OutstandingCount);}
 sealed class Message(MessageOrigin origin,ActorSubject subject):IActorMessage
 {public MessageOrigin Origin=>origin;public ActorSubject Subject=>subject;public ActorSubject ReplySubject{get;set;}=default!;public TCommand? AsCommand<TCommand>()where TCommand:class,ICommand=>null;public TEvent? AsEvent<TEvent>()where TEvent:class,IEvent=>null;public TQuery? AsQuery<TQuery,TResult>()where TQuery:class,IQuery<TResult>where TResult:class=>null;public ValueTask ReplyAsync<TResult>(TResult result)where TResult:class=>ValueTask.CompletedTask;public void ReleasePayload(){}public void Dispose(){}}
}
