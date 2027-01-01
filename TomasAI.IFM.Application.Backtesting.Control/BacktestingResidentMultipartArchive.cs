using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Cold overflow representation only. Each part is unchanged ordinary batch JSON.</summary>
internal static class BacktestingResidentMultipartArchive
{
 internal const string Schema="IFM.ResidentReplayResult.Manifest.v2";
 internal const int MaximumParts=4096,MaximumManifestBytes=2*1024*1024;
 internal const long MaximumPartExpandedBytes=32L*1024*1024,HistoricalExpandedBytes=512L*1024*1024,MaximumExpandedBytes=1024L*1024*1024;
 internal static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 internal sealed record Part(long Sequence,string File,string Sha256,long StoredBytes,string ExpandedSha256,long ExpandedBytes,int Snapshots,int Decisions,Guid CaptureGroupId=default);
 internal sealed record Manifest(string Schema,BacktestingResidentSaveSnapshot Snapshot,Guid SourceEpoch,ImmutableArray<Part> Parts,long ExpandedBytes)
 {public long ExpandedByteLimit{get;init;}=HistoricalExpandedBytes;}
 internal static void RequireExpandedBudget(long declared,long actual)
 {if(declared<1||declared>MaximumExpandedBytes||actual<0||actual>declared)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_EXPANDED_LIMIT");}
 internal static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 internal static string Target(string directory,Guid run,long generation)=>Path.Combine(directory,run.ToString("N"),generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
 internal static async Task<BacktestingResidentSavedArtifact> SaveAsync(string directory,BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {
  var view=snapshot.RuntimeView??throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_TYPED_REQUIRED");
  if(view.RunId!=snapshot.Run.RunId||view.Generation!=snapshot.Run.Generation||view.SourceEpoch==Guid.Empty||view.Batches.Length>MaximumParts)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SCOPE_OR_PART_LIMIT");
  RequireHeader(snapshot,view.SourceEpoch);
  token.ThrowIfCancellationRequested();var target=Target(directory,view.RunId,view.Generation);Directory.CreateDirectory(target);
  var staging=Path.Combine(target,Guid.NewGuid().ToString("N")+".archive-writing");Directory.CreateDirectory(staging);
  try
  {
   long stored=0,expanded=0;var parts=ImmutableArray.CreateBuilder<Part>(view.Batches.Length);var groups=new HashSet<string>(StringComparer.Ordinal);
   foreach(var source in view.Batches)
   {
    token.ThrowIfCancellationRequested();if(source.Sequence!=parts.Count+1)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SEQUENCE_INVALID");
    var name=source.Sequence.ToString("D8",System.Globalization.CultureInfo.InvariantCulture)+".json.gz";
    long partExpanded;string expandedHash;long partStored;string storedHash;
    await using(var file=new FileStream(Path.Combine(staging,name),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
    using(var destination=new HashingWriteStream(file,BacktestingResidentResultsFileStore.MaximumArtifactBytes-stored,"BACKTEST.RESIDENT.ARCHIVE_STORED_LIMIT",token))
    {
     using(var gzip=new GZipStream(destination,CompressionLevel.Optimal,true))
     using(var raw=new HashingWriteStream(gzip,Math.Min(MaximumPartExpandedBytes,MaximumExpandedBytes-expanded),expanded+MaximumPartExpandedBytes>MaximumExpandedBytes?"BACKTEST.RESIDENT.ARCHIVE_EXPANDED_LIMIT":"BACKTEST.RESIDENT.ARCHIVE_PART_LIMIT",token))
     {
      var batch=BacktestingResidentRuntimeExport.UncachedBatch(source);RequireScopedBatch(batch,source.Sequence,view.RunId,view.SourceEpoch,source.Result.Group.GroupId,groups);
      using(var writer=new Utf8JsonWriter(raw,new(){Encoder=Json.Encoder,MaxDepth=Json.MaxDepth,Indented=Json.WriteIndented}))
      {JsonSerializer.Serialize(writer,batch,Json);writer.Flush();}
      partExpanded=raw.Length;expandedHash=raw.CompleteHash();
     }
     await file.FlushAsync(token).ConfigureAwait(false);file.Flush(true);partStored=destination.Length;storedHash=destination.CompleteHash();
    }
    stored=checked(stored+partStored);expanded=checked(expanded+partExpanded);
    parts.Add(new(source.Sequence,name,storedHash,partStored,expandedHash,partExpanded,source.Result.SnapshotCount,source.Result.DecisionCount,source.Result.Group.GroupId));
   }
   var header=snapshot with{View=BacktestingResidentRuntimeExport.StreamingView(view),RuntimeView=null};
   var manifest=new Manifest(Schema,header,view.SourceEpoch,parts.MoveToImmutable(),expanded){ExpandedByteLimit=MaximumExpandedBytes};var bytes=JsonSerializer.SerializeToUtf8Bytes(manifest,Json);
   if(bytes.Length>MaximumManifestBytes||bytes.LongLength>BacktestingResidentResultsFileStore.MaximumArtifactBytes-stored)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_STORED_LIMIT");
   var hash=Hash(bytes);var artifact=new BacktestingResidentSavedArtifact(hash,stored+bytes.LongLength,hash);
   await using(var file=new FileStream(Path.Combine(staging,"manifest.json"),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous))
   {await file.WriteAsync(bytes,token).ConfigureAwait(false);await file.FlushAsync(token).ConfigureAwait(false);file.Flush(true);}
   // Read every compressed part before publication, with the same public reader's bounds and hashes.
   await ReadDirectoryAsync(staging,view.RunId,view.Generation,artifact,static(_,_)=>ValueTask.CompletedTask,token).ConfigureAwait(false);
   token.ThrowIfCancellationRequested();var final=Path.Combine(target,hash+".archive");
   if(Directory.Exists(final))await ReadDirectoryAsync(final,view.RunId,view.Generation,artifact,static(_,_)=>ValueTask.CompletedTask,token).ConfigureAwait(false);
   else try{Directory.Move(staging,final);}catch(IOException)when(Directory.Exists(final))
   {await ReadDirectoryAsync(final,view.RunId,view.Generation,artifact,static(_,_)=>ValueTask.CompletedTask,token).ConfigureAwait(false);}
   return artifact;
  }
  finally
  {
   // This unique staging directory has no descendants: never recursively delete other results.
   if(Directory.Exists(staging)){foreach(var file in Directory.EnumerateFiles(staging))File.Delete(file);Directory.Delete(staging);}
  }
 }
 internal static void RequireBatch(BacktestingResidentResultBatch batch,long sequence)
 {
  if(batch.Sequence!=sequence||batch.Snapshots.IsDefault||batch.Routing is null&&batch.Snapshots.IsEmpty||batch.Snapshots.Length>4||batch.Decisions.IsDefault||batch.DecisionSequenceVersion is not(1 or 2)||batch.Decisions.Length<batch.Snapshots.Length||batch.Decisions.Length>batch.Snapshots.Length*5)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_INVALID");
  if(batch.Routing is{} route&&(route.Result.Kind==EsDailyRouteKind.None||route.GroupId==Guid.Empty||route.OriginalTriggerId==Guid.Empty&&route.Result.Kind!=EsDailyRouteKind.Error||batch.Snapshots.Length!=(route.Result.IsSelected?1:0)||route.Result.IsSelected&&batch.Snapshots[0].Identity.StrategyCode!=route.Result.Strategy))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_ROUTING_INVALID");
  if(batch.WorkflowFailures is null||batch.WorkflowFailures.Keys.Any(key=>!batch.Snapshots.Any(s=>s.Identity.SnapshotId==key))||batch.DecisionSequenceVersion==1&&batch.WorkflowFailures.Count!=0)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_FAILURE_SCOPE_INVALID");
  foreach(var snapshot in batch.Snapshots)if(!EsDailyProcessedDecisionSequence.Valid(batch.Decisions.Where(d=>d.Identity==snapshot.Identity).ToArray(),legacyFiveSlots:batch.DecisionSequenceVersion==1,workflowFailure:batch.WorkflowFailures.GetValueOrDefault(snapshot.Identity.SnapshotId)))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_PROCESSED_PREFIX_INVALID");
 }
 internal static void RequireHeader(BacktestingResidentSaveSnapshot snapshot,Guid epoch)
 {
  if(snapshot.FinancialStatus is{} f&&(f.RunId!=snapshot.Run.RunId||f.SourceEpoch!=epoch)||snapshot.AuditStatus is{} a&&(a.RunId!=snapshot.Run.RunId||a.SourceEpoch!=epoch)||snapshot.FinancialView is{} v&&(v.RunId!=snapshot.Run.RunId||v.SourceEpoch!=epoch))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_HEADER_SCOPE_INVALID");
 }
 internal static void RequireScopedBatch(BacktestingResidentResultBatch batch,long sequence,Guid run,Guid epoch,Guid captureGroup,HashSet<string> groups)
 {
  RequireBatch(batch,sequence);
  if(batch.Routing is{} routing){
   if(routing.EvaluationScopeId!="Resident/"+run.ToString("N")&&routing.EvaluationScopeId!=run.ToString("D")||!Guid.TryParse(routing.SourceEpoch,out var re)||re!=epoch||captureGroup!=routing.GroupId)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_ROUTING_SCOPE_INVALID");
   if(routing.IsVisibleException){if(!groups.Add(routing.GroupId.ToString("D")))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_SCOPE_INVALID");return;}
  }
  if(batch.Routing is null&&batch.Snapshots.Length!=4)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_INVALID");var first=batch.Snapshots[0].Identity;var scope=first.EvaluationScopeId;
  if(scope!="Resident/"+run.ToString("N")&&scope!=run.ToString("D")||!groups.Add(first.GroupId))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_SCOPE_INVALID");
  var snapshots=new Dictionary<string,EsDailyStrategySnapshot>(StringComparer.Ordinal);var strategies=new HashSet<EsDailyStrategyCode>();var evaluations=new HashSet<string>(StringComparer.Ordinal);var limits=new EsDailyCanonicalLimits(128,1048576,100000);
  foreach(var snapshot in batch.Snapshots)
  {
   var id=snapshot.Identity;
   if(id.EvaluationScopeId!=scope||id.Namespace!=first.Namespace||id.GroupId!=first.GroupId||id.OriginalTriggerId!=first.OriginalTriggerId||!Guid.TryParse(snapshot.ObservationCut.Value?.SourceEpoch.Value,out var observed)||observed!=epoch||!snapshots.TryAdd(id.SnapshotId,snapshot)||!strategies.Add(id.StrategyCode)||!evaluations.Add(id.EvaluationId)||id.SnapshotId!=EsDailyCanonicalIdentity.SnapshotId(id.Namespace,scope,id.OriginalTriggerId,id.StrategyCode.ToString(),limits)||id.EvaluationId!=EsDailyCanonicalIdentity.EvaluationId(id.Namespace,scope,id.OriginalTriggerId,id.StrategyCode.ToString(),limits)||id.GroupId!=EsDailyCanonicalIdentity.GroupId(id.Namespace,scope,id.OriginalTriggerId,limits)||!EsDailyContractStructure.ValidateSnapshot(snapshot,limits).IsEmpty||EsDailySnapshotWire.Hash(snapshot,limits)!=snapshot.SnapshotHash)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SNAPSHOT_SCOPE_INVALID");
  }
  var slots=new HashSet<(string,EsDailyOperator)>();var decisions=new HashSet<string>(StringComparer.Ordinal);
  foreach(var decision in batch.Decisions)
   if(!snapshots.TryGetValue(decision.Identity.SnapshotId,out var snapshot)||decision.Identity!=snapshot.Identity||decision.SnapshotHash!=snapshot.SnapshotHash||!Enum.IsDefined(decision.Operator)||!slots.Add((decision.Identity.SnapshotId,decision.Operator))||!decisions.Add(decision.DecisionId)||!EsDailyContractStructure.ValidateTerminalResult(decision,limits).IsEmpty)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_DECISION_SCOPE_INVALID");
  if(batch.FinancialHandoff is{} handoff&&(captureGroup==Guid.Empty||handoff.GroupId!=captureGroup))throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_HANDOFF_SCOPE_INVALID");
 }
 internal static async Task<BacktestingResidentSaveSnapshot> ReadDirectoryAsync(string directory,Guid run,long generation,BacktestingResidentSavedArtifact artifact,Func<BacktestingResidentResultBatch,CancellationToken,ValueTask> receive,CancellationToken token)
 {
  var manifestPath=Path.Combine(directory,"manifest.json");
  var bytes=await ReadBoundedAsync(manifestPath,MaximumManifestBytes,token).ConfigureAwait(false);
  if(Hash(bytes)!=artifact.Sha256||artifact.Revision!=artifact.Sha256)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_MANIFEST_CHANGED");
  var manifest=JsonSerializer.Deserialize<Manifest>(bytes,Json)??throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_MANIFEST_INVALID");
  RequireExpandedBudget(manifest.ExpandedByteLimit,manifest.ExpandedBytes);
  if(manifest.Schema!=Schema||manifest.Snapshot.Run.RunId!=run||manifest.Snapshot.Run.Generation!=generation||manifest.Snapshot.View is not{} view||view.RunId!=run||view.Generation!=generation||view.SourceEpoch!=manifest.SourceEpoch||manifest.SourceEpoch==Guid.Empty||!view.Batches.IsEmpty||manifest.Parts.IsDefault||manifest.Parts.Length>MaximumParts||manifest.ExpandedBytes<0||manifest.ExpandedBytes>MaximumExpandedBytes)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SCOPE_OR_PART_LIMIT");
  RequireHeader(manifest.Snapshot,manifest.SourceEpoch);var groups=new HashSet<string>(StringComparer.Ordinal);
  long stored=bytes.Length,expanded=0;
  // Validate the complete manifest budget before opening any parts.
  for(var i=0;i<manifest.Parts.Length;i++)
  {
   var p=manifest.Parts[i];if(p.Sequence!=i+1||p.File!=(i+1).ToString("D8",System.Globalization.CultureInfo.InvariantCulture)+".json.gz"||!ValidHash(p.Sha256)||!ValidHash(p.ExpandedSha256)||p.StoredBytes<1||p.ExpandedBytes<1||p.ExpandedBytes>MaximumPartExpandedBytes||p.StoredBytes>BacktestingResidentResultsFileStore.MaximumArtifactBytes-stored||p.ExpandedBytes>manifest.ExpandedByteLimit-expanded||p.Snapshots is<0 or>4||p.Decisions<p.Snapshots||p.Decisions>p.Snapshots*5)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_PART_INVALID");
   stored+=p.StoredBytes;expanded+=p.ExpandedBytes;
  }
  if(stored!=artifact.Bytes||stored>BacktestingResidentResultsFileStore.MaximumArtifactBytes||expanded!=manifest.ExpandedBytes)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BUDGET_MISMATCH");
  if(Directory.EnumerateFiles(directory).Take(MaximumParts+2).Count()!=manifest.Parts.Length+1||Directory.EnumerateDirectories(directory).Any())throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_EXTRA_FILES");
  foreach(var part in manifest.Parts)
  {
   token.ThrowIfCancellationRequested();
   await using var file=new FileStream(Path.Combine(directory,part.File),FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
   if(file.Length!=part.StoredBytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file,token).ConfigureAwait(false))!=part.Sha256)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_PART_CHANGED");
   file.Position=0;using var gzip=new GZipStream(file,CompressionMode.Decompress,true);
   using var raw=new HashingReadStream(gzip,part.ExpandedBytes,token);
   var batch=await JsonSerializer.DeserializeAsync<BacktestingResidentResultBatch>(raw,Json,token).ConfigureAwait(false)??throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_INVALID");
   if(raw.Length!=part.ExpandedBytes||raw.CompleteHash()!=part.ExpandedSha256)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_EXPANDED_CHANGED");
   RequireScopedBatch(batch,part.Sequence,run,manifest.SourceEpoch,part.CaptureGroupId,groups);if(batch.Snapshots.Length!=part.Snapshots||batch.Decisions.Length!=part.Decisions)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_BATCH_INVALID");
   await receive(batch,token).ConfigureAwait(false);
  }
  return manifest.Snapshot;
 }
 internal static bool ValidHash(string value)=>value is{Length:64}&&value.All(char.IsAsciiHexDigitLower);
 internal static async Task<byte[]> ReadBoundedAsync(string path,int maximum,CancellationToken token)
 {
  await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
  if(file.Length is<1||file.Length>maximum)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_FILE_BOUND");
  var bytes=new byte[checked((int)file.Length)];await file.ReadExactlyAsync(bytes,token).ConfigureAwait(false);return bytes;
 }
 sealed class HashingWriteStream(Stream inner,long maximum,string code,CancellationToken token):Stream
 {
  readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long length;
  public string CompleteHash()=>Convert.ToHexStringLower(hash.GetHashAndReset());
  public override void Write(byte[] b,int o,int n)=>Write(b.AsSpan(o,n));
  public override void Write(ReadOnlySpan<byte>b){token.ThrowIfCancellationRequested();if(b.Length>maximum-length)throw new InvalidDataException(code);inner.Write(b);hash.AppendData(b);length+=b.Length;}
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>length;public override long Position{get=>length;set=>throw new NotSupportedException();}public override void Flush()=>inner.Flush();public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)hash.Dispose();base.Dispose(disposing);}
 }
 sealed class HashingReadStream(Stream inner,long maximum,CancellationToken token):Stream
 {
  readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long length;
  void Accept(ReadOnlySpan<byte>b){if(b.Length>maximum-length)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_EXPANDED_LIMIT");hash.AppendData(b);length+=b.Length;}
  public string CompleteHash()=>Convert.ToHexStringLower(hash.GetHashAndReset());
  public override int Read(byte[] b,int o,int n){token.ThrowIfCancellationRequested();var count=inner.Read(b,o,n);Accept(b.AsSpan(o,count));return count;}
  public override int Read(Span<byte>b){token.ThrowIfCancellationRequested();var count=inner.Read(b);Accept(b[..count]);return count;}
  public override async ValueTask<int> ReadAsync(Memory<byte>b,CancellationToken cancellation=default){token.ThrowIfCancellationRequested();var count=await inner.ReadAsync(b,cancellation).ConfigureAwait(false);Accept(b.Span[..count]);return count;}
  public override Task<int> ReadAsync(byte[]b,int o,int n,CancellationToken cancellation)=>ReadAsync(b.AsMemory(o,n),cancellation).AsTask();
  public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>length;public override long Position{get=>length;set=>throw new NotSupportedException();}public override void Flush(){}public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)hash.Dispose();base.Dispose(disposing);}
 }
}

/// <summary>Read legacy JSON or the bounded v2 manifest one original batch at a time.</summary>
public static class BacktestingResidentArchiveReader
{
 sealed record Envelope(string Schema,bool FinancialExecutionEnabled,BacktestingResidentSaveSnapshot Snapshot);
 public static async Task<BacktestingResidentSaveSnapshot> ReadAsync(string directory,Guid run,long generation,BacktestingResidentSavedArtifact artifact,Func<BacktestingResidentResultBatch,CancellationToken,ValueTask> receive,CancellationToken token=default)
 {
  if(!Path.IsPathFullyQualified(directory)||run==Guid.Empty||generation<1||!BacktestingResidentMultipartArchive.ValidHash(artifact.Revision)||artifact.Revision!=artifact.Sha256||artifact.Bytes is<1||artifact.Bytes>BacktestingResidentResultsFileStore.MaximumArtifactBytes)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SCOPE_INVALID");
  ArgumentNullException.ThrowIfNull(receive);var target=BacktestingResidentMultipartArchive.Target(directory,run,generation);var legacy=Path.Combine(target,artifact.Revision+".json");
  if(!File.Exists(legacy))return await BacktestingResidentMultipartArchive.ReadDirectoryAsync(Path.Combine(target,artifact.Revision+".archive"),run,generation,artifact,receive,token).ConfigureAwait(false);
  var bytes=await BacktestingResidentMultipartArchive.ReadBoundedAsync(legacy,checked((int)BacktestingResidentResultsFileStore.MaximumArtifactBytes),token).ConfigureAwait(false);
  if(bytes.LongLength!=artifact.Bytes||BacktestingResidentMultipartArchive.Hash(bytes)!=artifact.Sha256)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_MANIFEST_CHANGED");
  var envelope=JsonSerializer.Deserialize<Envelope>(bytes,BacktestingResidentMultipartArchive.Json)??throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_MANIFEST_INVALID");var snapshot=envelope.Snapshot;
  if(envelope.Schema!="IFM.ResidentReplayResult.v1"||snapshot.Run.RunId!=run||snapshot.Run.Generation!=generation)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SCOPE_INVALID");
  if(snapshot.View is{} view){if(view.RunId!=run||view.Generation!=generation||view.SourceEpoch==Guid.Empty||view.Batches.Length>BacktestingResidentMultipartArchive.MaximumParts)throw new InvalidDataException("BACKTEST.RESIDENT.ARCHIVE_SCOPE_INVALID");BacktestingResidentMultipartArchive.RequireHeader(snapshot,view.SourceEpoch);long sequence=0;foreach(var batch in view.Batches){token.ThrowIfCancellationRequested();BacktestingResidentMultipartArchive.RequireBatch(batch,++sequence);await receive(batch,token).ConfigureAwait(false);}}
  return snapshot with{View=snapshot.View is{} v?v with{Batches=[]}:null};
 }
}
