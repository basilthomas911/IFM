using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseResources;
namespace Ifm.SnapshotDumpStageProbe;
public sealed record DumpCopyStages(long ReadCalls,long ReadBytes,long ReadNs,long WriteCalls,long WriteBytes,long WriteNs,long FenceCalls,long FenceNs,long FlushNs,long TotalNs,string? Failure);
public static class DumpStageCopy
{
 public static async Task<DumpCopyStages> MeasureAsync(Stream source,Stream target,Action freshFence,CancellationToken token)
 {
  var at=Stopwatch.GetTimestamp();long fences=0,fenceNs=0,flushNs=0;var reads=new MeasuredStream(source);var writes=new MeasuredStream(target);string? failure=null;
  void Fence(){var s=Stopwatch.GetTimestamp();try{freshFence();}finally{fences++;fenceNs+=Ns(s);}}
  try{await CaseDumpCapture.CopyAsync(reads,writes,Fence,token,536870912);Fence();var s=Stopwatch.GetTimestamp();try{await target.FlushAsync(token);if(target is FileStream f)f.Flush(true);}finally{flushNs=Ns(s);}Fence();}
  catch(Exception error){failure=error.ToString();}
  return new(reads.ReadCalls,reads.ReadBytes,reads.ReadNs,writes.WriteCalls,writes.WriteBytes,writes.WriteNs,fences,fenceNs,flushNs,Ns(at),failure);
 }
 public static long Ns(long start)=>checked(Stopwatch.GetElapsedTime(start).Ticks*100);
 sealed class MeasuredStream(Stream inner):Stream
 {
  public long ReadCalls,ReadBytes,ReadNs,WriteCalls,WriteBytes,WriteNs;
  public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){var s=Stopwatch.GetTimestamp();ReadCalls++;try{var n=await inner.ReadAsync(buffer,token);ReadBytes+=n;return n;}finally{ReadNs+=Ns(s);}}
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken token=default){var s=Stopwatch.GetTimestamp();WriteCalls++;try{await inner.WriteAsync(buffer,token);WriteBytes+=buffer.Length;}finally{WriteNs+=Ns(s);}}
  public override bool CanRead=>inner.CanRead;public override bool CanSeek=>false;public override bool CanWrite=>inner.CanWrite;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}public override void Flush()=>inner.Flush();public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
 }
}
