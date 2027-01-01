using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using TomasAI.IFM.Shared.Storage;

// Offline by default. No provider, actor, financial owner, schema creation or Scylla registration.
var parameters=new Dictionary<string,string>(StringComparer.Ordinal);bool apply=false;
for(var i=0;i<args.Length;i++)
{
    if(args[i]=="--apply"){apply=true;continue;}
    if(!args[i].StartsWith("--",StringComparison.Ordinal)||i+1>=args.Length)throw new ArgumentException("Expected --plan <file> --binary <file> --output <new-directory> [--connection-environment <name>] [--apply --approved-bundle-sha256 <hash>].");
    var key=args[i][2..];parameters.Add(key,args[++i]);
}
string Required(string key)=>parameters.TryGetValue(key,out var value)?value:throw new ArgumentException("Missing --"+key);
var json=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,WriteIndented=true,Converters={new JsonStringEnumConverter()}};
var plan=JsonSerializer.Deserialize<SeedPlan>(await File.ReadAllBytesAsync(Path.GetFullPath(Required("plan"))),json)??throw new InvalidDataException("Missing seed plan.");
plan.Validate();
var binary=Path.GetFullPath(Required("binary"));var output=Path.GetFullPath(Required("output"));
if(Directory.Exists(output))throw new IOException("Use a new output directory; prior evidence is immutable.");
Directory.CreateDirectory(output);
using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));var token=deadline.Token;
var decode=await SeedBinary.ReadAsync(binary,plan,token);
var calendar=new CmeFuturesMarketSessionCalendar(plan.Holidays,plan.EarlyCloses.ToDictionary(p=>DateOnly.ParseExact(p.Key,"yyyy-MM-dd",CultureInfo.InvariantCulture),p=>TimeOnly.ParseExact(p.Value,"HH:mm",CultureInfo.InvariantCulture)));
var validation=new FuturesTradeSessionBarReadModelValidationRules();
List<FuturesTradeSessionBarReadModel> bars=[];List<object> windows=[];var blocked=0;
foreach(var frame in plan.Frames)
{
    var selected=RsiHistoricalSeedWindowModel.Create(frame,plan.Count,plan.CutoffUtc,calendar);
    if(selected.Length!=plan.Count)throw new InvalidDataException("Incomplete normal calendar selection for "+frame);
    foreach(var window in selected)
    {
        if(window.StartUtc<plan.CoverageStartUtc||window.EndUtc>plan.CoverageExclusiveEndUtc)throw new InvalidDataException("A window exceeds original provider coverage.");
        var quiet=frame==TimeFrameType.Daily; // Existing NativeFuturesSeedReplay bootstrap recipe.
        List<HistoricalProviderRecord> source=[];var absent=0;
        for(var at=window.StartUtc;at<window.EndUtc;at=at.AddMinutes(1)){if(decode.Minutes.TryGetValue(at,out var minute))source.Add(minute);else absent++;}
        var ready=source.Count!=0&&(quiet||absent==0);
        windows.Add(new{TimeFrame=frame.ToString(),window.ValueDate,window.StartUtc,window.EndUtc,OriginalMinutes=source.Count,AbsentProviderMinutes=absent,AllowQuietMinutes=quiet,Ready=ready});
        if(!ready){blocked++;continue;}
        var bar=HistoricalMinuteSeedBarFactory.Create(plan.ContractId,frame,window,plan.CutoffUtc,source,quiet);
        if(validation.Execute(bar).Length!=0)throw new InvalidDataException("Normal seed validation rejected "+frame+" "+window.EndUtc.ToString("O"));
        bars.Add(bar);
    }
}
var payload=MessagePackBinarySerializer.Shared.Serialize(bars.ToArray())??throw new InvalidDataException("Seed encoding failed.");
var hash=Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
await using(var saved=new FileStream(Path.Combine(output,"indicator-seeds.msgpack"),FileMode.CreateNew,FileAccess.Write,FileShare.None)){await saved.WriteAsync(payload,token);await saved.FlushAsync(token);saved.Flush(true);}
var sourceVersion=DatabentoIndicatorSeedSourceVersion.Create(plan.ProviderSymbol,plan.Dataset);
if(apply&&(blocked!=0||!string.Equals(Required("approved-bundle-sha256"),hash,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Apply needs complete windows and the exact approved dry-run bundle hash.");
var persistence=apply||parameters.ContainsKey("connection-environment")?await SeedPersistence.RunAsync(bars.ToArray(),sourceVersion,calendar,Environment.GetEnvironmentVariable(Required("connection-environment"))??throw new InvalidOperationException("Explicit preparation connection unavailable."),apply,token):new PersistenceResult(null,0,0,0,0);
var receipt=new{Version="IFM.ES.OfflineIndicatorSeeds.v1",Mode=apply?"AppliedMissingOnly":persistence.Database is null?"OfflineDryRun":"ReadOnlyDatabaseInspection",plan.ContractId,plan.ProviderSymbol,SourceVersion=sourceVersion,plan.OriginalArchivePath,plan.OriginalArchiveSha256,plan.CoverageStartUtc,plan.CoverageExclusiveEndUtc,plan.CutoffUtc,DecodedRows=decode.Rows,SelectedMinutes=decode.Minutes.Count,PreparedBars=bars.Count,BlockedWindows=blocked,BinaryBundleSha256=hash,Persistence=persistence,Windows=windows,ProviderRequests=0,DevelopmentStarted=false,FinancialExecution=false};
await File.WriteAllTextAsync(Path.Combine(output,"preparation-receipt.json"),JsonSerializer.Serialize(receipt,json),token);
Console.WriteLine(JsonSerializer.Serialize(new{receipt.Mode,receipt.PreparedBars,receipt.BlockedWindows,receipt.SelectedMinutes,receipt.BinaryBundleSha256,receipt.Persistence}));
