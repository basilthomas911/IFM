using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotNativeCoreSources;

/// <summary>Closed source-family lifecycle around the existing normal startup implementation.
/// The outer owner must authenticate resources, audit-projector readiness and Root admission before
/// invoking this operation. It is not an alternate host and supplies no resource or financial authority.</summary>
public sealed class NativeFeedSourceActorRuntime:IAsyncDisposable
{
 readonly IActorSupervisor supervisor;readonly INativeFeedSourceActorRegistry registry;
 readonly NativeFeedActorContextBridge contexts;readonly AttemptSupervisor owner;readonly ILogger logger;readonly int maximumConcurrency;
 readonly object lifecycle=new();Task? starting,cleanup,invocation;bool invoked,retired;
 public NativeFeedActorContextInspection? ContextsInspected{get;private set;}
 public bool StartupWorkJoined{get{lock(lifecycle)return starting?.IsCompleted??true;}}
 public NativeFeedSourceActorRuntime(IActorSupervisor supervisor,NativeFeedSourceActorRegistry registry,NativeFeedActorContextBridge contexts,
  AttemptSupervisor originalOwner,ILogger logger,int maximumConcurrency)
  :this(supervisor,(INativeFeedSourceActorRegistry)registry,contexts,originalOwner,logger,maximumConcurrency){}
 public NativeFeedSourceActorRuntime(IActorSupervisor supervisor,INativeFeedSourceActorRegistry registry,NativeFeedActorContextBridge contexts,
  AttemptSupervisor originalOwner,ILogger logger,int maximumConcurrency)
 {
  if(supervisor.GetType()!=typeof(ActorSupervisor)||maximumConcurrency is <1 or >8)
   throw new InvalidDataException("FEED.ACTOR.ACTUAL_NORMAL_SUPERVISOR_AND_EXPLICIT_BOUND_REQUIRED");
  this.supervisor=supervisor;this.registry=registry;this.contexts=contexts;owner=originalOwner;this.logger=logger;this.maximumConcurrency=maximumConcurrency;
 }
 public Task StartAsync(CancellationToken token)
 {
  lock(lifecycle)
  {
  if(invoked||retired)throw new InvalidOperationException("FEED.ACTOR.ONE_SHOT_STARTUP");invoked=true;
  owner.RequireAdmission();registry.RequireExact(supervisor.Container.Resolve<IActorRegistry>());
  if(supervisor.IsReady||supervisor.Children.Count!=0)throw new InvalidOperationException("FEED.ACTOR.FRESH_SUPERVISOR_REQUIRED");
  ContextsInspected=contexts.InspectAfterIntegration();
  invocation=owner.RunIoAsync(ct=>
  {
   // Retain the real operation even if the physical caller deadline expires. Disposal joins this
   // exact task before shutdown, rather than racing a still-running startup or claiming it stopped.
   lock(lifecycle)
   {
   if(retired)throw new InvalidOperationException("FEED.ACTOR.STARTUP_RETIRED");ct.ThrowIfCancellationRequested();
   var work=Task.Run(async()=>
   {
    await ActorRuntimeStartup.StartAsync(supervisor,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=maximumConcurrency},ct);
    var actual=supervisor.Children.Values.Select(a=>a.GetType()).ToArray();
    if(!supervisor.IsReady||actual.Length!=registry.ImplementationTypes.Length||!actual.ToHashSet().SetEquals(registry.ImplementationTypes))
     throw new InvalidOperationException("FEED.ACTOR.STARTED_FAMILY_OR_READY_MISMATCH");
   },CancellationToken.None);starting=work;return Await(work);
   }
  },token);
  return invocation;
  }
 }
 static async Task<bool> Await(Task task){await task.ConfigureAwait(false);return true;}
 public ValueTask DisposeAsync()
 {
  lock(lifecycle){retired=true;return new(cleanup??=owner.RunCleanupAsync(async ct=>
 {
  supervisor.SetReadiness(false);
  if(invocation is {} admitted){try{await admitted.WaitAsync(ct).ConfigureAwait(false);}catch when(admitted.IsCompleted){}}
  if(starting is {} startup)
  {
   try{await startup.WaitAsync(ct).ConfigureAwait(false);}
   catch when(startup.IsCompleted){} // The original Start task retains its failure; still stop remaining owned actors.
  }
  await supervisor.ShutdownAsync(ct).ConfigureAwait(false);return true;
 }));}
 }
}
