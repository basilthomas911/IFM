using System.Text.Json;
using System.Security.Cryptography;
using System.IO.Compression;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

var author=args.Length==4&&args[0]=="--prepare-publications";
if(!author&&args.Length is not(2 or 3))throw new ArgumentException("Usage: IMWaveRunner <case-directory> <new-output.json.gz> [frozen-profile]; or --prepare-publications <case-directory> <new-publications.json> <frozen-profile>");
var whole=System.Diagnostics.Stopwatch.StartNew();using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(120));
var outputPath=args[author?2:1];if(File.Exists(outputPath))throw new IOException("A new result path is required.");
var root=Path.GetFullPath(args[author?1:0]);var path=Path.Combine(root,"case.json");
InputPin Pin(string p,int max)=>new(p,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p))),max);
// CLI pins are explicitly recorded on this observation; independent expected results remain outside this runner.
var load=System.Diagnostics.Stopwatch.StartNew();using var profile=author||args.Length==3?new FrozenProfile(args[author?3:2],path):null;
var prepared=PreparedContextLoader.Load(profile?.CasePin??Pin(path,4*1024*1024),profile?.Input("complete-future-tape.json")??Pin(Path.Combine(root,"sources","complete-future-tape.json"),8*1024*1024),
    new Dictionary<string,InputPin>{{"Raw.DBN",profile?.Input("source.dbn")??Pin(Path.Combine(root,"sources","source.dbn"),1024*1024)},{"calibration.json",profile?.Input("calibration.json")??Pin(Path.Combine(root,"sources","calibration.json"),1024*1024)}},
    e=>e.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing snapshot"));
var wave=new PreparedWave(prepared);if(author){var pin=PreparedPublicationDataset.Author(wave,outputPath);Console.WriteLine(JsonSerializer.Serialize(pin));return;}load.Stop();var result=await new WaveRunner().RunAsync(wave,Guid.NewGuid(),token:budget.Token);
var options=EsDailySnapshotJson.CreateOptions();options.WriteIndented=false;
var output=new{Schema="IFM.InMemoryCSharp.NonfinancialWave.v1",IndependentProfileVerified=profile is not null,ProfileSha256=profile?.ProfileSha256,LoadMilliseconds=load.Elapsed.TotalMilliseconds,ContextBytes=prepared.LoadedBytes,CaseSha256=prepared.Inputs["case"].Sha256,SourceSha256=prepared.SourceSha256,Result=result};
await using(var target=new FileStream(outputPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
await using(var bounded=new EvidenceLimitStream(target,16*1024*1024))
await using(var gzip=new GZipStream(bounded,CompressionLevel.Fastest,true))
    await JsonSerializer.SerializeAsync(gzip,output,options,budget.Token);
whole.Stop();
budget.Token.ThrowIfCancellationRequested();if(whole.Elapsed>TimeSpan.FromSeconds(120))throw new TimeoutException("IM.CASE.DEADLINE_EXCEEDED");
Console.WriteLine(JsonSerializer.Serialize(new{result.RunId,result.SourceRows,result.ItiTriggers,result.PriceMilestoneTriggers,SnapshotCount=result.Snapshots.Length,DecisionCount=result.Decisions.Length,result.ExecutionOutcome,result.WallMilliseconds,LoadMilliseconds=load.Elapsed.TotalMilliseconds,CaseWallMilliseconds=whole.Elapsed.TotalMilliseconds,result.AllocatedBytes,EvidenceBytes=new FileInfo(outputPath).Length,ResultPath=outputPath}));

sealed class EvidenceLimitStream(Stream target,long maximum):Stream
{
    long written;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>written;public override long Position{get=>written;set=>throw new NotSupportedException();}
    public override void Write(byte[] b,int o,int n){Check(n);target.Write(b,o,n);}
    public override void Write(ReadOnlySpan<byte> b){Check(b.Length);target.Write(b);}
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken token=default){Check(b.Length);await target.WriteAsync(b,token);}
    void Check(int n){if(n>maximum-written)throw new InvalidDataException("IM.EVIDENCE.BYTE_LIMIT");written+=n;}
    public override void Flush()=>target.Flush();public override Task FlushAsync(CancellationToken token)=>target.FlushAsync(token);
    public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
}
