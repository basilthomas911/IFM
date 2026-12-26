using NATS.Client.Core;
sealed class PauseSocketFactory(INatsSocketConnectionFactory inner,Action validateOwner):INatsSocketConnectionFactory
{
 TaskCompletionSource? paused;public void Pause()=>paused=new(TaskCreationOptions.RunContinuationsAsynchronously);public void Resume()=>Interlocked.Exchange(ref paused,null)?.TrySetResult();
 public async ValueTask<INatsSocketConnection> ConnectAsync(Uri uri,NatsOpts opts,CancellationToken ct){validateOwner();return new Connection(await inner.ConnectAsync(uri,opts,ct),this);}
 sealed class Connection(INatsSocketConnection inner,PauseSocketFactory owner):INatsSocketConnection
 {
  public async ValueTask<int> SendAsync(ReadOnlyMemory<byte> buffer){if(Volatile.Read(ref owner.paused) is {} p)await p.Task.WaitAsync(TimeSpan.FromSeconds(3));return await inner.SendAsync(buffer);}
  public ValueTask<int> ReceiveAsync(Memory<byte> buffer)=>inner.ReceiveAsync(buffer);public ValueTask DisposeAsync()=>inner.DisposeAsync();
 }
}
