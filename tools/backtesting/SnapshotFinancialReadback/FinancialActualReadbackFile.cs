using Ifm.SnapshotFinancialOwnedInvocation;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialReadback;
public static class FinancialActualReadbackFile
{
 public static async Task<WorkerPinnedFile> WriteAsync(string newPath,FinancialActualReadbackInputs inputs,FinancialActualReadbackAssessment assessment,FinancialActualReadbackLimits limits,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();limits.Require();if(File.Exists(newPath))throw new IOException("FINANCIAL.READBACK.NEW_ORIGINAL_REQUIRED");
  var derived=FinancialActualReadback.Assess(inputs,limits);if(!JsonSerializer.SerializeToUtf8Bytes(derived,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(assessment,WorkerV2Files.Json)))throw new InvalidDataException("FINANCIAL.READBACK.ASSESSMENT_NOT_DERIVED_FROM_ACTUAL_INPUTS");
  // Output and its final copy are bounded. System.Text.Json token buffers are additional
  // serializer-owned memory; this component does not claim a hard total-allocation bound.
  using var memory=new MemoryStream(checked((int)limits.MaximumReadbackBytes));using(var bounded=new LimitedWriteStream(memory,limits.MaximumReadbackBytes))
   await JsonSerializer.SerializeAsync(bounded,new{Contract=inputs.ActualDrainBoundary is null?"FinancialActualCutReadback.v1":"FinancialActualCutReadback.v2",Header=inputs.ActualDrainBoundary is {} drain?new FinancialReconciliationReadbackHeader("FinancialReconciliationReadbackHeader.v2",inputs.Subject,drain.EntrySeal,drain,assessment.RemainingPosition,assessment.FlatObserved,assessment.PendingObligations,assessment.UnconfirmedBrokerWrites,assessment.FinancialWritersJoined):null,Policy=FinancialActualReadbackLimits.PolicyId,Limits=limits,Inputs=inputs,Assessment=assessment,FinancialReadinessInferred=false,ExpectedTradeOrPnlInputsUsed=false},WorkerV2Files.Json,token).ConfigureAwait(false);
  var bytes=memory.ToArray();await using(var file=new FileStream(newPath,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.WriteThrough)){await file.WriteAsync(bytes,token).ConfigureAwait(false);await file.FlushAsync(token).ConfigureAwait(false);file.Flush(true);}
  return new(Path.GetFullPath(newPath),bytes.Length,WorkerV2Files.Hash(bytes));
 }
 sealed class LimitedWriteStream(Stream target,long limit):Stream
 {
  long written;
  void Require(int count){if(count<0||written>limit-count)throw new InvalidDataException("FINANCIAL.READBACK.SERIALIZED_BYTE_BOUND");written+=count;}
  public override void Write(byte[] buffer,int offset,int count){Require(count);target.Write(buffer,offset,count);}
  public override void Write(ReadOnlySpan<byte> buffer){Require(buffer.Length);target.Write(buffer);}
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken token=default){token.ThrowIfCancellationRequested();Require(buffer.Length);return target.WriteAsync(buffer,token);}
  public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken token){token.ThrowIfCancellationRequested();Require(count);return target.WriteAsync(buffer,offset,count,token);}
  public override void Flush()=>target.Flush();public override Task FlushAsync(CancellationToken token)=>target.FlushAsync(token);
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>written;public override long Position{get=>written;set=>throw new NotSupportedException();}public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
 }
}
