using System.Reflection;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.EventSourcing;
public class FailingAuditWriter:DispatchProxy
{
 public static readonly Exception Failure=new InvalidOperationException("ControlledUnderlyingAppendFailure");
 protected override object? Invoke(MethodInfo? m,object?[]? a)=>Task.FromException<DomainEventCollection>(Failure);
}
public sealed class AuditSourceDiagnosticsTests
{
 [Fact]public async Task Original_append_failure_is_observed_and_preserved(){Exception? seen=null;var original=DispatchProxy.Create<IEventSourceActorDbWriteContext,FailingAuditWriter>();var wrapped=DiagnosticAuditSource.Wrap(original,e=>seen=e);var actual=await Assert.ThrowsAsync<InvalidOperationException>(()=>wrapped.SaveEventsAsync("stream",Guid.NewGuid(),new DomainEventCollection([]),default));Assert.Same(FailingAuditWriter.Failure,actual);Assert.Same(actual,seen);}
}
