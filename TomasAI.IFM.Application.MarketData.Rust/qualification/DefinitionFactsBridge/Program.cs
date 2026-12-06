using Microsoft.Extensions.Configuration;
using System.Reflection;
using System.Collections;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Application.MarketData.Rust.Host;
using TomasAI.IFM.Application.MarketData.Rust.Publication;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.QueryParameters;
var fixture=JsonDocument.Parse(await File.ReadAllTextAsync(args[0])).RootElement[0];
var model=MessagePackSerializer.Deserialize<FuturesOptionContractReadModel>(fixture.GetProperty("content").GetBytesFromBase64());
var count=100000;var duplicateCanonical=false;var overlap=false;var hold=false;object?[]? lastDefinitionQuery=null;var expiryReads=0;var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var securities=Proxy.Create<ISecuritiesDbContext>((method,input)=>method.Name switch{
    "GetOptionContractExpiriesAsync"=>ReadExpiries(),
    "GetFuturesOptionContractAsync"=>Task.FromResult<FuturesOptionContractReadModel?>(model with{ReviewState=ReferenceReviewState.Draft,MappingVersion=null}),
    "ReadPublishedOptionDefinitionsAsync"=>ReadRange(input),
    "GetCachedOptionContractDefinitionsAsync"=>ReadPartition(input),
    _=>throw new InvalidDataException("Unexpected storage operation: "+method.Name)
});
Task<IReadOnlyList<OptionContractExpiryReadModel>> ReadExpiries(){expiryReads++;return Task.FromResult<IReadOnlyList<OptionContractExpiryReadModel>>(overlap
    ?[new(){Symbol="ES",ContractId="ES20261218",ExpiryDate=new(2026,11,10)},new(){Symbol="ES",ContractId="ES20261218",ExpiryDate=new(2026,11,11)}]
    :[new(){Symbol="ES",ContractId="ES20261218",ExpiryDate=new(2026,11,10)}]);}
async Task<IReadOnlyList<CachedOptionContractDefinitionReadModel>> Read(object?[]? input){lastDefinitionQuery=input;if(hold){entered.TrySetResult();await release.Task;}return duplicateCanonical ? Enumerable.Repeat(new CachedOptionContractDefinitionReadModel{Definition=model},2).ToArray() : new Rows(overlap && input?[2] is DateOnly expiry && expiry.Day==11 ? model with{StrikePrice=model.StrikePrice+1}:model,count);}
Task<IReadOnlyList<CachedOptionContractDefinitionReadModel>> ReadPartition(object?[]? input)
{
    var partition = (OptionDefinitionPartition)input![0]!;
    return Read([partition.Symbol, partition.UnderlyingContractId, partition.ExpiryDate, input[1], input[2]]);
}
async IAsyncEnumerable<CachedOptionContractDefinitionReadModel> ReadRange(object?[]? input)
{
    var range = (OptionDefinitionExpiryRange)input![0]!;
    var token = (CancellationToken)input[2]!;
    foreach (var expiry in await ReadExpiries())
    {
        token.ThrowIfCancellationRequested();
        foreach (var row in await Read([range.Symbol, expiry.ContractId, expiry.ExpiryDate, input[1], token]))
            yield return row;
    }
}
var factory=Proxy.Create<IDbContextFactory>((method,input)=>method.Name=="get_SecuritiesDb"?securities:throw new InvalidDataException("Unexpected database access."));
var source=new NativeDefinitionFacts(factory);
var paging=new TomasAI.IFM.Application.MarketData.Rust.Persistence.NativeReferenceStorage(new ReferenceFacts(source));
ulong next=0;
async Task<byte[]> Transfer(JsonElement arguments,CancellationToken token){
    var id=++next;var input=JsonSerializer.SerializeToUtf8Bytes(arguments);using var bytes=new MemoryStream();string? signature=null;uint total=0;
    while(true){var page=await paging.ReadAsync(new(id,7,input,checked((uint)bytes.Length)),token);
        signature??=page.Digest;total=total==0?page.Total:total;
        if(signature!=page.Digest||total!=page.Total||page.Offset!=bytes.Length||page.Bytes.Length>4096)throw new InvalidDataException("Raw paging integrity changed.");
        bytes.Write(page.Bytes);if(bytes.Length==page.Total)break;
    }
    var content=bytes.ToArray();if(Convert.ToHexString(SHA256.HashData(content))!=signature)throw new InvalidDataException("Raw paging content changed.");return content;
}
JsonElement Query(object value)=>JsonSerializer.SerializeToElement(value);
var begin=Query(new{root="ES",from=new DateOnly(2026,10,27).DayNumber,until=new DateOnly(2026,12,27).DayNumber});
var header=JsonDocument.Parse(await Transfer(begin,default)).RootElement;
if(header.GetProperty("count").GetInt32()!=100000)throw new InvalidDataException("Complete source was truncated.");
using(var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256)){
 for(var offset=0;offset<count;offset+=256){var page=await Transfer(Query(new{snapshot=header.GetProperty("id").GetString(),offset}),default);
  using var rows=JsonDocument.Parse(page);if(rows.RootElement.GetArrayLength()!=Math.Min(256,count-offset)||rows.RootElement[0].GetArrayLength()!=24||page.Length>524288)throw new InvalidDataException("Unbounded/incorrect compact source page.");digest.AppendData(page);
 }
 if(Convert.ToHexString(digest.GetHashAndReset())!=header.GetProperty("digest").GetString())throw new InvalidDataException("Immutable full source digest mismatch.");
}
foreach(var offset in new[]{-1,1,100096}){try{await Transfer(Query(new{snapshot=header.GetProperty("id").GetString(),offset}),default);throw new Exception("Invalid page accepted.");}catch(InvalidDataException){}}
count=257;var second=JsonDocument.Parse(await Transfer(begin,default)).RootElement;
model=model with{Description="changed after capture"};
var stable=await Transfer(Query(new{snapshot=second.GetProperty("id").GetString(),offset=256}),default);
if(JsonDocument.Parse(stable).RootElement.GetArrayLength()!=1)throw new InvalidDataException("Last partial page is incomplete.");
count=0;var third=JsonDocument.Parse(await Transfer(begin,default)).RootElement;
if(third.GetProperty("count").GetInt32()!=0)throw new InvalidDataException("Empty source was not preserved.");
try{await Transfer(Query(new{snapshot=header.GetProperty("id").GetString(),offset=0}),default);throw new Exception("Retired snapshot was not evicted.");}catch(InvalidDataException){}
count=100001;try{await Transfer(begin,default);throw new Exception("Oversized source accepted.");}catch(InvalidDataException){}
count=1;hold=true;var pending=Transfer(begin,default);await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
try{await Transfer(begin,default);throw new Exception("Concurrent unbounded capture accepted.");}catch(InvalidOperationException){}
release.TrySetResult();await pending;hold=false;
using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();try{await Transfer(begin,cancelled.Token);throw new Exception("Cancelled source accepted.");}catch(OperationCanceledException){}}
// Overlapping calendar partitions repeat canonical identities. Compare the
// complete frozen pages with a single partition; first row wins as in the
// existing C# universe dictionary, even if a later partition differs.
count=257;var uniqueHeader=JsonDocument.Parse(await Transfer(begin,default)).RootElement;
var uniquePages=new List<byte[]>();
for(var offset=0;offset<count;offset+=256)uniquePages.Add(await Transfer(Query(new{snapshot=uniqueHeader.GetProperty("id").GetString(),offset}),default));
overlap=true;
var overlapHeader=JsonDocument.Parse(await Transfer(begin,default)).RootElement;
if(overlapHeader.GetProperty("count").GetInt32()!=257||overlapHeader.GetProperty("digest").GetString()!=uniqueHeader.GetProperty("digest").GetString())throw new InvalidDataException("Overlapping calendar partitions changed canonical first-row authority.");
for(var offset=0;offset<count;offset+=256){var page=await Transfer(Query(new{snapshot=overlapHeader.GetProperty("id").GetString(),offset}),default);if(!page.SequenceEqual(uniquePages[offset/256]))throw new InvalidDataException("Overlapping partition changed immutable page bytes.");}
overlap=false;
count=257;var previousExpiryReads=expiryReads;
var exactBegin=Query(new{root="ES",underlying="ES20261218",from=new DateOnly(2026,11,10).DayNumber,until=new DateOnly(2026,11,10).DayNumber,provider_roots=new[]{"EW4","ES"},browser=true});
var exactHeader=JsonDocument.Parse(await Transfer(exactBegin,default)).RootElement;
if(expiryReads!=previousExpiryReads||lastDefinitionQuery?[1] as string!="ES20261218"
    ||lastDefinitionQuery?[3] is not IReadOnlyCollection<string> filter||!filter.SequenceEqual(new[]{"EW4","ES"}))throw new InvalidDataException("Exact browser source changed its copied filters or scanned other expiries.");
var exactPage=JsonDocument.Parse(await Transfer(Query(new{snapshot=exactHeader.GetProperty("id").GetString(),offset=0}),default)).RootElement;
if(exactPage.GetArrayLength()!=256||exactPage[0].GetArrayLength()!=25||exactPage[0][24].GetString()!=model.OptionType)throw new InvalidDataException("Browser projection lost untouched legacy option-type text.");
foreach(var invalid in new object[]{new{root="ES",from=1,until=2,browser=true},new{root="ES",underlying="future",from=1,until=2,browser=true},new{root="ES",underlying="future",from=1,until=1,provider_roots=new[]{""},browser=true}}){try{await Transfer(Query(invalid),default);throw new Exception("Invalid exact browser filter accepted.");}catch(InvalidDataException){}}
if(typeof(NativeDefinitionFacts).GetFields(BindingFlags.Instance|BindingFlags.NonPublic).Any(field=>field.FieldType.FullName?.Contains("NativeMarketDataRuntime")==true))throw new Exception("Passive source retained native owner.");
// Published definitions can be reviewed while an older canonical contract is not.
// Selected metadata must come from the captured partition/version, without consulting canonical storage.
count=1;
var selectedQuery=Query(new{contract="ES20261110C6000",version=model.MappingVersion,source=new{root="ES",underlying="ES20261218",expiry=new DateOnly(2026,11,10).DayNumber}});
var conventions=Proxy.Create<TomasAI.IFM.Shared.MarketData.Contracts.Pricing.IOptionPricingConventionStore>((method,input)=>throw new Exception("Selected published lookup consulted conventions."));
var rawFacts=new NativeReferenceFacts(factory,conventions);
var selected=JsonDocument.Parse(await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(selectedQuery),default)).RootElement;
if(selected[0].GetString()!="ES20261110C6000"||selected[29].GetString()!=model.MappingVersion
    ||lastDefinitionQuery?[1] as string!="ES20261218"||lastDefinitionQuery?[2] is not DateOnly selectedExpiry||selectedExpiry!=new DateOnly(2026,11,10))
    throw new Exception("Selected full metadata changed its captured source/version.");
var canonicalReviewed=JsonDocument.Parse(await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(new{contract=model.ContractId}),default)).RootElement;
if(canonicalReviewed[13].GetInt32()!=2 || canonicalReviewed[29].GetString()!=model.MappingVersion)throw new Exception("Canonical monitor selected stale draft instead of published reviewed partition.");
duplicateCanonical=true;
try{await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(new{contract=model.ContractId}),default);throw new Exception("Ambiguous canonical published versions admitted.");}catch(InvalidDataException){}finally{duplicateCanonical=false;}
var reviewedModel=model;
try {
 model=model with{ReviewState=ReferenceReviewState.Draft};
 try{await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(new{contract=model.ContractId}),default);throw new Exception("Unreviewed published canonical reference admitted.");}catch(InvalidDataException){}
 count=0;
 try{await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(new{contract=model.ContractId}),default);throw new Exception("Missing published canonical reference admitted.");}catch(InvalidDataException){}
}finally{model=reviewedModel;count=1;}
Console.WriteLine("PASS canonical monitored option resolves reviewed published partition; missing and draft mappings fail closed; exact-version requests never substitute latest.");
foreach(var version in new[]{"missing-version",""}){
    try{await rawFacts.ReadAsync(6,JsonSerializer.SerializeToUtf8Bytes(new{contract="ES20261110C6000",version,source=new{root="ES",underlying="ES20261218",expiry=new DateOnly(2026,11,10).DayNumber}}),default);throw new Exception("Missing selected source/version was accepted.");}
    catch(InvalidDataException){}
}
var missingVersions=Proxy.Create<ISecuritiesDbContext>((method,input)=>method.Name=="GetReferenceVersionAsync"
    ?Task.FromResult<TomasAI.IFM.Domain.Reference.Shared.ViewModels.ReferenceContractVersion?>(null)
    :throw new Exception("An exact-version miss fell back to canonical/latest storage."));
var missingFactory=Proxy.Create<IDbContextFactory>((method,input)=>method.Name=="get_SecuritiesDb"?missingVersions:throw new Exception("Unexpected database."));
var absent=JsonDocument.Parse(await new NativeReferenceFacts(missingFactory,conventions).ReadAsync(6,
    JsonSerializer.SerializeToUtf8Bytes(new{contract="ES20261110C6000",version="absent"}),default)).RootElement;
if(absent.ValueKind!=JsonValueKind.Null)throw new Exception("Missing exact reference version returned substituted metadata.");
Console.WriteLine("PASS selected full metadata uses the published expiry source and exact mapping version; stale canonical rows are never read; missing/empty versions fail closed.");
if(args.Length>1){
 var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"MarketDataHost:Rust:LibraryPath",Path.GetFullPath(args[1])}}).Build();
 await using var cold=new NativeColdBackend(config,TimeProvider.System,Microsoft.Extensions.Logging.Abstractions.NullLogger<NativeColdBackend>.Instance);
 try{await cold.Runtime.HydrateCatalogAsync(InterruptedRows());throw new Exception("Incomplete cold catalog hydration committed.");}
 catch(InvalidDataException error) when(error.Message=="Intentional incomplete catalog source"){}
 Console.WriteLine("PASS cold backend configures bounded native catalog before hydration; incomplete hydration fails without committing.");
 cold.Runtime.CreateDatasetOwner();
 foreach(var day in new[]{new DateOnly(2026,12,1),new DateOnly(2028,2,29),new DateOnly(2026,11,30)})
     if(await cold.Runtime.CaptureDatasetOwnerOptionRiskAsync("ES20261218C7425",day) is not null)
         throw new Exception("An inactive monitored option returned invented pricing.");
 Console.WriteLine("PASS real C# to Rust monitored-risk ABI uses YYYYMMDD, including leap days; inactive options return typed absence rather than invalid-input failures.");
}
async IAsyncEnumerable<TomasAI.IFM.Application.MarketData.Rust.Delivery.CatalogSourceLine> InterruptedRows(){
 yield return await Task.FromException<TomasAI.IFM.Application.MarketData.Rust.Delivery.CatalogSourceLine>(new InvalidDataException("Intentional incomplete catalog source"));
}
Console.WriteLine("PASS compact C# raw source through actual eight-entry/4096-byte paging wrapper: complete 100000 rows; cross-partition duplicates preserve exact first-row pages/digest; 24-field bounded pages; SHA-256 full source integrity; immutable pages; partial/empty boundaries; invalid/expired identities; oversized/concurrent/cancelled capture; exact-expiry/underlying/provider-root filter propagation without expiry scanning; untouched 25-field browser source; malformed browser filters; no native resource handle.");
public class Proxy:DispatchProxy {
 public Func<MethodInfo,object?[]?,object?> Handler=null!;
 public static T Create<T>(Func<MethodInfo,object?[]?,object?> handler)where T:class{var proxy=DispatchProxy.Create<T,Proxy>();((Proxy)(object)proxy).Handler=handler;return proxy;}
 protected override object? Invoke(MethodInfo? method,object?[]? arguments)=>Handler(method!,arguments);
}
sealed class Rows(FuturesOptionContractReadModel model,int count):IReadOnlyList<CachedOptionContractDefinitionReadModel>{
 public int Count=>count;
 public CachedOptionContractDefinitionReadModel this[int index]=>new(){Definition=model with{ContractId=$"ES20261110C{6000+index}",InstrumentId=checked((uint)(43+index))}};
 public IEnumerator<CachedOptionContractDefinitionReadModel> GetEnumerator(){for(var index=0;index<count;index++)yield return this[index];}
 IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
}

sealed class ReferenceFacts(NativeDefinitionFacts source):TomasAI.IFM.Application.MarketData.Rust.Persistence.INativeReferenceFacts {
 public async Task<byte[]> ReadAsync(byte kind,ReadOnlyMemory<byte> args,CancellationToken token){
  if(kind!=7)throw new InvalidDataException("Unexpected reference operation.");using var input=JsonDocument.Parse(args);return await source.ReadAsync(input.RootElement,token);
 }
}
