using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;
internal static class W10BoundedJson
{
 static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
 internal static byte[] Serialize(object? value,long maximum,AttemptSupervisor owner,string code)
 {
  try{using var stream=new BoundedStream(maximum);JsonSerializer.Serialize(stream,value,Json);return stream.Bytes();}
  catch(SupervisionException){owner.FailResource(code);throw new SupervisionException(code);}
 }
 sealed class BoundedStream:Stream
 {
  readonly long maximum;readonly MemoryStream inner;
  internal BoundedStream(long maximum){if(maximum is <1 or >int.MaxValue)throw new SupervisionException("SUPERVISION.RESPONSE_CAPACITY");this.maximum=maximum;inner=new((int)Math.Min(maximum,65536));}
  internal byte[] Bytes()=>inner.ToArray();
  public override void Write(ReadOnlySpan<byte> buffer){if(buffer.Length>maximum-inner.Length)throw new SupervisionException("SUPERVISION.SERIALIZED_BYTES");inner.Write(buffer);}
  public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default){cancellationToken.ThrowIfCancellationRequested();Write(buffer.Span);return ValueTask.CompletedTask;}
  public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken cancellationToken)=>WriteAsync(buffer.AsMemory(offset,count),cancellationToken).AsTask();
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>inner.Length;public override long Position{get=>inner.Length;set=>throw new NotSupportedException();}
  public override void Flush(){}public override Task FlushAsync(CancellationToken token)=>Task.CompletedTask;public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
  protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
 }
}
