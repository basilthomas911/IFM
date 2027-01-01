using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Explicit cold export, independently bounded from retained runtime references.</summary>
public sealed class BacktestingResidentResultsFileStore(string directory):IBacktestingResidentResultStore,IBacktestingResidentExportStore
{
 public const long MaximumArtifactBytes=64L*1024*1024;
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 public async Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {
  try{return await SaveLegacyAsync(snapshot,token).ConfigureAwait(false);}
  catch(InvalidDataException error)when(snapshot.RuntimeView is not null&&error.Message=="BACKTEST.RESIDENT.SAVE_BYTE_LIMIT")
  {return await BacktestingResidentMultipartArchive.SaveAsync(directory,snapshot,token).ConfigureAwait(false);}
 }
 async Task<BacktestingResidentSavedArtifact> SaveLegacyAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {
  if(!Path.IsPathFullyQualified(directory)||!snapshot.Run.IsTerminal||snapshot.Run.RunId==Guid.Empty||snapshot.Run.Generation<1||snapshot.ExecutionOutcome is not("Completed" or "Cancelled" or "Failed"))throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_SCOPE_INVALID");
  token.ThrowIfCancellationRequested();var options=Json;
  if(snapshot.RuntimeView is{} typed)
  {snapshot=snapshot with{View=BacktestingResidentRuntimeExport.StreamingView(typed)};options=new(Json);options.Converters.Insert(0,BacktestingResidentRuntimeExport.StreamingConverter(typed,token));}
  var target=Path.Combine(directory,snapshot.Run.RunId.ToString("N"),snapshot.Run.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
  Directory.CreateDirectory(target);var temporary=Path.Combine(target,Guid.NewGuid().ToString("N")+".writing");
  try
  {
   string hash;long length;
   await using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
   using(var bytes=new BoundedResultStream(file,MaximumArtifactBytes,token))
   {
    var envelope=new{Schema="IFM.ResidentReplayResult.v1",FinancialExecutionEnabled=snapshot.FinancialStatus is not null,Snapshot=snapshot};
    if(snapshot.RuntimeView is not null)
    {
     // SerializeAsync would buffer the synchronous runtime converter's whole output.
     using var writer=new Utf8JsonWriter(bytes,new(){Indented=options.WriteIndented,Encoder=options.Encoder,MaxDepth=options.MaxDepth});
     JsonSerializer.Serialize(writer,envelope,options);writer.Flush();
    }
    else await JsonSerializer.SerializeAsync(bytes,envelope,options,token).ConfigureAwait(false);
    await file.FlushAsync(token).ConfigureAwait(false);file.Flush(true);length=bytes.Length;hash=bytes.CompleteHash();
   }
   token.ThrowIfCancellationRequested();var path=Path.Combine(target,hash+".json");
   if(File.Exists(path))await VerifyAsync(path,length,hash,token).ConfigureAwait(false);
   else try{File.Move(temporary,path,false);}
   catch(IOException)when(File.Exists(path)){await VerifyAsync(path,length,hash,token).ConfigureAwait(false);}
   return new(hash,length,hash);
  }
  finally{if(File.Exists(temporary))File.Delete(temporary);}
 }
 static async Task VerifyAsync(string path,long length,string hash,CancellationToken token)
 {
  await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
  if(file.Length!=length||file.Length>MaximumArtifactBytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file,token).ConfigureAwait(false))!=hash)throw new InvalidDataException("BACKTEST.RESULTS.IMMUTABLE_ARTIFACT_CHANGED");
 }
 sealed class BoundedResultStream(Stream inner,long maximum,CancellationToken token):Stream
 {
  readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long length;
  public string CompleteHash()=>Convert.ToHexStringLower(hash.GetHashAndReset());
  public override void Write(byte[] b,int o,int n)=>Write(b.AsSpan(o,n));
  public override void Write(ReadOnlySpan<byte> b){token.ThrowIfCancellationRequested();if(b.Length>maximum-length)throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_BYTE_LIMIT");inner.Write(b);hash.AppendData(b);length+=b.Length;}
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken cancellation=default){token.ThrowIfCancellationRequested();cancellation.ThrowIfCancellationRequested();if(b.Length>maximum-length)throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_BYTE_LIMIT");await inner.WriteAsync(b,cancellation).ConfigureAwait(false);hash.AppendData(b.Span);length+=b.Length;}
  public override Task WriteAsync(byte[] b,int o,int n,CancellationToken cancellation)=>WriteAsync(b.AsMemory(o,n),cancellation).AsTask();
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>length;public override long Position{get=>length;set=>throw new NotSupportedException();}public override void Flush()=>inner.Flush();public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)hash.Dispose();base.Dispose(disposing);}
 }
}
