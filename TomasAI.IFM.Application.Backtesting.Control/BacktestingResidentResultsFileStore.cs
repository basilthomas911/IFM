using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Narrow resident envelope using the existing immutable atomic result-file mechanism.</summary>
public sealed class BacktestingResidentResultsFileStore(string directory):IBacktestingResidentResultStore
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 public async Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {
  if(!Path.IsPathFullyQualified(directory)||!snapshot.Run.IsTerminal||snapshot.Run.RunId==Guid.Empty||snapshot.Run.Generation<1||snapshot.ExecutionOutcome is not("Completed" or "Cancelled" or "Failed"))throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_SCOPE_INVALID");
  // Materialization happens only after Run joins and explicit Save is requested.
  var options=Json;
  if(snapshot.RuntimeView is{} typed)
  {
   snapshot=snapshot with{View=BacktestingResidentRuntimeExport.StreamingView(typed)};
   options=new(Json);options.Converters.Insert(0,BacktestingResidentRuntimeExport.StreamingConverter(typed,token));
  }
  const int maximum=BacktestingResidentSession.MaximumResultBytes+524288;
  using var bytes=new BoundedResultStream(maximum,(int)Math.Min(maximum,(snapshot.View?.Bytes??0)+524288));
  var envelope=new{Schema="IFM.ResidentReplayResult.v1",FinancialExecutionEnabled=false,Snapshot=snapshot};
  if(snapshot.RuntimeView is not null)
  {
   // A stream-backed writer is required: SerializeAsync buffers a synchronous converter's output.
   using var writer=new Utf8JsonWriter(bytes,new(){Indented=options.WriteIndented,Encoder=options.Encoder,MaxDepth=options.MaxDepth});
   JsonSerializer.Serialize(writer,envelope,options);writer.Flush();
  }
  else await JsonSerializer.SerializeAsync(bytes,envelope,options,token).ConfigureAwait(false);
  var data=bytes.ToArray();var hash=BacktestingResultsFileStore.Hash(data);var path=Path.Combine(directory,snapshot.Run.RunId.ToString("N"),snapshot.Run.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture),hash+".json");
  await BacktestingResultsFileStore.WriteOrVerify(path,data,token).ConfigureAwait(false);
  return new(hash,data.LongLength,hash);
 }
 sealed class BoundedResultStream(int maximum,int initial):Stream
 {
  readonly MemoryStream inner=new(initial);
  void Require(int n){if(n>maximum-inner.Length)throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_BYTE_LIMIT");var need=checked((int)inner.Length+n);if(need>inner.Capacity)inner.Capacity=Math.Min(maximum,Math.Max(need,inner.Capacity*2));}
  public byte[] ToArray()=>inner.ToArray();public override void Write(byte[] b,int o,int n){Require(n);inner.Write(b,o,n);}public override void Write(ReadOnlySpan<byte> b){Require(b.Length);inner.Write(b);}
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken token=default){token.ThrowIfCancellationRequested();Write(b.Span);return ValueTask.CompletedTask;}
  public override Task WriteAsync(byte[] b,int o,int n,CancellationToken token){token.ThrowIfCancellationRequested();Write(b,o,n);return Task.CompletedTask;}
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>inner.Length;public override long Position{get=>inner.Position;set=>throw new NotSupportedException();}public override void Flush(){}public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
 }
}
