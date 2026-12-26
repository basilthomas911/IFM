using System.IO.Compression;
using System.Text.Json;

/// <summary>Lossless research trace storage only; never participates in strategy decisions.</summary>
internal static class ResearchTraceStorage
{
 public const string FileName="workflow.ndjson.gz";
 public const long MinimumFreeBytes=50L*1024*1024*1024;
 public static void CheckSpace(string directory){var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!);if(drive.AvailableFreeSpace<MinimumFreeBytes)throw new IOException("RESEARCH.STORAGE.HEADROOM: at least50GiB free required; preserve partial output.");}
 public static void CheckFullCorpusRoot(string directory){var full=Path.GetFullPath(directory);var allowed=Path.GetFullPath("D:/IFM-Research/codex-runs/");if(!full.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||full.TrimEnd(Path.DirectorySeparatorChar)==allowed.TrimEnd(Path.DirectorySeparatorChar))throw new IOException("RESEARCH.STORAGE.ISOLATION: full corpus requires a fresh child of D:/IFM-Research/codex-runs/.");CheckSpace(full);}
 public static StreamWriter Create(string directory)=>new(new CountedWriteStream(new GZipStream(new FileStream(Path.Combine(directory,FileName),FileMode.CreateNew,FileAccess.Write,FileShare.Read,1<<20),CompressionLevel.Fastest)),new System.Text.UTF8Encoding(false));
 public static void RecordIncomplete(string directory){var metadata=Path.Combine(directory,"trace-format.json");if(File.Exists(metadata))return;File.WriteAllBytes(metadata,JsonSerializer.SerializeToUtf8Bytes(new{Contract="ResearchTrace.LosslessGzipUtf8Ndjson.v1",FileName,Compression="gzip",Level="Fastest",PartialTrace=true,Complete=false,FooterSealed=false,Status="InterruptedOrFailedBeforeSuccessfulSeal; original partial bytes retained; later disposal may finalize prefix only"}));}
 public static long Seal(StreamWriter writer,string directory){writer.Flush();var bytes=writer.BaseStream.Position;writer.Dispose();File.WriteAllBytes(Path.Combine(directory,"trace-format.json"),JsonSerializer.SerializeToUtf8Bytes(new{Contract="ResearchTrace.LosslessGzipUtf8Ndjson.v1",FileName,Compression="gzip",Level="Fastest",UncompressedBytes=bytes,CompressedBytes=new FileInfo(Path.Combine(directory,FileName)).Length,FooterSealed=true,MinimumFreeBytes}));return bytes;}
 sealed class CountedWriteStream(Stream destination):Stream
 {
  long count;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>count;public override long Position{get=>count;set=>throw new NotSupportedException();}public override void Flush()=>destination.Flush();public override Task FlushAsync(CancellationToken token)=>destination.FlushAsync(token);public override void Write(byte[] b,int o,int n){destination.Write(b,o,n);count+=n;}public override void Write(ReadOnlySpan<byte>b){destination.Write(b);count+=b.Length;}public override async ValueTask WriteAsync(ReadOnlyMemory<byte>b,CancellationToken token=default){await destination.WriteAsync(b,token);count+=b.Length;}public override Task WriteAsync(byte[]b,int o,int n,CancellationToken token)=>WriteAsync(b.AsMemory(o,n),token).AsTask();protected override void Dispose(bool disposing){if(disposing)destination.Dispose();base.Dispose(disposing);}public override int Read(byte[]b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
 }
}
