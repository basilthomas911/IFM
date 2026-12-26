using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNormalEventTransport;
public sealed record NormalEventTransportEvidence(string ActualConsumer,string ActualStream,string ActualConsumerName,bool Started,bool Running,bool Joined,bool DeclaredEventActorFamily)
{
 public NormalEventTaskEvidence? ActualLoopTask{get;init;}
 public IReadOnlyList<NormalEventTaskEvidence> ActualDispatcherTasks{get;init;}=[];
 public int ActualDispatcherTaskCount{get;init;}
 public bool DispatcherTaskDetailsTruncated{get;init;}
 public string? ActualStopFailure{get;init;}
 public bool? FailedOwnerConnectionReleased{get;init;}
}
/// <summary>Genuine normal Event fanout ownership; no dummy business event actor.</summary>
public sealed class OwnedNormalEventTransport:IAsyncDisposable
{
 readonly IActorSupervisor supervisor;readonly NatsJetStreamActorConsumer consumer;readonly AttemptSupervisor owner;readonly IActorRegistry registry;
 readonly TaskCompletionSource lifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);bool entered,started,joined;Task? stopping;Task? stoppedLoop;Task[]? stoppedDispatchers;string? actualStopFailure;bool failedOwnerStop;
 public OwnedNormalEventTransport(IActorSupervisor supervisor,IJSActorConsumer actual,AttemptSupervisor owner,IActorRegistry registry,TimeProvider clock,RuntimeBindingRequest request,INatsJetStreamConsumerOptions options)
 {
  DailyFileReplayEnvironmentProfile.Require(request);
  if(actual.GetType()!=typeof(NatsJetStreamActorConsumer)||!ReferenceEquals(supervisor.Container.Resolve<IJSActorConsumer>(),actual)||!ReferenceEquals(supervisor.Container.Resolve<IActorRegistry>(),registry)||owner.Identity.RunId!=request.RunId||owner.Identity.Generation!=request.Generation||options is not INatsRuntimeBinding binding||!ReferenceEquals(binding.BusinessClock,clock)||binding.ReplayWork is not IReplayClockBinding replay||!ReferenceEquals(replay.BusinessClock,clock)||clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity identity||identity.RunId!=request.RunId||identity.Generation is null||identity.Generation==Guid.Empty||options.Url!=request.NatsUrl||binding.ConnectionManager.AuthenticationPrincipal!=request.Validate().RuntimePrincipal)
   throw new InvalidDataException("NORMAL.EVENT.TRANSPORT.ACTUAL_ORIGINAL_CLOSED_BINDINGS_REQUIRED");
  this.supervisor=supervisor;consumer=(NatsJetStreamActorConsumer)actual;this.owner=owner;this.registry=registry;
 }
 public static bool DeclaresEventActors(IActorRegistry registry)=>registry.ActorTypes.Any(t=>t.IsGenericType&&t.GetGenericArguments().Length==1&&t.GetGenericArguments()[0].GetInterfaces().Any(i=>i.IsGenericType&&i.GetGenericTypeDefinition()==typeof(IEventActor<>)));
 public async Task StartBeforeActorsAsync(CancellationToken token)
 {
  owner.RequireAdmission();if(entered||supervisor.IsReady||supervisor.Children.Count!=0)throw new InvalidOperationException("NORMAL.EVENT.TRANSPORT.FRESH_ONE_SHOT_START_REQUIRED");entered=true;owner.TrackEstablishedEffect(lifetime.Task);
  if(!DeclaresEventActors(registry))supervisor.AddConsumer(ActorType.Event,consumer);
  await owner.RunIoAsync(async ct=>{await consumer.StartAsync(supervisor,ActorType.Event,default!,ct);return true;},token).ConfigureAwait(false);
  if(!consumer.IsRunning)throw new InvalidOperationException("NORMAL.EVENT.TRANSPORT.ACTUAL_START_NOT_OBSERVED");started=true;
 }
 public NormalEventTransportEvidence Inspect()
 {
  string Read(string name)=>(string)(typeof(NatsJetStreamActorConsumer).GetProperty(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)?.GetValue(consumer)??throw new InvalidDataException("NORMAL.EVENT.TRANSPORT.OWNING_METADATA_UNAVAILABLE"));
  var dispatchers=ReadDispatchers()??stoppedDispatchers;
  return new(consumer.GetType().FullName!,Read("StreamName"),Read("ConsumerName"),started,consumer.IsRunning,joined,DeclaresEventActors(registry))
  {ActualLoopTask=NormalEventTransportTaskEvidence.Capture(ReadLoop()??stoppedLoop),ActualDispatcherTaskCount=dispatchers?.Length??0,
   ActualDispatcherTasks=dispatchers?.Take(16).Select(NormalEventTransportTaskEvidence.Capture).ToArray()??[],DispatcherTaskDetailsTruncated=dispatchers?.Length>16,ActualStopFailure=actualStopFailure,FailedOwnerConnectionReleased=failedOwnerStop?consumer.OwnedFailureConnectionReleased:null};
 }
 Task? ReadLoop()=>(Task?)ReadTaskField("_loopTask");
 Task[]? ReadDispatchers()=>(Task[]?)ReadTaskField("_dispatcherTasks");
 object? ReadTaskField(string name)=>typeof(NatsJetStreamActorConsumer).GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)?.GetValue(consumer)
  ??(typeof(NatsJetStreamActorConsumer).GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)is null?throw new InvalidDataException("NORMAL.EVENT.TRANSPORT.OWNING_TASK_METADATA_UNAVAILABLE:"+name):null);
 public void RequireNoActualTaskFault()=>NormalEventTransportTaskEvidence.RequireNoActualFault(ReadLoop(),ReadDispatchers());
 public Task StopAsync(CancellationToken token){lock(lifetime)return stopping??=StopCoreAsync(token,false);}
 public Task StopOwnedFailedPretradeAsync(CancellationToken token)
 {if(owner.Snapshot().Phase!="Cleanup")throw new InvalidOperationException("NORMAL.EVENT.TRANSPORT.ORIGINAL_CLEANUP_REQUIRED");lock(lifetime)return stopping??=StopCoreAsync(token,true);}
 bool ActualFailedOwnerJoined()=>stoppedLoop is{IsCompleted:true}&&stoppedDispatchers is not null&&stoppedDispatchers.All(t=>t.IsCompleted)&&!consumer.IsRunning&&consumer.OwnedFailureConnectionReleased;
 async Task StopCoreAsync(CancellationToken token,bool failedOwner)
 {
  if(!entered)return;failedOwnerStop=failedOwner;stoppedLoop=ReadLoop();stoppedDispatchers=ReadDispatchers();
  try{await owner.RunCleanupAsync(async ct=>{if(failedOwner)await consumer.StopAfterOwnedFailureAsync(ct);else await consumer.StopAsync(ct);return true;},token).ConfigureAwait(false);}
  catch(Exception error)when(failedOwner&&ActualFailedOwnerJoined())
  {var text=error.ToString();actualStopFailure=text.Length>8192?text[..8192]:text;joined=true;lifetime.TrySetResult();return;}
  if(failedOwner&&!ActualFailedOwnerJoined())throw new InvalidOperationException("NORMAL.EVENT.TRANSPORT.ACTUAL_FAILED_OWNER_JOIN_INCOMPLETE");
  joined=true;lifetime.TrySetResult();
 }
 public ValueTask DisposeAsync()=>new(StopAsync(owner.CleanupToken));
 public static void Install(IServiceCollection services)
 {services.RemoveAll<IJSActorConsumer>();services.AddSingleton<IJSActorConsumer,NatsJetStreamActorConsumer>();}
}
