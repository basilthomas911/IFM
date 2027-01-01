using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if(args is ["--self-test"]){PreparationTests.Run();return;}
if(args.Length!=1)throw new ArgumentException("Usage: PrepareCausalSession <request.json> | --self-test");
var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,WriteIndented=true};
var requestPath=Path.GetFullPath(args[0]);var request=JsonSerializer.Deserialize<PreparationRequest>(File.ReadAllBytes(requestPath),options)??throw new InvalidDataException("Preparation request required.");
request.Validate();var output=Path.GetFullPath(request.OutputDirectory);if(Directory.Exists(output)||File.Exists(output))throw new IOException("New output required; never overwrite saved evidence.");
var timer=Stopwatch.StartNew();long L(string s)=>long.Parse(s,CultureInfo.InvariantCulture);decimal D(string s)=>decimal.Parse(s,CultureInfo.InvariantCulture);
string Hash(string path){using var f=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(f));}
var source=request.RawTradesPath;var bars=request.PriorCompletedBarsPath;var sourceHash=Hash(source);var barsHash=Hash(bars);
BacktestingPreparedCausalSource causal;var barCount=0;var bullEvents=0;var bearEvents=0;var producer=Hash(System.Reflection.Assembly.GetExecutingAssembly().Location);
if(request.PreparedCausalSourcePath is{} cachePath){
 using var cacheReceipt=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(cachePath))!,"preparation-receipt.json")));var proof=cacheReceipt.RootElement;
 barCount=proof.GetProperty("CompletedSeedBars").GetInt32();bullEvents=proof.GetProperty("BullPublications").GetInt32();bearEvents=proof.GetProperty("BearPublications").GetInt32();
 if(DateOnly.Parse(proof.GetProperty("SessionDate").GetString()!,CultureInfo.InvariantCulture)!=request.SessionDate||proof.GetProperty("Contract").GetString()!=request.Contract||TimeOnly.Parse(proof.GetProperty("WindowStartEt").GetString()!,CultureInfo.InvariantCulture)!=request.WindowStartEt||TimeOnly.Parse(proof.GetProperty("WindowEndEt").GetString()!,CultureInfo.InvariantCulture)!=request.WindowEndEt||proof.GetProperty("SourceSha256").GetString()!=sourceHash||proof.GetProperty("PriorBarsSha256").GetString()!=barsHash)throw new InvalidDataException("Prepared cache receipt must match the exact date/window/raw/seed source request.");
 causal=JsonSerializer.Deserialize<BacktestingPreparedCausalSource>(File.ReadAllBytes(cachePath))??throw new InvalidDataException("Prepared source cache required.");if(causal.Contract!=request.Contract||causal.Seed.SessionDate!=request.SessionDate||causal.Seed.FlattenUtc!=CausalIndicators.Utc(request.FlattenNs)||causal.Provenance.SourceSha256!=sourceHash||causal.Trades[0].EventNs<request.StartNs||causal.Trades[^1].EventNs>=request.EndNs)throw new InvalidDataException("Prepared source cache scope mismatch.");}else{
var indicators=new CausalIndicators(request.Contract);var firstNs=L(File.ReadLines(source).Skip(1).First().Split(',')[0]);if(firstNs>=request.StartNs)throw new InvalidDataException("Original pre-replay source prefix required.");
foreach(var line in File.ReadLines(bars).Skip(1)){var a=line.Split(',');var start=CausalIndicators.Ns(a[0]);var end=CausalIndicators.Ns(a[1]);var last=CausalIndicators.Ns(a[7]);PreparationRequest.ValidateSeed(end,last,firstNs);indicators.Warm(new(start,end,D(a[2]),D(a[3]),D(a[4]),D(a[5]),last),firstNs);barCount++;}
var epoch=Guid.NewGuid();var native=new HistoricalNativeSnapshotAdapter(new(Guid.NewGuid(),request.SessionDate,request.Contract,"ExplicitPreparedOriginalPrefix.v2"),new(){CaptureOnly=true,SourceEpoch=epoch,RthOpenUtc=CausalIndicators.Utc(request.OpenNs),FlattenUtc=CausalIndicators.Utc(request.FlattenNs),SourceResolution="RawTrades.v1"},new(128,1048576,100000),32);
const string availabilityModel="OriginalProviderTimesPlus1ms.v1";var modelHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(availabilityModel)));
var trades=ImmutableArray.CreateBuilder<BacktestingPreparedCompactTrade>();var sourceCohorts=new SortedDictionary<long,EsDailyIndicatorFacts>();TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyHistoricalNativeSourceSeed? nativeSeed=null;
long ordinal=0,available=0,nativeSeedAvailable=0,instrument=0,lastEvent=0;
foreach(var line in File.ReadLines(source).Skip(1)){
 var a=line.Split(',');if(a.Length<7)throw new InvalidDataException("Incomplete raw row.");var eventNs=L(a[0]);if(eventNs>=request.EndNs)break;if(eventNs<lastEvent)throw new InvalidDataException("Raw event order regressed.");lastEvent=eventNs;ordinal++;
 if(eventNs>=request.StartNs&&nativeSeed is null){nativeSeed=native.ExportSourceSeed();nativeSeedAvailable=available;}
 var receiveNs=L(a[1]);available=Math.Max(available,checked(Math.Max(eventNs,receiveNs)+1_000_000));var price=D(a[3]);var quantity=L(a[4]);var id=L(a[5]);if(instrument!=0&&instrument!=id)throw new InvalidDataException("Mixed instruments.");instrument=id;
 var numeric=indicators.Observe(eventNs,price);native.Observe(new(ordinal,eventNs,price,quantity,numeric!){OriginalSourceOrdinal=ordinal},new(availabilityModel,"1",modelHash,sourceHash,available),indicators.PresenceAt(eventNs));
 if(indicators.CohortAt(eventNs)is{} cohort&&!sourceCohorts.ContainsKey(cohort.AvailableNs))sourceCohorts.Add(cohort.AvailableNs,ResearchIndicatorSnapshotFields.Create(cohort,sourceHash,ordinal));
 if(eventNs>=request.StartNs){var update=native.CurrentSourceUpdate;if(update.BullSignal is not null)bullEvents++;if(update.BearSignal is not null)bearEvents++;trades.Add(new(ordinal,eventNs,receiveNs,available,price,quantity,L(a[2]),ushort.Parse(a[6],CultureInfo.InvariantCulture),Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)))));}
}
if(nativeSeed is null||trades.Count==0||!nativeSeed.SourcePrefixComplete||native.LegacyEntryDecisions!=0||nativeSeed.LastEventNs>=request.StartNs)throw new InvalidDataException("Complete prefix/nonempty tape required; no legacy decisions permitted.");
causal=new BacktestingPreparedCausalSource(BacktestingPreparedCausalSource.SupportedKind,instrument,request.Contract,new(request.SourceId,sourceHash,"ExplicitOriginalCsvAndNormalCausalKernels.v3",true,"max(previous,max(event,receive)+1ms)"),nativeSeed,nativeSeedAvailable,"Configurable.GenuineCausalSourcePreparation.v1",producer,sourceCohorts.Values.Select(c=>EsDailyField<EsDailyIndicatorFacts>.Present(c)).ToImmutableArray(),trades.ToImmutable());

}
var seed=causal.Seed;var seedAvailable=causal.SeedAvailableNs;var cohorts=causal.Cohorts.Select(f=>f.Value!).ToDictionary(f=>long.Parse(f.AvailableNs.Value!.ExactText!,CultureInfo.InvariantCulture));
var quoteSource=request.QuoteSourcePath is{} quotePath?JsonSerializer.Deserialize<BacktestingPreparedQuoteSource>(File.ReadAllBytes(quotePath)):null;
var readiness=request.ReadinessModelPath is{} readinessPath?JsonSerializer.Deserialize<BacktestingPreparedReadinessModel>(File.ReadAllBytes(readinessPath)):null;
Directory.CreateDirectory(output);File.WriteAllText(Path.Combine(output,"causal-source.json"),JsonSerializer.Serialize(causal));string? payloadSha=null;long? payloadBytes=null;
if(request.TemplatePayloadPath is{} payloadPath&&request.TemplateConfigurationPath is{} configPath){
 var old=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(payloadPath))??throw new InvalidDataException("Template payload required.");var config=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(configPath))??throw new InvalidDataException("Template configuration required.");
 if(old.SessionDate!=request.SessionDate||config.SelectedSessionDate!=request.SessionDate||old.Calendar.SessionOpenNs!=request.OpenNs||!old.Instruments.Any(i=>i.Contract==request.Contract&&i.InstrumentId==causal.InstrumentId))throw new InvalidDataException("Date-specific contextual template/calendar/instrument must match; no implicit time shifting.");
 var firstCohort=cohorts.OrderBy(x=>x.Key).LastOrDefault(x=>x.Key<=causal.Trades[0].EventNs).Value??throw new InvalidDataException("No completed cohort available before replay.");
 var payload=old with{Version=2,ReplayRecords=[],CausalSource=causal,QuoteSource=quoteSource??old.QuoteSource,PreparedReadinessModel=readiness??old.PreparedReadinessModel,InitialSeed=new("PreparedOriginalPrefix.v2",seedAvailable,[],"RestorePreparedOriginalNativeSourcePrefix",0,causal.Trades[0].AvailableNs,EsDailyField<EsDailyIndicatorFacts>.Present(firstCohort))};
 var definition=config.Definition with{Revision=config.Definition.Revision+1,PayloadContractVersion=2,Limits=config.Definition.Limits with{MaximumReplayRows=causal.Trades.Length}};
 BacktestingPreparedConfigurationValidation.Definition(definition);BacktestingPreparedConfigurationValidation.Payload(payload,definition);var bytes=BacktestingPreparedPayloadEncoding.Encode(payload);payloadSha=Convert.ToHexStringLower(SHA256.HashData(bytes));payloadBytes=bytes.Length;var saved=config with{Definition=definition,Sessions=[new(request.SessionDate,payloadSha,config.SelectedStrategies)]};
 File.WriteAllBytes(Path.Combine(output,"prepared-session.json"),bytes);File.WriteAllText(Path.Combine(output,"configuration.json"),JsonSerializer.Serialize(saved));
}
var receipt=new{Schema="Configurable.GenuineCompactSourcePreparation.v1",RequestPath=requestPath,RequestSha256=Hash(requestPath),request.SessionDate,request.Contract,request.WindowStartEt,request.WindowEndEt,SourcePath=source,SourceSha256=sourceHash,PriorBarsPath=bars,PriorBarsSha256=barsHash,CompletedSeedBars=barCount,PrefixRows=seed.LastOriginalSourceOrdinal,FirstBusinessOriginalOrdinal=causal.Trades[0].OriginalSourceOrdinal,LastBusinessOriginalOrdinal=causal.Trades[^1].OriginalSourceOrdinal,Trades=causal.Trades.Length,Cohorts=causal.Cohorts.Length,BullPublications=bullEvents,BearPublications=bearEvents,QuotePublications=quoteSource?.Publications.Length,PayloadBytes=payloadBytes,PayloadSha256=payloadSha,ProducerSha256=producer,SourcePreparationReused=request.PreparedCausalSourcePath is not null,Milliseconds=timer.Elapsed.TotalMilliseconds,NormalSourceKernels=true,SourceNumericCut="EventNs",SnapshotKnowledgeCut=causal.Provenance.AvailabilityModel,NoWorkflowDecisionsOrFinancialExecution=true,ContextualTemplatePreserved=true};File.WriteAllText(Path.Combine(output,"preparation-receipt.json"),JsonSerializer.Serialize(receipt,options));Console.WriteLine(JsonSerializer.Serialize(receipt,options));
