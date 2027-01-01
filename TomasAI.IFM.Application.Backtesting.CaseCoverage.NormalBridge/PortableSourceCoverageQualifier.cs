using System.Diagnostics;
using System.Buffers.Binary;
using TomasAI.IFM.Shared.MarketData.Definitions;
using TomasAI.IFM.Application.MarketData.Contracts;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Application.Backtesting.CaseCoverage;

/// <summary>Offline decoding and capability proof against accepted immutable source bytes and independent normal-owner evidence.</summary>
public sealed class PortableSourceCoverageQualifier
{
    public async Task<PortableCoverageReceipt> QualifyAsync(AcceptedCasePackage package,ResolvedCasePackage resolved,CoverageQualificationOptions options,CancellationToken token=default)
    {
        if(options.PhysicalBudget<=TimeSpan.Zero||options.PhysicalBudget>TimeSpan.FromMinutes(30))throw new ArgumentOutOfRangeException(nameof(options));
        using var timeout=new CancellationTokenSource(options.PhysicalBudget);using var stop=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token,token);token=stop.Token;
        var root=resolved.ReadDocument();var gates=new JsonArray();var sourceFacts=new JsonArray();
        var scratch=Path.GetFullPath(options.ScratchDirectory);Directory.CreateDirectory(scratch);
        if(!Path.IsPathFullyQualified(options.SdkDecoderPath)||Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(options.SdkDecoderPath,token)))!=options.SdkDecoderSha256)
            throw new InvalidDataException("COVERAGE.SDK_DECODER_PIN");
        var sources=root["sources"]!.AsArray().SelectMany(manifest=>manifest!["sources"]!.AsArray()).Select(row=>row!.AsObject()).ToArray();
        var admission=DateTimeOffset.Parse(root["time"]!["admissionUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
        var end=DateTimeOffset.Parse(root["time"]!["businessEndExclusiveUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
        var clock=new ReplayTimeProvider(admission,new(Guid.NewGuid(),1));
        JsonObject? portableAdapter=null;
        if(package.ReadCase()["workerAdapter"] is JsonObject adapterDescriptor)
        {
            var wrapper=package.Resolve(adapterDescriptor).ReadDocument();portableAdapter=JsonNode.Parse(package.Resolve(wrapper["adapterPayload"]!.AsObject()).ReadBytes())!.AsObject();
        }
        ReplayRegimeProfileArchive? regimes=null;ReplayAssessmentProfileArchive? assessments=null;
        foreach(var source in sources)
        {
            var id=source["id"]!.GetValue<string>();var artifact=package.Resolve(source["artifact"]!.AsObject());var codec=source["format"]!.GetValue<string>();
            try
            {
                token.ThrowIfCancellationRequested();JsonObject fact;
                if(codec.StartsWith("DBN.",StringComparison.Ordinal))fact=await DecodeDbnAsync(artifact,codec,options,scratch,token);
                else if(codec=="MessagePack.RegimeProfiles.v1")
                {regimes=new ReplayRegimeProfileArchive(artifact.ReadBytes(),artifact.Sha256);regimes.RequireAvailable(clock);fact=new(){["normalOwner"]=typeof(ReplayRegimeProfileArchive).FullName,["records"]=regimes.Read().Length};}
                else if(codec=="MessagePack.AssessmentProfiles.v1")
                {assessments=new ReplayAssessmentProfileArchive(artifact.ReadBytes(),artifact.Sha256);assessments.RequireAvailable(clock);fact=new(){["normalOwner"]=typeof(ReplayAssessmentProfileArchive).FullName,["records"]=assessments.Read().Length};}
                else fact=QualifyJson(source,artifact,admission,portableAdapter);
                fact["sourceId"]=id;fact["sha256"]=artifact.Sha256;fact["codec"]=codec;sourceFacts.Add(fact);
                gates.Add(Gate("source:"+id,"Validated","Actual source decoder and semantic rules accepted.",fact.DeepClone()));
            }
            catch(Exception error) when(error is not OperationCanceledException)
            {gates.Add(Gate("source:"+id,"Invalid",error.GetType().Name+": "+error.Message));}
        }
        try
        {
            if(regimes is null||assessments is null)throw new InvalidDataException("Normal Regime/assessment producer data missing.");
            assessments.RequireCoverage(admission,end,regimes);gates.Add(Gate("normal-profile-bindings","Validated","Normal three-horizon hashes, scopes, dates and regime binding accepted."));
        }
        catch(Exception error){gates.Add(Gate("normal-profile-bindings","Invalid",error.Message));}
        await QualifyWarmupDemandsAsync(package,root,portableAdapter,sourceFacts,gates,scratch,options,token);
        await QualifyNormalStartupInputsAsync(package,portableAdapter,gates,scratch,token);
        QualifyCapabilities(package,root,gates,options);
        await QualifyPreparedClosureAsync(package,root,gates,scratch,token);
        var complete=gates.All(gate=>gate!["status"]!.GetValue<string>()=="Validated");
        var document=new JsonObject{["schemaVersion"]=1,["status"]=complete?"CoverageValidated":"Incomplete",["packageSha256"]=package.RootSha256,["resolvedSha256"]=resolved.Sha256,
            ["coverageValidated"]=complete,["coverageScope"]="OfflineSourceAndOwner.v1",["runtimeHostIntegrationRequired"]=true,["assertionsExecutionValidated"]=false,["orchestrationExecutionValidated"]=false,["gates"]=gates,["sources"]=sourceFacts,["sdkDecoderSha256"]=options.SdkDecoderSha256,["developmentStarted"]=false,["applicationStarted"]=false,["lifecycleExecuted"]=false};
        return new(package,resolved,document,complete);
    }
    static JsonObject Gate(string id,string status,string reason,JsonNode? evidence=null)=>new(){["id"]=id,["status"]=status,["reason"]=reason,["evidence"]=evidence};
    static async Task<JsonObject> DecodeDbnAsync(AcceptedCaseArtifact artifact,string codec,CoverageQualificationOptions options,string scratch,CancellationToken token,long? fromNs=null,long? untilNs=null)
    {
        var path=Path.Combine(scratch,artifact.Sha256+".dbn");
        if(!File.Exists(path))await File.WriteAllBytesAsync(path,artifact.ReadBytes(),token);
        if(new FileInfo(path).Length!=artifact.Bytes||Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path,token)))!=artifact.Sha256)throw new InvalidDataException("SDK scratch bytes differ from accepted artifact.");
        var start=new ProcessStartInfo(options.SdkDecoderPath){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};start.ArgumentList.Add(path);start.ArgumentList.Add(codec);if(fromNs is not null){start.ArgumentList.Add(fromNs.Value.ToString(CultureInfo.InvariantCulture));start.ArgumentList.Add(untilNs!.Value.ToString(CultureInfo.InvariantCulture));}
        using var process=Process.Start(start)??throw new IOException("SDK decoder failed to launch.");
        var output=process.StandardOutput.ReadToEndAsync(token);var error=process.StandardError.ReadToEndAsync(token);
        try{await process.WaitForExitAsync(token);}catch{if(!process.HasExited)process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);throw;}
        var text=await output;var diagnostic=await error;
        if(process.ExitCode!=0)throw new InvalidDataException("Pinned SDK decoder rejected source: "+diagnostic);
        if(text.Length>4*1024*1024)throw new InvalidDataException("SDK response bound.");
        return JsonNode.Parse(text)!.AsObject();
    }
    static JsonObject QualifyJson(JsonObject source,AcceptedCaseArtifact artifact,DateTimeOffset admission,JsonObject? adapter)
    {
        var codec=source["format"]!.GetValue<string>();var bytes=artifact.ReadBytes();
        if(codec=="Jsonl.DbnDefinitions.v1")
        {
            var rows=System.Text.Encoding.UTF8.GetString(bytes).Split('\n',StringSplitOptions.RemoveEmptyEntries);if(rows.Length is <1 or >4096)throw new InvalidDataException("Definition roster bound.");
            foreach(var line in rows){var row=JsonNode.Parse(line)!.AsObject();var h=row["hd"]!;if(h["instrument_id"]!.GetValue<uint>()==0||h["publisher_id"]!.GetValue<uint>()==0||row["min_price_increment"]!.GetValue<long>()<=0||string.IsNullOrWhiteSpace(row["raw_symbol"]!.GetValue<string>()))throw new InvalidDataException("Definition identity/economics.");}
            return new(){["records"]=rows.Length,["normalContract"]= "DbnInstrumentDefinition.v3"};
        }
        if(codec=="Json.CmeCalendar.v1")
        {
            var calendar=JsonNode.Parse(bytes)!.AsObject();var date=DateOnly.Parse(calendar["valueDate"]!.GetValue<string>(),CultureInfo.InvariantCulture);var normal=new CmeFuturesMarketSessionCalendar().GetSession(date);
            if(DateTimeOffset.Parse(calendar["sessionStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)!=normal.StartUtc||DateTimeOffset.Parse(calendar["sessionEndUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)!=normal.EndUtc)throw new InvalidDataException("Authored calendar differs from normal CME session owner.");
            var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            var rthStart=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9,30)),eastern));
            var rthEnd=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(16,0)),eastern));
            if(DateTimeOffset.Parse(calendar["rthStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)!=rthStart||DateTimeOffset.Parse(calendar["rthEndUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)!=rthEnd)throw new InvalidDataException("RTH bounds differ from pinned normal equity-index trading policy.");
            return new(){["normalOwner"]=typeof(CmeFuturesMarketSessionCalendar).FullName,["valueDate"]=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)};
        }
        if(codec is not("Json.HistoricalProviderRecords.v1" or "Json.EconomicCalendar.v1" or "Json.TreasuryCurves.v1"))throw new NotSupportedException("No qualified decoder for "+codec);
        var observations=JsonNode.Parse(bytes) as JsonArray??throw new InvalidDataException("Original observation envelopes required.");if(observations.Count is <1 or >1000000)throw new InvalidDataException("Observation roster bound.");
        var contracts=source["contracts"]!.AsArray().Select(node=>node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        if(codec is "Json.EconomicCalendar.v1" or "Json.TreasuryCurves.v1")
        {
            var owner=codec=="Json.EconomicCalendar.v1"?"Calendar":"Treasury";
            var mapping=adapter?["SourceMappings"]?.AsArray().SingleOrDefault(row=>row!["SourceId"]!.GetValue<string>()==source["id"]!.GetValue<string>());
            if(mapping?["ContractScope"]?.GetValue<string>()!="ConsumerApplicability"||mapping["Target"]!.GetValue<string>()!="/Dataset/ReferenceData/"+owner+"/Source")throw new InvalidDataException("Normal reference source applicability mapping missing.");
            var provider=adapter!["Dataset"]!["ReferenceData"]![owner]!["Source"]!;
            if(provider["Sha256"]!.GetValue<string>()!=artifact.Sha256)throw new InvalidDataException("Normal reference provider source differs from accepted bytes.");
            contracts=provider["Contracts"]!.AsArray().Select(node=>node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        }long previous=0;var available=0;var dates=new HashSet<DateOnly>();
        foreach(var node in observations)
        {
            var row=node!.AsObject();var sequence=row["Sequence"]!.GetValue<long>();var at=DateTimeOffset.Parse(row["SourceUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);var known=DateTimeOffset.Parse(row["AvailableAtUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
            if(sequence<=previous||!contracts.Contains(row["Contract"]!.GetValue<string>())||row["SchemaVersion"]!.GetValue<int>()!=1||row["ProducerVersion"]!.GetValue<string>()!=source["producerVersion"]!.GetValue<string>()||known<at)throw new InvalidDataException("Observation causal identity or producer mismatch.");previous=sequence;if(known>admission)continue;available++;
            var value=row["Value"]!;
            if(codec=="Json.HistoricalProviderRecords.v1")
            {
                var normalSession=new CmeFuturesMarketSessionCalendar();var valueDate=normalSession.GetValueDate(at);var bounds=normalSession.GetIndicatorSession(valueDate);
                if(at!=bounds.StartUtc||known!=bounds.EndUtc||value["EventTimestampUtc"]!.GetValue<string>()!=row["SourceUtc"]!.GetValue<string>())throw new InvalidDataException("Historical daily availability/session bounds differ from normal CME owner.");
                var open=value["Open"]!.GetValue<decimal>();var high=value["High"]!.GetValue<decimal>();var low=value["Low"]!.GetValue<decimal>();var close=value["CloseOrPrice"]!.GetValue<decimal>();
                if(open<=0||low<=0||high<low||open<low||open>high||close<low||close>high||value["VolumeOrSize"]!.GetValue<long>()<0||!dates.Add(DateOnly.FromDateTime(at.UtcDateTime)))throw new InvalidDataException("Historical original OHLCV economics or duplicate session.");
            }
            if(codec=="Json.EconomicCalendar.v1"&&DateTimeOffset.Parse(value["EventTimeUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)>admission&&value["Actual"] is not null)throw new InvalidDataException("Future actual economic value leakage.");
            if(codec=="Json.TreasuryCurves.v1")foreach(var rate in value["Rates"]!.AsArray())if(rate!["RatePercent"]!.GetValue<decimal>()/100!=rate["DecimalRate"]!.GetValue<decimal>())throw new InvalidDataException("Treasury exact units differ.");
        }
        if(available==0)throw new InvalidDataException("No observations available at admission cut.");
        return new(){["records"]=observations.Count,["availableRecords"]=available,["availableDailySessions"]=dates.Count};
    }
    static async Task QualifyWarmupDemandsAsync(AcceptedCasePackage package,JsonObject resolved,JsonObject? adapter,JsonArray facts,JsonArray gates,string scratch,CoverageQualificationOptions options,CancellationToken token)
    {
        try
        {
            if(adapter is null)throw new InvalidDataException("Portable normal worker input bindings required.");
            var dataset=adapter["Dataset"]!.AsObject();var preset=adapter["Preset"]!.AsObject();
            var cut=DateTimeOffset.Parse(preset["IndicatorSeedAsOfUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
            var admission=DateTimeOffset.Parse(dataset["BusinessStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
            if(cut>admission)throw new InvalidDataException("Future seed cut.");
            var clock=new ReplayTimeProvider(admission,new(Guid.NewGuid(),1));var calendar=new CmeFuturesMarketSessionCalendar();var checks=new JsonArray();
            async Task<ReplayWarmupBarArchive> Open(JsonObject input)
            {
                var row=(JsonObject)input.DeepClone();var content=row["PreparedContentId"]!.GetValue<string>();var artifact=package.Artifacts.Single(item=>item.ContentId==content);
                if(artifact.Sha256!=row["PreparedSha256"]!.GetValue<string>()||artifact.Bytes!=row["PreparedLength"]!.GetValue<long>())throw new InvalidDataException("Prepared original mapping identity.");
                var original=package.Artifacts.Single(item=>item.Sha256==row["SourceSha256"]!.GetValue<string>());
                var source=facts.SingleOrDefault(fact=>fact!["sha256"]!.GetValue<string>()==original.Sha256)??throw new InvalidDataException("Original source not decoded.");
                if(!source["instruments"]!.AsArray().Any(id=>id!.GetValue<uint>()==row["Instrument"]!.GetValue<uint>())||!source["publishers"]!.AsArray().Any(id=>id!.GetValue<ushort>()==row["Publisher"]!.GetValue<ushort>()))throw new InvalidDataException("Original decoder instrument/publisher differs from normal prepared view.");
                var path=Path.Combine(scratch,artifact.Sha256+".prepared");if(!File.Exists(path))await File.WriteAllBytesAsync(path,artifact.ReadBytes(),token);
                var from=DateTimeOffset.Parse(row["CoverageStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);var until=DateTimeOffset.Parse(row["CoverageExclusiveEndUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
                long Ns(DateTimeOffset at)=>checked((at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
                var originalDigest=await DecodeDbnAsync(original,original.SchemaId,options,scratch,token,Ns(from),Ns(until));
                var preparedDigest=PreparedOhlcvDigest(artifact.ReadBytes());
                if(preparedDigest.Hash!=originalDigest["ohlcvRecordDigest"]!.GetValue<string>()||preparedDigest.Count!=originalDigest["ohlcvDigestRecordCount"]!.GetValue<long>())throw new InvalidDataException("Prepared OHLCV differs from decoded original source records.");
                row.Remove("PreparedContentId");row["PreparedPath"]=path;
                return await ReplayWarmupBarArchive.OpenAsync(row.Deserialize<ReplayWarmupBarSource>()!,clock,token);
            }
            foreach(var contract in new[]{dataset}.Concat(dataset["CompanionFutures"]!.AsArray().Select(node=>node!.AsObject())))
            {
                var originalDefinitions=package.Artifacts.Single(item=>item.Sha256==contract["Definitions"]!["SourceSha256"]!.GetValue<string>());
                var preparedDefinitions=package.Artifacts.Single(item=>item.ContentId==contract["Definitions"]!["PreparedContentId"]!.GetValue<string>());
                var preparedRows=System.Text.Encoding.UTF8.GetString(preparedDefinitions.ReadBytes()).Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>JsonNode.Parse(line)!).Select(row=>row["Json"] is {} encoded?JsonNode.Parse(encoded.GetValue<string>())!:row).ToArray();
                var decodedDefinitions=facts.Single(fact=>fact!["sha256"]!.GetValue<string>()==originalDefinitions.Sha256);
                var originals=originalDefinitions.SchemaId=="DBN.InstrumentDef.v3"?decodedDefinitions!["definitions"]!.AsArray().Select(row=>JsonNode.Parse(row!["sourceJson"]!.GetValue<string>())!).ToArray():System.Text.Encoding.UTF8.GetString(originalDefinitions.ReadBytes()).Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>JsonNode.Parse(line)!).ToArray();
                if(preparedRows.Length!=originals.Length||!preparedRows.Zip(originals).All(pair=>JsonNode.DeepEquals(pair.First,pair.Second)))throw new InvalidDataException("Prepared definitions differ from original SDK/source fields.");
                foreach(var originalDefinition in originals)_=ExactInstrumentDefinition.Parse(contract["Definitions"]!["Dataset"]!.GetValue<string>(),originalDefinition.ToJsonString());
                foreach(var market in contract["MarketArchives"]!.AsArray())
                {
                    var fact=facts.SingleOrDefault(row=>row!["sha256"]!.GetValue<string>()==market!["Sha256"]!.GetValue<string>())??throw new InvalidDataException("Normal market archive not decoded.");
                    if(!fact["instruments"]!.AsArray().Any(id=>id!.GetValue<uint>()==contract["Instrument"]!.GetValue<uint>())||!fact["publishers"]!.AsArray().Any(id=>id!.GetValue<ushort>()==contract["Publisher"]!.GetValue<ushort>()))throw new InvalidDataException("Normal market contract/instrument/publisher mismatch.");
                    var from=DateTimeOffset.Parse(market!["CoverageStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);var until=DateTimeOffset.Parse(market["CoverageExclusiveEndUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
                    static long Ns(DateTimeOffset at)=>checked((at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
                    if(fact["firstAvailableNs"]!.GetValue<long>()>Ns(admission)||fact["lastAvailableNs"]!.GetValue<long>()<Ns(DateTimeOffset.Parse(resolved["time"]!["businessEndExclusiveUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture).AddSeconds(-2))||from>DateTimeOffset.Parse(resolved["time"]!["preparationStartUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture)||until<DateTimeOffset.Parse(resolved["time"]!["businessEndExclusiveUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture))throw new InvalidDataException("Normal source coverage does not span preparation/admission/business end.");
                }
                var archives=new List<ReplayWarmupBarArchive>{await Open(contract["Warmup"]!.AsObject())};
                foreach(var dependency in contract["AdditionalWarmup"]!.AsArray())archives.Add(await Open(dependency!["Prepared"]!.AsObject()));
                var merged=ReplayWarmupBarArchive.Merge(archives,clock);var id=contract["Contract"]!.GetValue<string>();
                foreach(var frame in new[]{TimeFrameType.FifteenSeconds,TimeFrameType.OneMinute,TimeFrameType.FiveMinutes,TimeFrameType.FifteenMinutes,TimeFrameType.OneHour,TimeFrameType.FourHours,TimeFrameType.Daily})
                {
                    var seed=merged.ReadSeed(id,frame,48,frame==TimeFrameType.Daily,calendar,cut);if(seed.Length!=48)throw new InvalidDataException("Incomplete exact normal indicator seed.");
                    checks.Add(new JsonObject{["contract"]=id,["frame"]=frame.ToString(),["count"]=seed.Length,["first"]=seed[0].IntervalStartUtc.ToString("O"),["last"]=seed[^1].IntervalEndUtc.ToString("O"),["strictQuietMinutePolicy"]=frame!=TimeFrameType.Daily});
                    if(frame is TimeFrameType.FiveMinutes or TimeFrameType.FourHours or TimeFrameType.Daily)
                    {var ema=merged.ReadSeed(id,frame,300,true,calendar,cut);if(ema.Length!=300)throw new InvalidDataException("Incomplete normal EMA history demand.");}
                }
            }
            var execution=resolved["executionProfile"]!;var expectedInstrument=execution["quantity"]!["instrument"]!.GetValue<string>();
            var primary=new[]{dataset}.Concat(dataset["CompanionFutures"]!.AsArray().Select(node=>node!.AsObject())).Single(row=>row["Contract"]!.GetValue<string>()==expectedInstrument);
            var definitionFacts=facts.Single(fact=>fact!["sha256"]!.GetValue<string>()==primary["Definitions"]!["SourceSha256"]!.GetValue<string>())!["definitions"]!.AsArray();
            var definition=SelectDefinitionAt(definitionFacts,primary["Definitions"]!["Dataset"]!.GetValue<string>(),primary["Instrument"]!.GetValue<uint>(),primary["Publisher"]!.GetValue<ushort>(),primary["ProviderSymbol"]!.GetValue<string>(),admission);var tick=definition["tickNanounits"]!.GetValue<long>()/1000000000m;var exactDefinition=ExactInstrumentDefinition.Parse(primary["Dataset"]?.GetValue<string>()??"GLBX.MDP3",definition["sourceJson"]!.GetValue<string>());
            var pointValue=InstrumentDefinitionSelectionMapper.PricePointMultiplier(exactDefinition)??throw new InvalidDataException("Normal definition monetary multiplier not qualified.");
            var normalPointValue=definition["unitOfMeasureQtyNanounits"]!.GetValue<long>()/1000000000m;
            if(definition["rawSymbol"]!.GetValue<string>()!=primary["ProviderSymbol"]!.GetValue<string>()||pointValue!=normalPointValue||pointValue!=decimal.Parse(execution["pointValue"]!["amount"]!.GetValue<string>(),CultureInfo.InvariantCulture)||tick!=decimal.Parse(execution["tickSize"]!["value"]!.GetValue<string>(),CultureInfo.InvariantCulture))throw new InvalidDataException("Authored execution tick/point value differs from actual definition economics.");
            gates.Add(Gate("definition-execution-economics","Validated","Actual source definition tick amount/unit quantity/display factor reconcile with authored instrument tick and USD point value.",new JsonObject{["instrument"]=expectedInstrument,["tickSize"]=tick,["pointValueUsd"]=pointValue}));
            gates.Add(Gate("normal-seed-demand-coverage","Validated","All exact normal ES/VX seven-frame seed windows and configured 300-bar EMA histories decoded with normal gap/validation rules.",checks));
        }
        catch(Exception error)when(error is not OperationCanceledException){gates.Add(Gate("normal-seed-demand-coverage","Invalid",error.Message));}
    }
    // Mirrors normal ReplayDefinitionPreparation: source order, cumulative availability, and deletion.
    // Selection is archive-local; historical updates are not competing simultaneous instruments.
    internal static JsonObject SelectDefinitionAt(JsonArray rows,string dataset,uint instrument,ushort publisher,string symbol,DateTimeOffset asOf)
    {
        var cut=checked((ulong)(asOf.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);ulong availability=0;
        JsonObject? selected=null;var identities=new Dictionary<(ushort,uint,ulong,ulong),string>();
        foreach(var node in rows)
        {
            var row=node!.AsObject();var json=row["sourceJson"]!.GetValue<string>();var definition=ExactInstrumentDefinition.Parse(dataset,json);
            if(definition.EventNanoseconds==0||definition.ReceivedNanoseconds==0||definition.EventNanoseconds>long.MaxValue||definition.ReceivedNanoseconds>long.MaxValue)
                throw new InvalidDataException("Exact source definition timestamp invalid.");
            availability=Math.Max(availability,Math.Max(definition.EventNanoseconds,definition.ReceivedNanoseconds));
            if(availability>cut)continue;
            var identity=(definition.PublisherId,definition.InstrumentId,definition.EventNanoseconds,definition.ReceivedNanoseconds);
            if(identities.TryGetValue(identity,out var existing)&&!JsonNode.DeepEquals(JsonNode.Parse(existing),JsonNode.Parse(json)))
                throw new InvalidDataException("Conflicting source definitions share the same causal identity.");
            identities[identity]=json;
            if(definition.InstrumentId!=instrument||definition.PublisherId!=publisher)continue;
            selected=definition.Deleted?null:row;
        }
        if(selected is null||selected["rawSymbol"]!.GetValue<string>()!=symbol)
            throw new InvalidDataException("Exact source definition unavailable at admission for requested symbol/instrument.");
        return (JsonObject)selected.DeepClone();
    }
    internal static (string Hash,long Count) PreparedOhlcvDigest(byte[] bytes)
    {
        using var input=new StreamReader(new MemoryStream(bytes),new System.Text.UTF8Encoding(false,true));using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var tuple=new byte[54];long count=0;string? line;
        while((line=input.ReadLine())is not null)
        {
            if(line.Length>65536)throw new InvalidDataException("Prepared OHLCV row bound.");var row=JsonNode.Parse(line)!;var value=JsonNode.Parse(row["Json"]!.GetValue<string>())!;var h=value["hd"]!;
            static long Number(JsonNode? node)=>node is JsonValue value&&value.TryGetValue<long>(out var number)?number:long.Parse(node!.GetValue<string>(),CultureInfo.InvariantCulture);
            BinaryPrimitives.WriteUInt64LittleEndian(tuple.AsSpan(0,8),checked((ulong)Number(h["ts_event"])));BinaryPrimitives.WriteUInt32LittleEndian(tuple.AsSpan(8,4),checked((uint)Number(h["instrument_id"])));BinaryPrimitives.WriteUInt16LittleEndian(tuple.AsSpan(12,2),checked((ushort)Number(h["publisher_id"])));
            var offset=14;foreach(var field in new[]{"open","high","low","close"}){BinaryPrimitives.WriteInt64LittleEndian(tuple.AsSpan(offset,8),Number(value[field]));offset+=8;}BinaryPrimitives.WriteUInt64LittleEndian(tuple.AsSpan(46,8),checked((ulong)Number(value["volume"])));digest.AppendData(tuple);count++;
        }
        if(count==0)throw new InvalidDataException("Empty prepared source.");return(Convert.ToHexStringLower(digest.GetHashAndReset()),count);
    }
    static async Task QualifyNormalStartupInputsAsync(AcceptedCasePackage package,JsonObject? adapter,JsonArray gates,string scratch,CancellationToken token)
    {
        try
        {
            if(adapter is null)throw new InvalidDataException("Normal worker adapter missing.");
            var resolved=new CasePackageResolver().Resolve(package);
            var facts=await NormalDedicatedInputCoverage.QualifyAsync(package,resolved,adapter,scratch,token);
            gates.Add(Gate("normal-startup-owning-inputs","Validated","All normal parameter preflight and original calendar codecs validated with effects prevented.",facts));
        }
        catch(Exception error)when(error is not OperationCanceledException){gates.Add(Gate("normal-startup-owning-inputs","Invalid",error.Message));}
    }
    static void QualifyCapabilities(AcceptedCasePackage package,JsonObject resolved,JsonArray gates,CoverageQualificationOptions options)
    {
        try
        {
            var reference=package.Resolve(package.ReadCase()["reference"]!.AsObject()).ReadDocument();
            if(reference["sourceIdentity"]!["acceptanceScope"]!.GetValue<string>()=="SourceAndComponentQualified")
            {
                var facts=SourceComponentOwnerQualification.Validate(package,reference,package.Resolve(package.ReadCase()["capabilityRegistry"]!.AsObject()).ReadDocument(),options.SourceComponentOwnerProofSha256);
                gates.Add(Gate("normal-adapter-capabilities","Validated","Exact source/component owner evidence independently selected by backend trust; historical W01 contracts preserved; no new startup claim.",facts));return;
            }
            var proofArtifact=package.Artifacts.Single(item=>item.SchemaId=="Json.W01RuntimeAdmission.v1");
            var profileArtifact=package.Artifacts.Single(item=>item.SchemaId is "Json.NormalCapabilityProfile.v1" or "Json.W01CapabilityProfile.v1");
            if(proofArtifact.Sha256!="bcb29e979e0ee53e32d31399152c714778586a0c773bdc98d97ea2c4e38e54ec"||profileArtifact.Sha256!="90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c")
                throw new InvalidDataException("Independent W01 supported-owner proof identity differs; new qualification required.");
            var proof=JsonNode.Parse(proofArtifact.ReadBytes())!.AsObject();var profile=JsonNode.Parse(profileArtifact.ReadBytes())!.AsObject();
            if(proof["Sha256"]!.GetValue<string>()!=profileArtifact.Sha256||!proof["Result"]!["Complete"]!.GetValue<bool>()||proof["Workload"]!.GetValue<string>()!="DailyFutures.v1")throw new InvalidDataException("Actual W01 owner closure not complete.");
            var registry=package.Resolve(package.ReadCase()["capabilityRegistry"]!.AsObject()).ReadDocument();
            var known=profile["Components"]!.AsArray().ToDictionary(row=>row!["Id"]!.GetValue<string>(),row=>row!,StringComparer.Ordinal);
            var actual=proof["ActualAdapters"]!.AsArray().ToDictionary(row=>row!["Id"]!.GetValue<string>(),row=>row!,StringComparer.Ordinal);
            foreach(var component in registry["components"]!.AsArray())
            {
                var id=component!["id"]!.GetValue<string>();
                if(!known.TryGetValue(id,out var trusted)||!actual.TryGetValue(id,out var owner))throw new InvalidDataException("Unbound enabled component: "+id);
                var hash=component["binarySha256"]!.GetValue<string>();
                if(owner["Sha256"]!.GetValue<string>()!=hash||!package.Artifacts.Any(artifact=>artifact.Sha256==hash&&artifact.SchemaId=="Binary.Dll.v1"))throw new InvalidDataException("Actual component binary not accepted: "+id);
                foreach(var (requested,provided) in new[]{("apiContracts","RequiredApiSignatures"),("timerOwners","LogicalTimerOwners"),("sourceRoles","SourceIds")})
                {
                    var allowed=trusted[provided]!.AsArray().Select(row=>row!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
                    if(component[requested]!.AsArray().Any(row=>!allowed.Contains(row!.GetValue<string>())))throw new InvalidDataException("Unsupported "+requested+" required by "+id);
                }
            }
            gates.Add(Gate("normal-adapter-capabilities","Validated","Every requested API, timer and source role is independently W01-qualified and its exact actual adapter binary is accepted.",new JsonObject{["profileSha256"]=profileArtifact.Sha256,["runtimeProofSha256"]=proofArtifact.Sha256,["components"]=registry["components"]!.AsArray().Count,["newStartupClaim"]=false}));
        }
        catch(Exception error){gates.Add(Gate("normal-adapter-capabilities","Unsupported",error.Message));}
    }
    static async Task QualifyPreparedClosureAsync(AcceptedCasePackage package,JsonObject resolved,JsonArray gates,string scratch,CancellationToken token)
    {
        try
        {
            var wrapperDescriptor=package.ReadCase()["workerAdapter"] as JsonObject??throw new InvalidDataException("Typed worker adapter and raw dependency binding index required.");
            var wrapper=package.Resolve(wrapperDescriptor).ReadDocument();var indexArtifact=package.Resolve(wrapper["historyBindings"]!.AsObject());
            var index=JsonNode.Parse(indexArtifact.ReadBytes())!.AsObject();if(index["schemaVersion"]!.GetValue<int>()!=1)throw new InvalidDataException("History binding schema version.");
            var manifestArtifact=package.Resolve(index["originalManifest"]!.AsObject());var manifest=JsonNode.Parse(manifestArtifact.ReadBytes())!.AsObject();
            var expected=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var entry in manifest["Entries"]!.AsArray())foreach(var prefix in new[]{"Trades","Warmup","OriginalProof"})
            {
                var sha=entry![prefix+"Sha256"]!.GetValue<string>();
                if(expected.TryGetValue(sha,out var previous)&&previous!=prefix)throw new InvalidDataException("Conflicting raw input kind.");expected[sha]=prefix;
            }
            var rows=index["entries"]!.AsArray();if(rows.Count is <1 or >4096||rows.Count!=expected.Count)throw new InvalidDataException("Raw dependency roster incomplete.");
            var declarations=new Dictionary<string,JsonObject>(StringComparer.Ordinal);long rawBytes=0;long maxBytes=0;
            foreach(var row in rows)
            {
                var item=row!.AsObject();var sha=item["sha256"]!.GetValue<string>();var length=item["bytes"]!.GetValue<long>();
                if(!expected.TryGetValue(sha,out var kind)||kind!=item["kind"]!.GetValue<string>()||item["archiveEntry"]!.GetValue<string>()!=sha||length is <1 or >134217728||!declarations.TryAdd(sha,item))throw new InvalidDataException("History raw declaration identity/kind/length.");
                rawBytes=checked(rawBytes+length);maxBytes=Math.Max(maxBytes,length);
            }
            if(rawBytes>8L*1024*1024*1024)throw new InvalidDataException("History raw disk budget exceeded.");
            var seen=new HashSet<string>(StringComparer.Ordinal);var bundles=index["bundles"]!.AsArray();if(bundles.Count is <1 or >64)throw new InvalidDataException("Bundle bound.");
            foreach(var descriptor in bundles)
            {
                var bundle=package.Resolve(descriptor!.AsObject());if(bundle.SchemaId!="Zip.PreparedHistoryInputs.v1"||bundle.Bytes>268435456)throw new InvalidDataException("Raw bundle codec/bound.");
                using var zip=new ZipArchive(new MemoryStream(bundle.ReadBytes(),writable:false),ZipArchiveMode.Read);
                if(zip.Entries.Count>4096)throw new InvalidDataException("ZIP entry count bound.");
                foreach(var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if(!declarations.TryGetValue(entry.FullName,out var declared)||declared["bundleSha256"]!.GetValue<string>()!=bundle.Sha256||entry.Length!=declared["bytes"]!.GetValue<long>()||!seen.Add(entry.FullName)||entry.ExternalAttributes>>16 is var mode&&(mode&0xf000)==0xa000)
                        throw new InvalidDataException("Unexpected, duplicate, symlink or unbounded ZIP dependency.");
                    await using var input=entry.Open();using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[65536];long actualLength=0;int read;
                    while((read=await input.ReadAsync(buffer,token))!=0){actualLength=checked(actualLength+read);if(actualLength>entry.Length)throw new InvalidDataException("Decompressed input exceeds bounded declaration.");digest.AppendData(buffer,0,read);}
                    var hash=Convert.ToHexStringLower(digest.GetHashAndReset());if(actualLength!=entry.Length||hash!=entry.FullName)throw new InvalidDataException("Actual extracted original length/hash differs.");
                }
            }
            if(seen.Count!=expected.Count)throw new InvalidDataException("Missing raw original bundle entry.");
            var preparations=resolved["reusablePreparation"]!.AsArray();if(preparations.Count!=1)throw new InvalidDataException("One qualified immutable feature cache required.");
            var preparation=preparations[0]!;var cacheArtifact=package.Resolve(preparation["artifact"]!.AsObject());var cache=JsonNode.Parse(cacheArtifact.ReadBytes())!.AsObject();
            if(cache["HistoricalManifestSha256"]!.GetValue<string>()!=manifestArtifact.Sha256||cache["ImplementationSha256"]!.GetValue<string>()!=preparation["implementationSha256"]!.GetValue<string>()||cache["Entries"]!.AsArray().Count!=manifest["Entries"]!.AsArray().Count)
                throw new InvalidDataException("Prepared feature cache does not match original manifest/implementation/roster.");
            var cachePath=Path.Combine(scratch,cacheArtifact.Sha256+".cache.json");await File.WriteAllBytesAsync(cachePath,cacheArtifact.ReadBytes(),token);
            var valueDate=DateOnly.Parse(resolved["time"]!["firstExchangeDate"]!.GetValue<string>(),CultureInfo.InvariantCulture);
            _=EsDailyPreparedHistoryFixture.Load(cachePath,cacheArtifact.Bytes,cacheArtifact.Sha256,manifestArtifact.Sha256,valueDate);
            var cached=cache["Entries"]!.AsArray().ToDictionary(row=>row!["Key"]!.GetValue<string>(),row=>row!["Result"]!,StringComparer.Ordinal);
            foreach(var row in manifest["Entries"]!.AsArray())
            {
                if(!cached.TryGetValue(row!["Key"]!.GetValue<string>(),out var entry)||entry["Summary"]!["Date"]!.GetValue<string>()!=row["Date"]!.GetValue<string>()||entry["Summary"]!["Contract"]!.GetValue<string>()!=row["Contract"]!.GetValue<string>()||entry["Summary"]!["SourceOrdinal"]!.GetValue<long>()!=row["OriginalRows"]!.GetValue<long>())throw new InvalidDataException("Prepared row source identity differs.");
                foreach(var key in new[]{"TradesSha256","WarmupSha256","OriginalProofSha256","SourceFormat","OriginalArchiveSha256s"})if(!JsonNode.DeepEquals(entry["Provenance"]![key],row[key]))throw new InvalidDataException("Prepared row raw provenance differs: "+key);
            }
            var expectedFeature="839e2ec3f909c663624c6e902608bc02a6022cc13bc73e046db51988ede480a7";
            if(cache["FeaturesSha256"]!.GetValue<string>()!=expectedFeature||cache["OriginalRows"]!.GetValue<long>()!=58426824)throw new InvalidDataException("Preserved feature equivalence proof differs.");
            gates.Add(Gate("prepared-history-raw-closure","Validated","All original raw/proof dependencies streamed from bounded immutable bundle entries and matched exact original cache/manifest lineage.",new JsonObject{["manifestSha256"]=manifestArtifact.Sha256,["bindingSha256"]=indexArtifact.Sha256,["rawFiles"]=seen.Count,["rawBytes"]=rawBytes,["maximumFileBytes"]=maxBytes,["bundles"]=bundles.Count,["originalRows"]=58426824,["calculations"]=0,["featureSha256"]=expectedFeature}));
        }
        catch(Exception error) when(error is not OperationCanceledException){gates.Add(Gate("prepared-history-raw-closure","Invalid",error.Message));}
    }
}
