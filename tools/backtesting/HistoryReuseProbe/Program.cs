using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
if(args.Length!=2)throw new ArgumentException("<new history qualification.json> <new evidence.json>");
var proof=JsonNode.Parse(await File.ReadAllBytesAsync(args[0]))!;var output=Path.GetFullPath(args[1]);if(File.Exists(output))throw new IOException("New evidence required");
if(proof["Status"]!.GetValue<string>()!="Passed"||!proof["ExactFeatureEntriesEqual"]!.GetValue<bool>())throw new InvalidDataException("New genuine history qualification required");
var cache=proof["NewCache"]!;var path=cache["Path"]!.GetValue<string>();var sha=cache["Sha256"]!.GetValue<string>();var bytes=cache["Bytes"]!.GetValue<long>();
var manifest=proof["HistoricalManifest"]!;var manifestPath=manifest["Path"]!.GetValue<string>();var manifestSha=manifest["Sha256"]!.GetValue<string>();
if(Hash(await File.ReadAllBytesAsync(path))!=sha||Hash(await File.ReadAllBytesAsync(manifestPath))!=manifestSha)throw new InvalidDataException("Qualified originals changed");
var core=proof["CandidateCore"]!;var actualCore=typeof(EsDailyPreparedHistoryFixture).Assembly.Location;
if(Hash(await File.ReadAllBytesAsync(actualCore))!=core["Sha256"]!.GetValue<string>())throw new InvalidDataException("Frozen new producer Core identity differs");
using var source=JsonDocument.Parse(await File.ReadAllBytesAsync(manifestPath));var calendar=new CmeFuturesMarketSessionCalendar();var runs=new List<object>();var scopes=new HashSet<Guid>();var commands=new HashSet<Guid>();
for(var attempt=0;attempt<2;attempt++)
{
 var scope=Guid.NewGuid();if(!scopes.Add(scope))throw new InvalidDataException("Scope reused");
 var fixture=EsDailyPreparedHistoryFixture.Load(path,bytes,sha,manifestSha,new(2026,11,4));var summaries=new List<object>();
 foreach(var row in source.RootElement.GetProperty("Entries").EnumerateArray())
 {
  var id=Guid.NewGuid();if(!commands.Add(id))throw new InvalidDataException("Command identity reused");
  var command=new ImportEsDailyArchiveSessionCommand{CommandId=id,EntityId=new(scope,DateOnly.ParseExact(row.GetProperty("Date").GetString()!,"yyyy-MM-dd"),row.GetProperty("Contract").GetString()!,"RawWithInitialBarCalibration.v1"),ManifestSha256=manifestSha,EntryKey=row.GetProperty("Key").GetString()!};
  var result=fixture.Read(command,row,calendar);
  if(result.Summary.CompletionEventId!=Guid.Empty||result.Summary.CompletionEventLogId!=0||result.Summary.CompletionStreamVersion!=0)throw new InvalidDataException("Cached owning financial/event identities leaked");
  summaries.Add(result.Summary);
 }
 var usage=fixture.Usage;if(usage.CacheHits!=133||usage.HistoricalCalculations!=0||!usage.OriginalFilesVerified)throw new InvalidDataException("Repeated normal cache usage differs");
 runs.Add(new{Attempt=attempt+1,FreshImportScope=scope,ImportedSessions=summaries.Count,Usage=usage,SummarySha256=Hash(JsonSerializer.SerializeToUtf8Bytes(summaries))});
}
if(Hash(await File.ReadAllBytesAsync(path))!=sha)throw new InvalidDataException("Cache mutated");
var report=new{Version=1,Status="Passed",Scope="TwoFileOnlyNormalCachedHistoryImports",Attempts=runs,DistinctImportScopes=scopes.Count,DistinctCommandIds=commands.Count,CachePath=path,CacheSha256=sha,CurrentImplementation=EsDailyPreparedHistoryFixture.ImplementationSha256(),CoreSha256=Hash(await File.ReadAllBytesAsync(actualCore)),CacheBytesUnchanged=true,NormalApplicationStarted=false,ServicesStarted=false,FinancialLifecycleExecuted=false,FinancialStateCreated=false};
await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,report,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}
Console.WriteLine(JsonSerializer.Serialize(new{Status="Passed",Attempts=2,CacheHitsPerAttempt=133,HistoricalRecalculations=0,DistinctImportScopes=scopes.Count,DistinctCommandIds=commands.Count,Evidence=output}));
static string Hash(byte[] data)=>Convert.ToHexStringLower(SHA256.HashData(data));
