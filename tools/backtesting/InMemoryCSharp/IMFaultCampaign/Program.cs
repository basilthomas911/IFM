using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if(args.Length!=2)throw new ArgumentException("Usage: IMFaultCampaign <independently-pinned-input-manifest.json> <new-result-directory>. Run only after root accepts IM04, IM05 and IM06.");
var whole=Stopwatch.StartNew();var manifestBytes=File.ReadAllBytes(args[0]);if(manifestBytes.Length>65536)throw new InvalidDataException("IM.CAMPAIGN.MANIFEST_BOUND");
var manifest=JsonSerializer.Deserialize<CampaignInputManifest>(manifestBytes,FaultScript.JsonOptions())??throw new InvalidDataException("IM.CAMPAIGN.NULL_MANIFEST");
if(manifest.Schema!="IFM.InMemoryCSharp.FaultCampaignInputs.v1")throw new InvalidDataException("IM.CAMPAIGN.MANIFEST_SCHEMA");
var catalog=JsonSerializer.Deserialize<CampaignCatalog>(CampaignPreparation.Read(manifest.Catalog),FaultScript.JsonOptions())??throw new InvalidDataException("IM.CAMPAIGN.NULL_CATALOG");
if(catalog.Schema!="IFM.InMemoryCSharp.FaultCatalogue.v1"||catalog.FinancialExecutionEnabled||catalog.Cases.IsDefaultOrEmpty||catalog.Cases.Length>16||catalog.Cases.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=catalog.Cases.Length||catalog.Cases.Any(c=>c.Name.Length is<1 or>96||!c.Name.All(x=>char.IsAsciiLetterOrDigit(x)||x is '.' or '_' or '-')||c.Kind is not("NoFault" or "MalformedLoad" or "Workflow")))throw new InvalidDataException("IM.CAMPAIGN.FINITE_NONFINANCIAL_CATALOG_REQUIRED");
foreach(var test in catalog.Cases)FaultScript.Validate(test.Script);
var output=Path.GetFullPath(args[1]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("A new result directory is required.");Directory.CreateDirectory(output);
using var lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(15));var prepared=await CampaignPreparation.PrepareAsync(manifest,lifetime.Token);var loadMilliseconds=whole.Elapsed.TotalMilliseconds;
var summaries=new List<object>();var passed=0;
foreach(var test in catalog.Cases)
{
 lifetime.Token.ThrowIfCancellationRequested();var result=await CampaignRunner.RunCaseAsync(prepared,manifest,test,lifetime.Token);
 var path=Path.Combine(output,test.Name+".json.gz");if(!Path.GetFullPath(path).StartsWith(output+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("IM.CAMPAIGN.RESULT_PATH_ESCAPE");
 await using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))await using(var bound=new CampaignEvidenceStream(file,16*1024*1024))await using(var gzip=new GZipStream(bound,CompressionLevel.Fastest,true))await JsonSerializer.SerializeAsync(gzip,result,EsDailySnapshotJson.CreateOptions(),lifetime.Token);
 if(result.TestVerdict=="Passed")passed++;
 summaries.Add(new{result.CaseName,result.ExecutionOutcome,result.TestVerdict,result.HandoffCalls,result.FinancialAdapterCalls,SnapshotCount=result.Snapshots.Length,DecisionCount=result.Decisions.Length,result.WallMilliseconds,Path=path,Faults=result.Faults.Select(f=>new{f.Name,f.Fired,f.ObservedOutcome,f.Verdict}),result.LoadFault});
 Console.WriteLine(JsonSerializer.Serialize(new{result.CaseName,result.ExecutionOutcome,result.TestVerdict,result.WallMilliseconds,FinancialExecutionEnabled=false}));
}
var summary=new{Schema="IFM.InMemoryCSharp.FaultCampaignResult.v1",Scope=catalog.Scope,FinancialExecutionEnabled=false,Total=catalog.Cases.Length,Passed=passed,Failed=catalog.Cases.Length-passed,SharedPreparationMilliseconds=loadMilliseconds,WallMilliseconds=whole.Elapsed.TotalMilliseconds,Cases=summaries};
await File.WriteAllTextAsync(Path.Combine(output,"summary.json"),JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}),lifetime.Token);
if(passed!=catalog.Cases.Length)Environment.ExitCode=1;

sealed class CampaignEvidenceStream(Stream target,long limit):Stream
{
 long count;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>count;public override long Position{get=>count;set=>throw new NotSupportedException();}
 void Check(int n){if(n>limit-count)throw new InvalidDataException("IM.CAMPAIGN.EVIDENCE_BOUND");count+=n;}
 public override void Write(byte[] b,int o,int n){Check(n);target.Write(b,o,n);}public override void Write(ReadOnlySpan<byte> b){Check(b.Length);target.Write(b);}public override async ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken ct=default){Check(b.Length);await target.WriteAsync(b,ct);}
 public override void Flush()=>target.Flush();public override Task FlushAsync(CancellationToken ct)=>target.FlushAsync(ct);public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
}
