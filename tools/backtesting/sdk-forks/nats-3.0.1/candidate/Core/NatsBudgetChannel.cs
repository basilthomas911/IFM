using System.Threading.Channels;
namespace NATS.Client.Core;
public static class NatsBudgetChannel
{
 public static Channel<T> CreateUnbounded<T>(UnboundedChannelOptions o)=>!NatsBufferOwnership.Active?Channel.CreateUnbounded<T>(o):new OwnedChannel<T>(new BoundedChannelOptions(NatsBufferOwnership.QueueCapacity){FullMode=BoundedChannelFullMode.Wait,SingleReader=o.SingleReader,SingleWriter=o.SingleWriter,AllowSynchronousContinuations=o.AllowSynchronousContinuations});
 public static Channel<T> CreateBounded<T>(BoundedChannelOptions o,Action<T>? dropped=null)
 {
  if(!NatsBufferOwnership.Active)return dropped==null?Channel.CreateBounded<T>(o):Channel.CreateBounded(o,dropped);
  NatsBufferOwnership.ValidateChannel(o.Capacity,o.FullMode);return new OwnedChannel<T>(o);
 }
 private sealed class Envelope<T>(T value,IDisposable? lease)
 {
  public T Value=value;private IDisposable? held=lease;
  public void Release(){Interlocked.Exchange(ref held,null)?.Dispose();GC.SuppressFinalize(this);}
  ~Envelope(){NatsBufferOwnership.ReleaseFinalizer(Interlocked.Exchange(ref held,null));}
 }
 private sealed class OwnedChannel<T>:Channel<T>
 {
  public OwnedChannel(BoundedChannelOptions o){var inner=Channel.CreateBounded<Envelope<T>>(o);Reader=new OwnedReader(inner.Reader);Writer=new OwnedWriter(inner.Writer);}
  private sealed class OwnedReader(ChannelReader<Envelope<T>> reader):ChannelReader<T>
  {
   public override Task Completion=>reader.Completion;public override bool CanCount=>reader.CanCount;public override int Count=>reader.Count;public override bool CanPeek=>reader.CanPeek;
   public override bool TryRead(out T item){if(reader.TryRead(out var e)){item=e.Value;e.Release();return true;}item=default!;return false;}
   public override bool TryPeek(out T item){if(reader.TryPeek(out var e)){item=e.Value;return true;}item=default!;return false;}
   public override ValueTask<bool> WaitToReadAsync(CancellationToken ct=default)=>reader.WaitToReadAsync(ct);
  }
  private sealed class OwnedWriter(ChannelWriter<Envelope<T>> writer):ChannelWriter<T>
  {
   public override bool TryComplete(Exception? error=null)=>writer.TryComplete(error);
   public override bool TryWrite(T item){var e=new Envelope<T>(item,NatsBufferOwnership.Enter("queued-item"));try{if(writer.TryWrite(e))return true;e.Release();return false;}catch{e.Release();throw;}}
   public override ValueTask<bool> WaitToWriteAsync(CancellationToken ct=default)=>writer.WaitToWriteAsync(ct);
   public override async ValueTask WriteAsync(T item,CancellationToken ct=default){ct.ThrowIfCancellationRequested();var e=new Envelope<T>(item,await NatsBufferOwnership.EnterAsync("queued-item",ct).ConfigureAwait(false));try{await writer.WriteAsync(e,ct).ConfigureAwait(false);}catch{e.Release();throw;}}
  }
 }
}
