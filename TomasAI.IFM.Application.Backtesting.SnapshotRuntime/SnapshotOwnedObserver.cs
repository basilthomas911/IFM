using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotObserverRead(string Disposition,byte[]? Utf8);
/// <summary>Read-only source transaction, one poll at a time, finite cadence/page/response; never strategy admission.</summary>
public sealed class SnapshotOwnedObserver
{
 readonly SnapshotBoundPostgres source;readonly AttemptSupervisor owner;readonly ObserverReadGate gate;
 public SnapshotOwnedObserver(SnapshotBoundPostgres source,AttemptSupervisor owner,TimeProvider? physicalTime=null){this.source=source;this.owner=owner;gate=new(owner,physicalTime);}
 public async Task<SnapshotObserverRead> ReadAsync(int requestedPage,Func<EnlistedEventTransaction,int,CancellationToken,Task<object?>> read,CancellationToken token=default)
 {
  gate.RequirePage(requestedPage,0);if(requestedPage<1)throw new ArgumentOutOfRangeException(nameof(requestedPage));
  using var poll=gate.TryBeginRead();if(poll is null)return new("SkippedCadenceOrInFlight",null);
  var value=await source.ExecuteReadOnlySnapshotAsync((tx,ct)=>read(tx,requestedPage,ct),token).ConfigureAwait(false);
  var bytes=W10BoundedJson.Serialize(value,owner.Profile.ResponseBytes,owner,"SUPERVISION.SNAPSHOT_OBSERVER_RESPONSE_BYTES");gate.RequirePage(requestedPage,bytes.Length);
  return new("ObservedReadOnly",bytes);
 }
}
