using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Sessions;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Synthetic contract/source checks with an explicit fake decoder, not
/// native handoff, original historical trade, seed or financial qualification.</summary>
public sealed partial class ReplaySessionPlanPreflightTests
{
    sealed class Decoder : IReplayMarketArchiveDecoder
    {
        internal readonly Dictionary<string, ReplayMarketFrame[]> Rows = new(StringComparer.Ordinal);
        internal int Reads;
        internal Func<ValueTask>? OnRead;
        public async IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream verifiedInput, string path, long length,
            string sha256, string dataset, uint source, TimeSpan budget, [EnumeratorCancellation] CancellationToken token = default)
        {
            Reads++; if (OnRead is not null) await OnRead();
            Assert.Equal("GLBX.MDP3", dataset); Assert.True(verifiedInput.CanRead);
            foreach (var row in Rows[path]) { token.ThrowIfCancellationRequested(); yield return row; }
        }
    }
    sealed class Fixture : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-session-preflight-" + Guid.NewGuid().ToString("N"));
        public readonly CmeFuturesMarketSessionCalendar Calendar;
        public readonly Decoder Decoder = new();
        public Fixture(IReadOnlyDictionary<DateOnly, TimeOnly>? closes = null)
        { Directory.CreateDirectory(Root); Calendar = new(earlyCloses: closes); }
        ReplayLocalFile File(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text); var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".json");
            System.IO.File.WriteAllBytes(path, bytes); return new(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        static long Ns(DateTimeOffset instant) => checked((instant.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        public ReplaySessionSlice Slice(DateOnly date, long ordinal = 1, DateOnly? expiry = null)
        {
            var bounds = Calendar.GetSession(date); var start = bounds.StartUtc.AddMinutes(5); var end = bounds.EndUtc;
            var expiration = expiry ?? new DateOnly(2026,12,18); var contract = FormattableString.Invariant($"ES{expiration:yyyyMMdd}");
            var symbol = expiration.Year == 2027 ? "ESH7" : "ESZ6"; const uint instrument = 42; const ushort publisher = 1;
            var native = File("synthetic native executable only"); var original = File("synthetic original definition only");
            var definitionJson = JsonSerializer.Serialize(new { hd = new { rtype = 19, publisher_id = publisher, instrument_id = instrument, ts_event = Ns(bounds.StartUtc.AddMinutes(-1)).ToString() },
                ts_recv = Ns(bounds.StartUtc.AddMinutes(-1)).ToString(), raw_symbol = symbol, asset = "ES", instrument_class = "F", security_update_action = "A",
                underlying_id = 0, contract_multiplier = 50, min_price_increment = "250000000", currency = "USD", exchange = "XCME",
                expiration = Ns(new DateTimeOffset(expiration.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))).ToString() });
            var prepared = File(JsonSerializer.Serialize(new { Version = 1, Dataset = "GLBX.MDP3", SourceSha256 = original.Sha256, Ordinal = 1, Json = definitionJson }) + "\n");
            var warmup = File("synthetic warmup evidence only");
            var quotes = File("synthetic quote archive only");
            Decoder.Rows.Add(quotes.Path, [new ReplayMarketFrame { Source = 1, Ordinal = 1, Instrument = instrument, Publisher = publisher, Schema = 2,
                AvailableNs = Ns(start), EventNs = Ns(start) - 2, ReceiveNs = Ns(start) - 1, Presence = 1,
                Bid = 7_400_000_000_000, Ask = 7_400_250_000_000, BidSize = 5, AskSize = 7 }]);
            var calendar = CalendarFile(date, start.AddMinutes(-1));
            var market = new ReplayEsDataset(1, native, original, new("GLBX.MDP3", original.Sha256, prepared.Path, prepared.Bytes, prepared.Sha256),
                warmup, new("GLBX.MDP3", warmup.Sha256, warmup.Path, warmup.Bytes, warmup.Sha256, contract, symbol, instrument, publisher, bounds.StartUtc.AddDays(-7), start),
                [new("es", 1, quotes.Path, quotes.Bytes, quotes.Sha256, bounds.StartUtc, end)], contract, symbol, instrument, publisher,
                date, bounds.StartUtc, start, end, EconomicCalendar: calendar, ReplayExecutable: native);
            return new(ordinal, Guid.NewGuid(), bounds, market);
        }
        public ReplayLocalFile CalendarFile(DateOnly date, DateTimeOffset asOf)
        {
            var rows = Enumerable.Range(-1, 3).Select(offset =>
            {
                var day = date.AddDays(offset); var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var fact = new EconomicCalendarsImportedCompleteEvent { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(),
                    EntityId = new(midnight,"ZZ","ImportEconomicCalendars"), ImportedDate = midnight, CountryCodes = ["US"], EconomicCalendars = [] };
                fact = fact with { DownloadOutcome = new() { Dataset = MarketDataDownloadDataset.EconomicCalendar, ValueDate = day, Scope = "US",
                    ImportCommandId = fact.CommandId, SourceTerminalEventId = fact.Id, RequestedAtUtc = asOf.UtcDateTime.AddMinutes(-2),
                    StartedAtUtc = asOf.UtcDateTime.AddMinutes(-2), FinishedAtUtc = asOf.UtcDateTime.AddMinutes(-1),
                    Status = MarketDataDownloadStatus.Completed, DownloadedRecordCount = 0, PersistedRecordCount = 0 } };
                return new ReplayEconomicCalendarImport.CalendarEvent(day, fact.DownloadOutcome.RequestedAtUtc, fact.DownloadOutcome.FinishedAtUtc,
                    fact.CommandId, fact.Id, fact.DownloadOutcome.ComputeHash(), 42+offset,1,$"market-data/economic-calendar/accepted/{fact.CommandId:N}",
                    typeof(EconomicCalendarsImportedCompleteEvent).AssemblyQualifiedName!,Convert.ToBase64String(new EventLogMessagePackCodec(compressed:true).Serialize(fact)));
            }).ToArray();
            return File(JsonSerializer.Serialize(new ReplayEconomicCalendarImport.CalendarArchive(1,"OriginalAcceptedEconomicCalendarEvents",asOf,rows)));
        }
        public ReplaySessionPlan Plan(params ReplaySessionSlice[] slices)
        {
            var first = slices[0].Market.ValueDate; var month = new DateOnly(first.Year, first.Month, 1);
            var entries = Enumerable.Range(month.AddMonths(-6).DayNumber,first.DayNumber-month.AddMonths(-6).DayNumber)
                .Select(DateOnly.FromDayNumber).Where(Calendar.IsTradingDate).Select(date => new { Date = date.ToString("yyyy-MM-dd"), Key = date.ToString("yyyy-MM-dd"), Contract = "ES20261218" }).ToArray();
            var history = File(JsonSerializer.Serialize(new { Version = "ES.Daily.LocalArchiveManifest.v1", HistoricalOnly = true, NetworkAccess = false,
                GuardCalibrationStart = month.AddMonths(-6).ToDateTime(TimeOnly.MinValue), GuardCalibrationEndExclusive = month.ToDateTime(TimeOnly.MinValue), Entries = entries }));
            return new(1,"ES.Daily.EmulatorResearch.v1",new(Guid.NewGuid(),1),first,slices[^1].Market.ValueDate,new('a',64),
                new("SyntheticOnly",101,701,"USD",50000m,"IntradayEsVariationMargin.v1"),
                [EsDailyStrategyKind.MorningBull,EsDailyStrategyKind.AfternoonBullFade,EsDailyStrategyKind.AfternoonBearExtension],history,slices);
        }
        public Task<ReplaySessionPlanPreflightReceipt> Validate(ReplaySessionPlan plan,CancellationToken token=default)
            => new ReplaySessionPlanPreflight(Calendar,Decoder,ExactInstrumentDefinition.Parse,SyntheticNormalizer).ValidateAsync(plan,TimeSpan.FromSeconds(10),token);
        static FuturesContractV3ReadModel SyntheticNormalizer(ExactInstrumentDefinition definition,string canonical,string? fallback,bool onTheRun,bool rollover)
        {
            // This fixture only proves plan orchestration with an explicitly
            // fake normalizer. Genuine engine economics have separate tests.
            var expiry=definition.Summary.MaturityDate!.Value;var at=new DateTimeOffset(expiry.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
            return new(canonical,"Synthetic normalizer",definition.Asset,definition.RawSymbol,"FUT",definition.Currency,definition.Exchange,
                definition.Summary.ContractMultiplier!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),expiry,onTheRun,rollover)
            {SchemaVersion=1,Dataset=definition.Dataset,PublisherId=definition.PublisherId,InstrumentId=definition.InstrumentId,RawSymbol=definition.RawSymbol,
                MultiplierValue=definition.Summary.ContractMultiplier,TickSize=.25m,ExpirationUtc=at,LastTradingUtc=at,
                MappingVersion="SyntheticUnitNormalizer.NotNativeQualification",DefinitionDigest=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(definition.Json)))};
        }
        public void Dispose() => Directory.Delete(Root,true);
    }
    [Fact]
    public async Task WeekendDstAndMonthTransitionKeepOneRunCapitalAndChronologicalHistoryWithoutClaimingRuntimeQualification()
    {
        using var f=new Fixture(); var friday=f.Slice(new(2026,10,30));var monday=f.Slice(new(2026,11,2),2);var plan=f.Plan(friday,monday);
        var result=await f.Validate(plan);
        Assert.Equal(plan.Identity,result.FrozenPlan.Identity);Assert.Same(plan.Account,result.FrozenPlan.Account);Assert.Equal(50000m,result.FrozenPlan.Account.InitialCapital);
        Assert.Equal(TimeSpan.FromHours(22),friday.ExchangeSession.StartUtc.TimeOfDay);Assert.Equal(TimeSpan.FromHours(23),monday.ExchangeSession.StartUtc.TimeOfDay);
        Assert.Equal(2,result.Sessions.Count);Assert.Equal(new DateOnly(2026,4,1),result.Sessions[0].GuardCalibrationStart);Assert.Equal(new DateOnly(2026,5,1),result.Sessions[1].GuardCalibrationStart);
        Assert.All(result.InitialHistoryValueDates,date=>Assert.True(date<plan.StartDate));Assert.Equal(2,f.Decoder.Reads);
        Assert.All(result.Sessions,day=>Assert.Equal(1,day.Quotes.ExecutableQuoteFrames));
        Assert.False(result.RuntimeHandoffQualified);Assert.False(result.IndicatorReadinessQualified);Assert.False(result.HistoricalTradeRoundTripsQualified);
    }
    [Fact]
    public async Task AuthoritativeEarlyCloseAndQuarterContractChangeArePreserved()
    {
        using(var f=new Fixture(new Dictionary<DateOnly,TimeOnly>{{new(2026,11,27),new(13,15)}}))
        {
            var slice=f.Slice(new(2026,11,27));var result=await f.Validate(f.Plan(slice));
            Assert.Equal(new DateTimeOffset(2026,11,27,18,15,0,TimeSpan.Zero),result.FrozenPlan.Sessions[0].Market.BusinessExclusiveEndUtc);
        }
        using(var f=new Fixture())
        {
            var old=f.Slice(new(2026,12,17));var next=f.Slice(new(2026,12,18),2,new(2027,3,19));
            var result=await f.Validate(f.Plan(old,next));Assert.Equal(new[]{"ES20261218","ES20270319"},result.Sessions.Select(value=>value.Contract));
        }
    }
    [Theory]
    [InlineData("missing")][InlineData("order")][InlineData("epoch")][InlineData("sequence")][InlineData("boundary")][InlineData("offset")][InlineData("capital")][InlineData("policy")]
    public async Task RefusesInvalidRunRosterAndSessionIdentityBeforeDecodingAnyQuotes(string fault)
    {
        using var f=new Fixture();var first=f.Slice(new(2026,11,4));var next=f.Slice(new(2026,11,5),2);var plan=f.Plan(first,next);
        plan=fault switch {
            "missing"=>plan with{Sessions=[first]},"order"=>plan with{Sessions=[next,first]},
            "epoch"=>plan with{Sessions=[first,next with{SessionEpoch=first.SessionEpoch}]},
            "sequence"=>plan with{Sessions=[first with{Sequence=2},next]},
            "boundary"=>plan with{Sessions=[first with{ExchangeSession=first.ExchangeSession with{EndUtc=first.ExchangeSession.EndUtc.AddHours(1)}},next]},
            "offset"=>plan with{Sessions=[first with{ExchangeSession=first.ExchangeSession with{StartUtc=first.ExchangeSession.StartUtc.ToOffset(TimeSpan.FromHours(-5))}},next]},
            "capital"=>plan with{Account=plan.Account with{InitialCapital=0}},_=>plan with{Strategies=[EsDailyStrategyKind.MorningBull]}};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Validate(plan));
        if(fault is not "epoch")Assert.Equal(0,f.Decoder.Reads);
    }
    [Fact]
    public async Task FreezesCallerCollectionsBeforeTheFirstAsynchronousArchiveRead()
    {
        using var f=new Fixture();var slice=f.Slice(new(2026,11,4));var mutable=new List<ReplaySessionSlice>{slice};var plan=f.Plan(slice) with{Sessions=mutable};
        f.Decoder.OnRead=()=>{mutable.Clear();return ValueTask.CompletedTask;};
        var result=await f.Validate(plan);Assert.Single(result.FrozenPlan.Sessions);Assert.Empty(mutable);
        Assert.Throws<NotSupportedException>(()=>((IList<ReplaySessionSlice>)result.FrozenPlan.Sessions).Clear());
    }
    [Theory]
    [InlineData("hash")][InlineData("raw-trades")][InlineData("instrument")][InlineData("crossed")][InlineData("size")][InlineData("outside")][InlineData("gap")]
    public async Task ExecutableCoverageRequiresVerifiedLocalMbp10AndActualMatchingBidAsk(string fault)
    {
        using var f=new Fixture();var slice=f.Slice(new(2026,11,4));var source=slice.Market.MarketArchives[0];var row=f.Decoder.Rows[source.Path][0];
        switch(fault)
        {
            case "hash":slice=slice with{Market=slice.Market with{MarketArchives=[source with{Sha256=new('0',64)}]}};break;
            case "raw-trades":row.Schema=0;row.Presence=2;break;
            case "instrument":row.Instrument++;break;
            case "crossed":row.Ask=row.Bid-250000000;break;
            case "size":row.BidSize=0;break;
            case "outside":row.AvailableNs+=86400L*1000000000;break;
            case "gap":slice=slice with{Market=slice.Market with{MarketArchives=[source with{CoverageExclusiveEndUtc=slice.Market.BusinessExclusiveEndUtc.AddTicks(-1)}]}};break;
        }
        f.Decoder.Rows[source.Path]=[row];
        var failure=await Assert.ThrowsAnyAsync<Exception>(()=>f.Validate(f.Plan(slice)));
        if(fault is "crossed" or "size" or "gap")Assert.IsType<ReplayNoCoverageException>(failure);
        else Assert.IsType<InvalidDataException>(failure);
    }
    [Theory]
    [InlineData("expiry")][InlineData("future-definition")][InlineData("calendar-future")][InlineData("calendar-payload")][InlineData("history-future")][InlineData("history-foreign-market")]
    public async Task FutureReferencesExpiredContractsAndForwardHistoryAreNotSilentlyAccepted(string fault)
    {
        using var f=new Fixture();var slice=f.Slice(new(2026,11,4),expiry:fault=="expiry"?new(2026,11,4):null);var plan=f.Plan(slice);
        if(fault=="future-definition")slice=slice with{Market=slice.Market with{InitialHistoryStartUtc=slice.Market.InitialHistoryStartUtc.AddHours(-1)}};
        if(fault=="calendar-future")slice=slice with{Market=slice.Market with{EconomicCalendar=f.CalendarFile(slice.Market.ValueDate,slice.Market.BusinessStartUtc.AddMinutes(1))}};
        if(fault=="calendar-payload")await System.IO.File.AppendAllTextAsync(slice.Market.EconomicCalendar!.Path," ");
        if(fault is "history-future" or "history-foreign-market")
        {
            var json=JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>(await System.IO.File.ReadAllTextAsync(plan.InitialHistoryManifest.Path))!;
            if(fault=="history-future")json["Entries"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Date="2026-11-04",Key="future",Contract="ES20261218"}));
            else json["Entries"]![0]!["Contract"]="NQ20261218";
            var bytes=Encoding.UTF8.GetBytes(json.ToJsonString());await System.IO.File.WriteAllBytesAsync(plan.InitialHistoryManifest.Path,bytes);
            plan=plan with{InitialHistoryManifest=plan.InitialHistoryManifest with{Bytes=bytes.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(bytes))}};
        }
        var failure=await Assert.ThrowsAnyAsync<Exception>(()=>f.Validate(plan with{Sessions=[slice]}));
        if(fault is "expiry" or "future-definition")Assert.IsType<ReplayNoCoverageException>(failure);
        else Assert.IsType<InvalidDataException>(failure);
    }
    [Fact]
    public async Task CancelledPreflightDoesNotDecodeOrProduceAnAcceptanceReceipt()
    {
        using var f=new Fixture();using var stop=new CancellationTokenSource();stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Validate(f.Plan(f.Slice(new(2026,11,4))),stop.Token));Assert.Equal(0,f.Decoder.Reads);
    }
}
