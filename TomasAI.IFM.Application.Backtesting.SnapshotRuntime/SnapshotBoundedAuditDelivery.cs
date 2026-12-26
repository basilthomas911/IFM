using System.Collections.Immutable;
using System.Threading.Channels;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotProjectionLimits(int MaximumItems,long MaximumBytes,int MaximumEventBytes,int ShutdownTimeoutMilliseconds);
public sealed record SnapshotProjectionDeliveryStatus(long Accepted,long Projected,long Failed,long Rejected,int RetainedItems,long RetainedBytes,long PeakRetainedBytes,long TotalProjectionNanoseconds,long MaximumProjectionNanoseconds,bool Accepting,bool Joined,string? FailureCategory);
/// <summary>Transient committed audit facts only; no executable strategy work or retry dispatch.</summary>
public sealed class SnapshotBoundedAuditDelivery:IEsDailyCommittedAuditDelivery,IAsyncDisposable
{
 sealed record Fact(ImmutableArray<EsDailyAuditEvent> Events,long Bytes);
 readonly object gate=new();readonly Channel<Fact> queue;readonly SnapshotProjectionLimits limits;readonly Func<DomainEventCollection,CancellationToken,ValueTask> project;readonly TimeProvider physical;
 readonly CancellationTokenSource lifetime=new();Task? writer;TaskCompletionSource idle=new(TaskCreationOptions.RunContinuationsAsynchronously);bool started,accepting,joined;long accepted,projected,failed,rejected,retainedBytes,peak,totalNs,maxNs;long? stopBegan;int retained;string? failure;int disposed;
 public SnapshotBoundedAuditDelivery(SnapshotProjectionLimits limits,Func<DomainEventCollection,CancellationToken,ValueTask> project,TimeProvider physical)
 {
  if(limits.MaximumItems is <1 or >10000||limits.MaximumBytes<1||limits.MaximumEventBytes is <1 or >4_194_304||limits.ShutdownTimeoutMilliseconds<1||physical is TomasAI.IFM.Shared.Time.IMessageClockIdentity)throw new ArgumentOutOfRangeException(nameof(limits));
  this.limits=limits;this.project=project;this.physical=physical;queue=Channel.CreateBounded<Fact>(new BoundedChannelOptions(limits.MaximumItems){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});idle.TrySetResult();
 }
 public Task StartAsync(){ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);lock(gate){if(started)return Task.CompletedTask;started=true;accepting=true;writer=Task.Run(Write);return Task.CompletedTask;}}
 public ValueTask PublishAsync(DomainEventCollection committed,CancellationToken cancellationToken=default)
 {
  cancellationToken.ThrowIfCancellationRequested();var builder=ImmutableArray.CreateBuilder<EsDailyAuditEvent>();foreach(var e in committed){if(builder.Count>=limits.MaximumItems||e is not EsDailyAuditEvent audit||audit.PayloadUtf8.Length>limits.MaximumEventBytes)throw new InvalidDataException("SNAPSHOT.PROJECTION.COLLECTION_OR_EVENT_BOUND");builder.Add(audit);}var events=builder.ToImmutable();
  if(events.IsEmpty||events.Length>limits.MaximumItems)throw new InvalidDataException("SNAPSHOT.PROJECTION.COLLECTION_BOUND");
  long bytes=0;foreach(var e in events)bytes=checked(bytes+e.PayloadUtf8.Length+2L*(e.AggregateId.Length+e.EntityId.Length+e.PayloadSchemaName.Length)+1024);
  lock(gate){if(!accepting||failure is not null){rejected+=events.Length;throw new InvalidOperationException("SNAPSHOT.PROJECTION.NOT_ACCEPTING");}
   if(events.Length>limits.MaximumItems-retained||bytes>limits.MaximumBytes-retainedBytes){rejected+=events.Length;throw new InvalidOperationException("SNAPSHOT.PROJECTION.CAPACITY");}
   if(retained==0)idle=new(TaskCreationOptions.RunContinuationsAsynchronously);
   if(!queue.Writer.TryWrite(new(events,bytes))){rejected+=events.Length;throw new InvalidOperationException("SNAPSHOT.PROJECTION.CLOSED");}
   accepted+=events.Length;retained+=events.Length;retainedBytes+=bytes;peak=Math.Max(peak,retainedBytes);return ValueTask.CompletedTask;}
 }
 async Task Write()
 {
  try{await foreach(var fact in queue.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false)){
    var began=physical.GetTimestamp();try{await project(new DomainEventCollection(fact.Events),lifetime.Token).ConfigureAwait(false);lock(gate)projected+=fact.Events.Length;}
    catch(Exception error){lock(gate){failed+=fact.Events.Length;failure??=error.GetType().Name;accepting=false;}queue.Writer.TryComplete();}
    finally{var elapsed=checked(physical.GetElapsedTime(began).Ticks*100);lock(gate){totalNs+=elapsed;maxNs=Math.Max(maxNs,elapsed);retained-=fact.Events.Length;retainedBytes-=fact.Bytes;if(retained==0)idle.TrySetResult();}}
   }}catch(OperationCanceledException)when(lifetime.IsCancellationRequested){ }
  finally{lock(gate){accepting=false;joined=true;if(retained==0)idle.TrySetResult();}}
 }
 public SnapshotProjectionDeliveryStatus Status{get{lock(gate)return new(accepted,projected,failed,rejected,retained,retainedBytes,peak,totalNs,maxNs,accepting,joined,failure);}}
 public Task WriterCompletion{get{lock(gate)return writer??Task.CompletedTask;}}
 public Task DrainAsync(CancellationToken token=default){lock(gate)return idle.Task.WaitAsync(TimeSpan.FromMilliseconds(limits.ShutdownTimeoutMilliseconds),physical,token);}
 public async Task StopAsync(CancellationToken token=default)
 {
  Task? owned;long began;lock(gate){accepting=false;queue.Writer.TryComplete();owned=writer;stopBegan??=physical.GetTimestamp();began=stopBegan.Value;}if(owned is null)return;
  var remaining=TimeSpan.FromMilliseconds(limits.ShutdownTimeoutMilliseconds)-physical.GetElapsedTime(began);if(remaining<=TimeSpan.Zero&&!owned.IsCompleted)throw new TimeoutException("Original projection shutdown deadline expired");
  try{if(!owned.IsCompleted)await owned.WaitAsync(remaining,physical,token).ConfigureAwait(false);else await owned.ConfigureAwait(false);}catch(Exception error){lock(gate)failure??=error is TimeoutException?"ShutdownTimeout":"ShutdownCancelledOrFailed";lifetime.Cancel();throw;}
  var status=Status;if(status.FailureCategory is not null||status.Failed!=0||status.Rejected!=0||status.RetainedItems!=0||status.Accepted!=status.Projected)throw new InvalidOperationException("SNAPSHOT.PROJECTION.INCOMPLETE");
 }
 public async ValueTask DisposeAsync(){if(Interlocked.Exchange(ref disposed,1)!=0)return;try{await StopAsync().ConfigureAwait(false);}finally{lifetime.Cancel();if(writer is null||writer.IsCompleted)lifetime.Dispose();}}
}
