using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
if(args.Length!=1)throw new ArgumentException("<explicit pinned history qualification configuration.json>");
var options=new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
var config=JsonSerializer.Deserialize<Configuration>(await File.ReadAllBytesAsync(args[0]),options)??throw new InvalidDataException("Explicit configuration required");
if(config.Version!=1||config.ExpectedSessions!=133||config.ExpectedOriginalRows!=58426824)throw new InvalidDataException("Exact selected Morning Bull history required");
foreach(var pin in new[]{config.OriginalManifest,config.Dr1Cache,config.CandidateCore})await Verify(pin);
if(Path.GetFullPath(typeof(EsDailyPreparedHistoryFixture).Assembly.Location)!=Path.GetFullPath(config.CandidateCore.Path))throw new InvalidDataException("Actual selected new reference Core pin required");
var output=Path.GetFullPath(config.OutputDirectory);var allowed=Path.GetFullPath("E:/IFM/Backtesting/prepared-history")+Path.DirectorySeparatorChar;
if(!output.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output)||File.Exists(output))throw new IOException("Never-used owned history output directory required");
var old=JsonSerializer.Deserialize<EsDailyPreparedHistoryData>(await File.ReadAllBytesAsync(config.Dr1Cache.Path),options)??throw new InvalidDataException("Original DR1 cache required");
var implementation=EsDailyPreparedHistoryFixture.ImplementationSha256();
if(old.HistoricalManifestSha256!=config.OriginalManifest.Sha256||old.ValueDate!=config.ValueDate||old.Entries.Length!=config.ExpectedSessions||old.OriginalRows!=config.ExpectedOriginalRows||old.ImplementationSha256==implementation)throw new InvalidDataException("Exact distinct new producer and unchanged source identities required");
using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(30));
var result=await EsDailyPreparedHistoryFixture.PrepareAsync(config.OriginalManifest.Path,config.OriginalManifest.Sha256,config.ValueDate,output,
 (n,total)=>{if(n%20==0||n==total)Console.WriteLine(JsonSerializer.Serialize(new{PreparedSessions=n,TotalSessions=total,NormalApplicationStarted=false}));},deadline.Token);
var fresh=JsonSerializer.Deserialize<EsDailyPreparedHistoryData>(await File.ReadAllBytesAsync(result.Path),options)??throw new InvalidDataException("New owning prepared cache missing");
var featuresEqual=fresh.FeaturesSha256==old.FeaturesSha256&&JsonSerializer.Serialize(fresh.Entries)==JsonSerializer.Serialize(old.Entries);
foreach(var pin in new[]{config.OriginalManifest,config.Dr1Cache,config.CandidateCore})await Verify(pin);
var evidence=new{Version=1,Scope="StandaloneFileOnlyNormalHistoryPreparation",NormalApplicationStarted=false,ServicesStarted=false,FinancialLifecycleExecuted=false,
 Status=featuresEqual?"Passed":"FeatureDifferenceRequiresReview",OriginalProducer=old.ImplementationSha256,NewProducer=fresh.ImplementationSha256,
 OriginalCache=config.Dr1Cache,NewCache=result,OldFeaturesSha256=old.FeaturesSha256,NewFeaturesSha256=fresh.FeaturesSha256,ExactFeatureEntriesEqual=featuresEqual,
 HistoricalManifest=config.OriginalManifest,CandidateCore=config.CandidateCore,FreshSessions=fresh.Entries.Length,FreshOriginalRows=fresh.OriginalRows,OriginalBytesUnchanged=true};
await File.WriteAllTextAsync(Path.Combine(output,"qualification.json"),JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine(JsonSerializer.Serialize(evidence));return featuresEqual?0:2;
static async Task Verify(PinnedFile p){if(!Path.IsPathFullyQualified(p.Path)||p.Bytes<1||p.Sha256.Length!=64)throw new InvalidDataException("Exact bounded source pin required");for(var part=Path.GetFullPath(p.Path);!string.IsNullOrEmpty(part);part=Path.GetDirectoryName(part))if((File.Exists(part)||Directory.Exists(part))&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked source forbidden");await using var file=new FileStream(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);if(file.Length!=p.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file))!=p.Sha256)throw new InvalidDataException("Source pin changed");}
record PinnedFile(string Path,long Bytes,string Sha256);
record Configuration(int Version,PinnedFile OriginalManifest,PinnedFile Dr1Cache,PinnedFile CandidateCore,DateOnly ValueDate,string OutputDirectory,int ExpectedSessions,long ExpectedOriginalRows);
