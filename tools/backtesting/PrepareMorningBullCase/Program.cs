using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using TomasAI.IFM.Shared.MarketData.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

if(args.Length is not(11 or 12))throw new ArgumentException("source preset full-history-manifest regime-manifest assessment-manifest capability-profile sdk-compiler native-dll replay-child pre-october-extension-manifest new-directory [accepted-history-descriptor.json] required");
var root=Path.GetFullPath(args[10]);if(Directory.Exists(root))throw new IOException("New output directory required");Directory.CreateDirectory(root);
var json=new JsonSerializerOptions{WriteIndented=true,Converters={new HarnessCaseConverter()}};
var dataset=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(args[0]),json)!;
var old=JsonNode.Parse(File.ReadAllBytes(args[1]))!;old.AsObject().Remove("VxMarketHistory");
var preset=old.Deserialize<ReplayApplicationPreset>(json)!;
if(args.Length==12)
{
    using var accepted=JsonDocument.Parse(File.ReadAllBytes(args[11]));var file=accepted.RootElement;
    preset=preset with{PreparedHistoryFixture=new(file.GetProperty("Path").GetString()!,file.GetProperty("Bytes").GetInt64(),file.GetProperty("Sha256").GetString()!)};
}
using var history=JsonDocument.Parse(File.ReadAllBytes(args[2]));
var profileRaw=File.ReadAllBytes(args[5]);var profileSha=Convert.ToHexStringLower(SHA256.HashData(profileRaw));
var profile=JsonSerializer.Deserialize<HarnessCapabilityProfileData>(profileRaw)!;
var cut=dataset.BusinessStartUtc;var until=dataset.BusinessExclusiveEndUtc;var sources=new List<HarnessSource>();
ReplayLocalFile Ref(string path){using var input=File.OpenRead(path);return new(Path.GetFullPath(path),input.Length,Convert.ToHexStringLower(SHA256.HashData(input)));}
ReplayLocalFile Put(string name,byte[] data){var path=Path.Combine(root,name);File.WriteAllBytes(path,data);return Ref(path);}
ReplayLocalFile Copy(string id,ReplayLocalFile input,HarnessSourceKind kind,string contract,DateTimeOffset from,DateTimeOffset to)
{
    var verified=Ref(input.Path);if(verified.Bytes!=input.Bytes||verified.Sha256!=input.Sha256)throw new InvalidDataException("Frozen input changed:"+id);
    var name=id+Path.GetExtension(input.Path);var path=Path.Combine(root,name);File.Copy(input.Path,path,false);var file=Ref(path);
    sources.Add(new(id,kind,name,file.Bytes,file.Sha256,"OriginalSource.v1","SyntheticControlled.v2",[contract],from,to,to<=cut?to:cut));return file;
}
var companions=new List<ReplayCompanionFuture>();
var historicalInputs=new List<ReplayHistoricalProviderInput>();var historicalProfiles=new List<DatabentoHistoricalSeriesProfile>();
ReplayWarmupDependency? esExtension=null;
ReplayWarmupBarSource TrimPrepared(ReplayWarmupBarSource original,DateTimeOffset end)
{
    var path=Path.Combine(root,"es-original-minute-prefix.prepared.jsonl");
    using(var writer=new StreamWriter(path))foreach(var line in File.ReadLines(original.PreparedPath))
    {
        using var outer=JsonDocument.Parse(line);using var inner=JsonDocument.Parse(outer.RootElement.GetProperty("Json").GetString()!);
        var value=inner.RootElement.GetProperty("hd").GetProperty("ts_event");var ns=value.ValueKind==JsonValueKind.String?long.Parse(value.GetString()!):value.GetInt64();
        if(DateTimeOffset.UnixEpoch.AddTicks(ns/100)<end)writer.WriteLine(line);
    }
    var file=Ref(path);return original with{PreparedPath=file.Path,PreparedLength=file.Bytes,PreparedSha256=file.Sha256,CoverageExclusiveEndUtc=end};
}
foreach(var row in history.RootElement.GetProperty("Series").EnumerateArray())
{
    var contract=row.GetProperty("Contract").GetString()!;var bars=row.GetProperty("Sources").Deserialize<ReplayWarmupBarSource[]>()!;
    var originals=row.GetProperty("Originals").Deserialize<ReplayLocalFile[]>()!;var es=contract.StartsWith("ES",StringComparison.Ordinal);
    var prefix=es?"es":contract=="VX20261118"?"vx-near":"vx-next";
    TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal.FuturesTradeSessionBarReadModel[]? originalEsDaily=null;
    if(es)
    {
        var seconds=dataset.AdditionalWarmup!.Single(extra=>extra.Prepared.OriginalBarSeconds==1);
        bars=[TrimPrepared(dataset.Warmup,seconds.Prepared.CoverageStartUtc),seconds.Prepared];
        originals=[dataset.OriginalWarmup,seconds.Original];
        using var extension=JsonDocument.Parse(File.ReadAllBytes(args[9]));var entry=extension.RootElement.GetProperty("Series")[0];
        esExtension=new(entry.GetProperty("Originals")[0].Deserialize<ReplayLocalFile>()!,entry.GetProperty("Sources")[0].Deserialize<ReplayWarmupBarSource>()!);
        if(esExtension.Prepared.CoverageExclusiveEndUtc!=dataset.Warmup.CoverageStartUtc)throw new InvalidDataException("History extension must end at the unchanged original minute source start");
        var clock=new ReplayTimeProvider(cut,new(Guid.NewGuid(),1));var archives=new List<ReplayWarmupBarArchive>();
        foreach(var source in new[]{esExtension.Prepared,bars[0],bars[1]})archives.Add(await ReplayWarmupBarArchive.OpenAsync(source,clock,default));
        var merged=ReplayWarmupBarArchive.Merge(archives,clock);
        originalEsDaily=merged.ReadSeed(contract,TimeFrameType.Daily,300,true,new CmeFuturesMarketSessionCalendar(),cut.AddSeconds(-30));
        var checks=new List<object>();
        foreach(var frame in new[]{TimeFrameType.FifteenSeconds,TimeFrameType.OneMinute,TimeFrameType.FiveMinutes,TimeFrameType.FifteenMinutes,TimeFrameType.OneHour,TimeFrameType.FourHours,TimeFrameType.Daily})
        {var count=frame is TimeFrameType.FiveMinutes or TimeFrameType.FourHours or TimeFrameType.Daily?300:48;var seed=merged.ReadSeed(contract,frame,count,true,new CmeFuturesMarketSessionCalendar(),cut.AddSeconds(-30));checks.Add(new{Frame=frame.ToString(),Count=seed.Length,First=seed[0].IntervalStartUtc,Last=seed[^1].IntervalEndUtc,LastClose=seed[^1].Close});}
        Put("original-es-history-qualification.json",JsonSerializer.SerializeToUtf8Bytes(new{OriginalMinuteFile=dataset.OriginalWarmup,OriginalSecondFile=seconds.Original,OriginalPricesAndTimestampsUnchanged=true,ExtensionEndsAt=esExtension.Prepared.CoverageExclusiveEndUtc,Checks=checks},json));
    }
    var calendar=new CmeFuturesMarketSessionCalendar();var daily=RsiHistoricalSeedWindowModel.Create(TimeFrameType.Daily,300,cut.AddSeconds(-30),calendar);
    var tickSize=bars[0].MinimumPriceIncrementNanounits??250_000_000;var basePrice=(es?6000L:contract=="VX20261118"?20L:21L)*1_000_000_000L;
    long Price(DateTimeOffset at){var phase=((at.UtcTicks-DateTime.UnixEpoch.Ticks)/TimeSpan.TicksPerMinute)%120;return basePrice+((phase<=60?phase:120-phase)-30)*tickSize;}
    var dailyRows=daily.Select((window,index)=>new HarnessObservation<HistoricalProviderRecord>(contract,HistoricalDataSchema.OhlcvDaily.ToString(),index+1,window.StartUtc,window.EndUtc,1,"SyntheticControlledDaily.v1",
        new(){Kind=HistoricalProviderRecordKind.Ohlcv,Symbol=bars[0].ProviderSymbol,InstrumentId=bars[0].Instrument.ToString(),PublisherId=bars[0].Publisher.ToString(),EventTimestampUtc=window.StartUtc,SourceSequence=index+1,
            Open=originalEsDaily?[index].Open??Price(window.StartUtc)/1_000_000_000m,High=originalEsDaily?[index].High??(basePrice+32*tickSize)/1_000_000_000m,Low=originalEsDaily?[index].Low??(basePrice-32*tickSize)/1_000_000_000m,CloseOrPrice=originalEsDaily?[index].Close??(Price(window.EndUtc.AddMinutes(-1))+tickSize)/1_000_000_000m,VolumeOrSize=originalEsDaily is null?(long)(window.EndUtc-window.StartUtc).TotalMinutes*6000:(long)originalEsDaily[index].Volume})).ToArray();
    var dailyFile=Put(prefix+"-original-daily.json",JsonSerializer.SerializeToUtf8Bytes(dailyRows));
    var scopeEnd=calendar.GetSession(dataset.ValueDate).EndUtc;
    var dailySource=new HarnessSource(prefix+"-historical-daily",HarnessSourceKind.HistoricalProviderRecords,Path.GetFileName(dailyFile.Path),dailyFile.Bytes,dailyFile.Sha256,"HistoricalProviderRecord.v1","SyntheticControlledDaily.v1",[contract],daily[0].StartUtc,scopeEnd,daily[0].EndUtc);sources.Add(dailySource);
    historicalInputs.Add(new(dailySource,new(){Dataset=bars[0].Dataset,Symbols=[bars[0].ProviderSymbol],Schema=HistoricalDataSchema.OhlcvDaily,Symbology=HistoricalSymbology.RawSymbol,StartUtc=daily[0].StartUtc,EndUtc=scopeEnd,RequestHash=dailyFile.Sha256},daily[^1].EndUtc));
    historicalProfiles.Add(new(){MarketSeriesIdentity=MarketSeriesIdentity.ForContract(contract).Format(),Dataset=bars[0].Dataset,Symbols=[bars[0].ProviderSymbol],ContractId=contract});
    if(es)historicalProfiles.Add(new(){MarketSeriesIdentity=MarketSeriesIdentity.ForFuturesSeries(new FuturesSeriesId("ES","calendar-front","unadjusted",1)).Format(),Dataset=bars[0].Dataset,Symbols=[bars[0].ProviderSymbol],ContractId=contract});
    var minute=Copy(prefix+"-history-minute",originals[0],HarnessSourceKind.SeedBars,contract,bars[0].CoverageStartUtc,bars[0].CoverageExclusiveEndUtc);
    var second=Copy(prefix+"-history-second",originals[1],HarnessSourceKind.SeedBars,contract,bars[1].CoverageStartUtc,bars[1].CoverageExclusiveEndUtc);
    if(es)
    {
        var definition=Copy("es-definitions",dataset.OriginalDefinitions,HarnessSourceKind.Definitions,contract,cut.AddDays(-1),until);
        var markets=dataset.MarketArchives.Select((market,index)=>market with{Path=Copy("es-events",new(market.Path,market.Bytes,market.Sha256),HarnessSourceKind.MarketEvents,contract,market.CoverageStartUtc,market.CoverageExclusiveEndUtc).Path}).ToArray();
        var extensionOriginal=Copy("es-history-extension",esExtension!.Original,HarnessSourceKind.SeedBars,contract,esExtension.Prepared.CoverageStartUtc,esExtension.Prepared.CoverageExclusiveEndUtc);
        dataset=dataset with{Version=2,OriginalDefinitions=definition,OriginalWarmup=minute,Warmup=bars[0],AdditionalWarmup=[new(second,bars[1]),new(extensionOriginal,esExtension.Prepared)],MarketArchives=markets};
        continue;
    }
    var symbol=bars[0].ProviderSymbol;var instrument=bars[0].Instrument;var publisher=bars[0].Publisher;var tick=bars[0].MinimumPriceIncrementNanounits!.Value;
    var expiry=DateOnly.ParseExact(contract[2..],"yyyyMMdd");long Ns(DateTimeOffset value)=>checked((value.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
    var definitionRaw=JsonSerializer.SerializeToUtf8Bytes(new{hd=new{rtype=19,publisher_id=publisher,instrument_id=instrument,ts_event=Ns(cut.AddDays(-1))},ts_recv=Ns(cut.AddDays(-1)),raw_symbol=symbol,asset="VX",instrument_class="F",security_update_action="A",underlying_id=0,
        contract_multiplier=1000,min_price_increment=tick,currency="USD",exchange="XCBF",maturity_year=expiry.Year,maturity_month=expiry.Month,maturity_day=expiry.Day,unit_of_measure="IPNT",unit_of_measure_qty=1000_000_000_000L,display_factor=1_000_000_000L,min_price_increment_amount=tick*1000,expiration=Ns(new(expiry.ToDateTime(new(15,30)),TimeSpan.Zero))});
    var originalDefinition=Put(prefix+"-definition-original.json",definitionRaw);
    sources.Add(new(prefix+"-definitions",HarnessSourceKind.Definitions,Path.GetFileName(originalDefinition.Path),originalDefinition.Bytes,originalDefinition.Sha256,"RawDefinitionJson.v3","SyntheticControlled.v2",[contract],cut.AddDays(-1),until,cut.AddDays(-1)));
    var prepared=Put(prefix+"-definition-prepared.jsonl",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Dataset="XCBF.PITCH",SourceSha256=originalDefinition.Sha256,Ordinal=1,Json=System.Text.Encoding.UTF8.GetString(definitionRaw)}).Concat(new byte[]{10}).ToArray());
    var quoteJson=Path.Combine(root,prefix+"-original-quotes.jsonl");
    using(var writer=new StreamWriter(quoteJson))for(var at=cut.AddSeconds(-10);at<until;at=at.AddSeconds(1))
        writer.WriteLine(JsonSerializer.Serialize(new{instrument,publisher,event_ns=Ns(at),receive_ns=Ns(at)+1,sequence=(uint)((at-cut.AddSeconds(-10)).TotalSeconds+1),bid=(contract=="VX20261118"?20L:21L)*1_000_000_000L-tick,ask=(contract=="VX20261118"?20L:21L)*1_000_000_000L}));
    var dbn=Path.Combine(root,prefix+"-events.dbn");var psi=new ProcessStartInfo(Path.GetFullPath(args[6])){UseShellExecute=false,CreateNoWindow=true};foreach(var arg in new[]{"XCBF.PITCH",quoteJson,dbn,"mbp10"})psi.ArgumentList.Add(arg);
    using(var child=Process.Start(psi)!){using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(30));try{await child.WaitForExitAsync(limit.Token);}catch{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();}throw;}if(child.ExitCode!=0)throw new InvalidDataException("SDK source encoding failed");}
    var file=Ref(dbn);sources.Add(new(prefix+"-events",HarnessSourceKind.MarketEvents,Path.GetFileName(dbn),file.Bytes,file.Sha256,"DBN.Mbp10.v3","SyntheticControlled.v2",[contract],dataset.InitialHistoryStartUtc,until,dataset.InitialHistoryStartUtc));
    companions.Add(new(originalDefinition,new("XCBF.PITCH",originalDefinition.Sha256,prepared.Path,prepared.Bytes,prepared.Sha256),minute,bars[0],[new(contract,contract=="VX20261118"?2u:3u,file.Path,file.Bytes,file.Sha256,dataset.InitialHistoryStartUtc,until)],contract,symbol,instrument,publisher,[new(second,bars[1])]));
}
dataset=dataset with{CompanionFutures=companions,NativeLibrary=Ref(args[7]),ReplayExecutable=Ref(args[8]),Historical=new(root,historicalInputs.ToArray(),historicalProfiles.ToArray())};
using var calendarDocument=JsonDocument.Parse(File.ReadAllBytes(dataset.EconomicCalendar!.Path));var calendarRows=new List<HarnessObservation<EconomicCalendarEntry>>();
foreach(var row in calendarDocument.RootElement.GetProperty("Rows").EnumerateArray())
{
    var value=EventLogMessagePackCodec.Shared.Deserialize<EconomicCalendarsImportedCompleteEvent>(row.GetProperty("EventVersion").GetInt64(),Convert.FromBase64String(row.GetProperty("EventPayloadBase64").GetString()!));
    var available=row.GetProperty("FinishedAtUtc").GetDateTimeOffset();
    foreach(var entry in value.EconomicCalendars)calendarRows.Add(new(entry.CountryCode,"EconomicCalendarEntry.v1",calendarRows.Count+1,available,available,1,"OriginalAcceptedFMP.v1",
        new(new(DateTime.SpecifyKind(entry.EventDate,DateTimeKind.Utc)),entry.CountryCode,entry.EventName,entry.Actual,entry.Forecast,entry.Prior,entry.Impact,entry.Unit,entry.Change,entry.ChangePercentage,available,"FMP")));
}
HarnessSource Reference<T>(string id,HarnessSourceKind kind,string schema,HarnessObservation<T>[] rows)
{
    rows=rows.OrderBy(row=>row.AvailableAtUtc).ThenBy(row=>row.Sequence).Select((row,index)=>row with{Sequence=index+1L}).ToArray();
    var producer=rows.Select(row=>row.ProducerVersion).Distinct(StringComparer.Ordinal).Single();
    var file=Put(id+".json",JsonSerializer.SerializeToUtf8Bytes(rows));var source=new HarnessSource(id,kind,Path.GetFileName(file.Path),file.Bytes,file.Sha256,schema,producer,rows.Select(r=>r.Contract).Distinct().ToArray(),cut.AddDays(-2),until.AddDays(2),rows.Min(r=>r.AvailableAtUtc));sources.Add(source);return source;
}
var calendarSource=Reference("calendar",HarnessSourceKind.EconomicCalendar,"EconomicCalendarEntry.v1",calendarRows.ToArray());
var observed=cut.AddHours(-16);var treasurySource=Reference("treasury",HarnessSourceKind.TreasuryCurves,"TreasuryCurveSnapshot.v1",new[]{new HarnessObservation<TreasuryCurveSnapshot>("US/USD","TreasuryCurveSnapshot.v1",1,observed,observed,1,"SyntheticControlled.v2",new(dataset.ValueDate.AddDays(-1),new[]{new TreasuryRatePoint(TreasuryTenor.OneMonth,4.25m)},observed,UsTreasuryCurve.Source))});
dataset=dataset with{ReferenceData=new(root,new(calendarSource,dataset.ValueDate.AddDays(-1),dataset.ValueDate.AddDays(1)),new(treasurySource,dataset.ValueDate.AddDays(-1),dataset.ValueDate.AddDays(1)),UsTreasuryCurve.ConversionPolicy,UsTreasuryPublicationCalendar.Default2026)};
_=new ReplayReferenceData(dataset.ReferenceData,new(cut,new(Guid.NewGuid(),1)));
ReplayLocalFile Artifact(string manifest){using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest));return doc.RootElement.GetProperty("Artifact").Deserialize<ReplayLocalFile>()!;}
var regime=Artifact(args[3]);var assessment=Artifact(args[4]);var archive=await ReplayRegimeProfileArchive.LoadAsync(regime,new(cut,new(Guid.NewGuid(),1)),default);
var plan=ReplayAuthoredDailyParameterInput.Create(archive.Read().Single(p=>p.Parameters.TargetHorizon==TimeFrameType.Daily),cut);
var parameter=Put("generic-parameter-import.messagepack",ReplayParameterImportArchive.Write(plan));var scope=ReplayAuthoredDailyParameterInput.Publication(plan,cut);
var deployment=EsDailyPolicyIds.ExecutionDeployment(EsDailyStrategyKind.MorningBull);
var route=new HarnessWorkflowRoute(preset.FinancialRecipe.PortfolioId,preset.FinancialRecipe.FundId,"Morning Bull controlled fund","Future","ES","Daily",deployment.Id,deployment.Version,1,cut,until);
var caseData=new HarnessCase(1,"morning-bull-profit-daily-futures-v2",profileSha,cut,until,new(50000,25000,50000,1,preset.StopRiskPolicy.PerTradeRiskFraction,preset.FinancialRecipe.Limits.MaximumRiskPerTradeUsd),new("ES.Daily.MorningBull.GuardedEntry.v1",HarnessEntryEvidence.MorningBull,HarnessPnlSign.Profit,"PLAN.ES_DAILY.NATIVE_EXTENSION",1,false),[scope],sources.ToArray(),profile.Components,profile.Roots,[route]);
HarnessCaseReader.Validate(caseData);ReplayNormalMarketCoverage.RequireDataset(caseData,dataset);ReplayParameterStartupPreparation.RequirePinnedPublications(caseData,new(File.ReadAllBytes(parameter.Path),parameter.Sha256));
var profileFile=Put("capability-profile.json",profileRaw);
preset=preset with{Version=2,QualificationCase=null,CaseData=caseData,ParameterImport=parameter,RegimeProfiles=regime,AssessmentProfiles=assessment,CapabilityProfile=profileFile,WorkloadProfile="DailyFutures.v1",Resources=new(100000),IndicatorSeedAsOfUtc=new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero),IndicatorSeedAvailabilityContract="ControlledBarIntervalEnd.v1"};
var sourceFile=Put("source.json",JsonSerializer.SerializeToUtf8Bytes(dataset,json));var presetFile=Put("preset.json",JsonSerializer.SerializeToUtf8Bytes(preset,json));
Put("effective-workload.json",JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{"TradingWorkload:Profile","DailyFutures.v1"},{"ParameterSets:SingleUserDevelopmentEnabled","true"},{"Backtesting:Resources:StartupCausalReceiptLimit","100000"},{"Backtesting:IndicatorSeedAsOfUtc","2026-11-04T14:25:00Z"},{"Backtesting:IndicatorSeedAvailabilityContract","ControlledBarIntervalEnd.v1"},{"AppSettings:Fmp:Schedule:Enabled","false"},{"AppSettings:HistoricalAnalyticsWarmup:Enabled","true"},{"RawFuturesStorage:Enabled","true"}},json));
var caseFile=Put("case.json",HarnessCaseReader.Write(caseData));
var oracleFile=Put("independent-oracle.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,StrategyPolicy=caseData.Lifecycle.StrategyPolicy,OpeningQuantity=1,ClosingQuantity=-1,NetPnlSign="PositiveAfterFees",ExitReason=caseData.Lifecycle.ExitReason,Contract=dataset.Contract,preset.FinancialRecipe.AccountAlias,PointValueUsd=50m,preset.CommissionPerContractSideUsd,RequiredOpeningFills=1,RequiredClosingFills=1,RequiredFinalOpenPositions=0,RequiredCashAndLedgerReconciliation=true,RequireFinancialRecoveryAfterRestart=true,ExpectedPnlUsd=(decimal?)null},json));
Put("inputs.json",JsonSerializer.SerializeToUtf8Bytes(new[]{new{Choice=new{Name="SYNTHETIC controlled Morning Bull profit / Daily futures",SourceManifestSha256=sourceFile.Sha256,StrategyPresetSha256=presetFile.Sha256,FirstDate=dataset.ValueDate,LastDate=dataset.ValueDate},SourceManifestPath=sourceFile.Path,StrategyPresetPath=presetFile.Path}},json));
Put("history-identity-diagnosis.json",JsonSerializer.SerializeToUtf8Bytes(ReplayCaseFilePreflight.DiagnosePreparedHistory(preset,dataset.ValueDate),json));
await ReplayCaseFilePreflight.ValidateAsync(dataset,preset);
Put("prepared-case.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=2,Classification="SyntheticControlled",Workload="DailyFutures.v1",Source=sourceFile,Preset=presetFile,Case=caseFile,Oracle=oracleFile,CapabilityProfile=profileFile,GenericParameterImport=parameter,OriginalFinalProfileUnchanged=true,IntermediateDraftVersionsAreAuthored=true,Existing133SessionHistoryReused=preset.PreparedHistoryFixture,SourceDataValidated=true,StartupGenerationComponentQualified=true,FinancialLifecycleExecuted=false,DevelopmentStarted=false},json));
