using System.Reflection;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.EventSourcing;
public class DiagnosticAuditSource:DispatchProxy
{
 IEventSourceActorDbWriteContext original=null!;Action<Exception> observe=null!;
 public static IEventSourceActorDbWriteContext Wrap(IEventSourceActorDbWriteContext original,Action<Exception> observe)
 {var proxy=Create<IEventSourceActorDbWriteContext,DiagnosticAuditSource>();var d=(DiagnosticAuditSource)(object)proxy;d.original=original;d.observe=observe;return proxy;}
 protected override object? Invoke(MethodInfo? method,object?[]? args)
 {
  if(method?.Name!="SaveEventsAsync"||args?.Length!=4)throw new InvalidOperationException("AUDIT.PROBE.ONLY_NORMAL_APPEND_PORT_ALLOWED");
  try{return ObserveAsync((Task<DomainEventCollection>)method.Invoke(original,args)!);}catch(TargetInvocationException e)when(e.InnerException is{} cause){observe(cause);throw cause;}
 }
 async Task<DomainEventCollection> ObserveAsync(Task<DomainEventCollection> actual)
 {try{return await actual.ConfigureAwait(false);}catch(Exception e){observe(e);throw;}}
}
