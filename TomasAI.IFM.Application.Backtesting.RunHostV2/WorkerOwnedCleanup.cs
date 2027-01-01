using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.RunHost;
/// <summary>One physical cleanup attempt. A timed-out wait never retries an owner or forgets its still-running task.</summary>
public sealed class WorkerOwnedCleanup
{
 readonly object gate=new();readonly List<(int Order,string Name,Func<CancellationToken,Task> Action)> owners=[];Task? physical;
 public void Register(string name,int order,Func<CancellationToken,Task> action){lock(gate){if(physical is not null||owners.Any(o=>o.Name==name))throw new InvalidOperationException("WORKER.CLEANUP.OWNER_REGISTRATION");owners.Add((order,name,action));}}
 public Task Start(AttemptSupervisor supervisor,Action<Task> retain)=>Start(supervisor,retain,null);
 public Task Start(AttemptSupervisor supervisor,Action<Task> retain,Func<IDisposable>? enterEstablishedCleanup)
 {
  lock(gate){if(physical is not null)return physical;supervisor.BeginCleanup();var dispatch=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);physical=dispatch.Task;retain(physical);_=ExecuteAsync(supervisor,retain,owners.OrderBy(o=>o.Order).ToArray(),dispatch,enterEstablishedCleanup);return physical;}
 }
 static async Task ExecuteAsync(AttemptSupervisor supervisor,Action<Task> retain,(int Order,string Name,Func<CancellationToken,Task> Action)[] owners,TaskCompletionSource completion,Func<IDisposable>? enterEstablishedCleanup)
 {
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(supervisor.CleanupToken);deadline.CancelAfter(TimeSpan.FromSeconds(supervisor.Profile.CleanupSeconds));var tasks=new List<Task>();IDisposable? scope=null;Exception? failure=null;
  try
  {
   try{scope=enterEstablishedCleanup?.Invoke();}catch(Exception error){failure=error;}
   foreach(var entry in owners)
   {
    var actual=Task.Run(async()=>{var effect=entry.Action(deadline.Token)??throw new InvalidOperationException("WORKER.CLEANUP.NULL_TASK:"+entry.Name);await effect.ConfigureAwait(false);},CancellationToken.None);
    tasks.Add(actual);retain(actual);
    // On deadline, attempt remaining owners too; their actual tasks still determine physical join.
    try{await actual.WaitAsync(deadline.Token).ConfigureAwait(false);}catch{}
   }
   await Task.WhenAll(tasks).ConfigureAwait(false);
  }
  catch(Exception error){failure=failure is null?error:new AggregateException(failure,error);}
  try{scope?.Dispose();}catch(Exception error){failure=failure is null?error:new AggregateException(failure,error);}
  if(failure is null)completion.TrySetResult();else completion.TrySetException(failure);
 }
}
