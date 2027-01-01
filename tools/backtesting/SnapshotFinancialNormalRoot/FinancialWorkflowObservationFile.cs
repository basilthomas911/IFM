using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Streams diagnostic facts without retaining an extra whole encoded group.
/// The final create-new name is published only after successful bounded durable output.</summary>
internal static class FinancialWorkflowObservationFile
{
 internal static async Task WriteAsync(string path,object value,int maximumBytes,CancellationToken token)
 {
  if(maximumBytes is <1 or >33554432)throw new InvalidDataException("FINANCIAL.OBSERVATION.EXPLICIT_BYTE_BOUND_REQUIRED");
  if(File.Exists(path))throw new IOException("FINANCIAL.OBSERVATION.CREATE_NEW_REQUIRED");
  var temporary=path+"."+Guid.NewGuid().ToString("N")+".partial";
  try
  {
   await using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,16384,true))
   {
    await using var bounded=new BoundedOutput(file,maximumBytes);
    await JsonSerializer.SerializeAsync(bounded,value,EsDailySnapshotJson.CreateOptions(),token).ConfigureAwait(false);
    await file.FlushAsync(token).ConfigureAwait(false);file.Flush(true);
   }
   token.ThrowIfCancellationRequested();File.Move(temporary,path,false);
  }
  finally{if(File.Exists(temporary))File.Delete(temporary);}
 }

 sealed class BoundedOutput(Stream target,int maximum):Stream
 {
  long written;
  void Require(int count){if(count>maximum-written)throw new InvalidDataException("FINANCIAL.OBSERVATION.RECEIPT_BYTE_BOUND");}
  public override void Write(byte[] buffer,int offset,int count){Require(count);target.Write(buffer,offset,count);written+=count;}
  public override void Write(ReadOnlySpan<byte> buffer){Require(buffer.Length);target.Write(buffer);written+=buffer.Length;}
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken token=default)
  {Require(buffer.Length);await target.WriteAsync(buffer,token).ConfigureAwait(false);written+=buffer.Length;}
  public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken token)=>WriteAsync(buffer.AsMemory(offset,count),token).AsTask();
  public override void Flush()=>target.Flush();
  public override Task FlushAsync(CancellationToken token)=>target.FlushAsync(token);
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;
  public override long Length=>written;public override long Position{get=>written;set=>throw new NotSupportedException();}
  public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();
  public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();
  public override void SetLength(long v)=>throw new NotSupportedException();
 }
}
