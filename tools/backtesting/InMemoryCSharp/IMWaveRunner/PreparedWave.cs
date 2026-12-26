using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Buffers.Binary;
using Ifm.SnapshotNativeTape;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace Ifm.InMemoryCSharp;

/// <summary>Decode the bounded original source and calibration once, before any replay. No lazy I/O.</summary>
public sealed class PreparedWave
{
    public PreparedContext<EsDailyStrategySnapshot> Context { get; }
    public ImmutableArray<NativeTapeRow> Source { get; }
    public ImmutableDictionary<string,NativeTapeRow> SourceByHash { get; }
    public ImmutableArray<(uint BidSize,uint AskSize)> QuoteSizes { get; }
    public ImmutableArray<(uint InstrumentId,ushort PublisherId)> SourceIdentities { get; }
    public PreparedPublicationDataset? Publications { get; }
    public ImmutableDictionary<long,double> Atr { get; }
    public string Contract { get; }
    public DateOnly Day { get; }
    public long OpeningNs { get; }
    public long PublishedIndicatorsNs { get; }
    public long BarEndNs { get; }
    public long RthOpenNs { get; }
    public long FlattenNs { get; }
    public double Ema20 { get; }
    public double Ema50 { get; }
    public double Ema200 { get; }
    public EsDailyField<EsDailyInstrumentSession> Instrument { get; }
    public ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot> Bindings { get; }
    public PreparedWave(PreparedContext<EsDailyStrategySnapshot> context):this(context,null,null){}
    public PreparedWave(PreparedContext<EsDailyStrategySnapshot> context,PreparedPublicationDataset? publications):this(context,publications,null){}
    public PreparedWave(PreparedContext<EsDailyStrategySnapshot> context,PreparedPublicationDataset? publications,ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>? bindings)
    {
        Context=context;Publications=publications;
        if(!context.Inputs.TryGetValue("Raw.DBN",out var original)||original.Sha256!=context.SourceSha256)
            throw new InvalidDataException("IM.SOURCE.ORIGINAL_REQUIRED");
        Source=NativeTapeDataContract.ReadOriginal(original.Bytes.ToArray());
        SourceByHash=Source.ToImmutableDictionary(r=>r.Hash,StringComparer.Ordinal);
        var sizes=ImmutableArray.CreateBuilder<(uint,uint)>(Source.Length);
        // Existing decoder verified DBN3/128-byte header/368-byte MBP10 records.
        // These original level-zero size fields were omitted by its older exit-only DTO.
        for(var i=0;i<Source.Length;i++){var level=original.Bytes.AsSpan(128+i*368+64,8);sizes.Add((BinaryPrimitives.ReadUInt32LittleEndian(level),BinaryPrimitives.ReadUInt32LittleEndian(level[4..])));}
        QuoteSizes=sizes.MoveToImmutable();
        var identities=ImmutableArray.CreateBuilder<(uint,ushort)>(Source.Length);for(var i=0;i<Source.Length;i++){var header=original.Bytes.AsSpan(128+i*368,8);identities.Add((BinaryPrimitives.ReadUInt32LittleEndian(header[4..]),BinaryPrimitives.ReadUInt16LittleEndian(header[2..])));}SourceIdentities=identities.MoveToImmutable();
        if(Source.Length>4096||Source.Length<context.StartExclusiveOrdinal||Source[(int)context.StartExclusiveOrdinal-1].Ordinal!=context.StartExclusiveOrdinal)
            throw new InvalidDataException("IM.SOURCE.PREFIX_REQUIRED");
        foreach(var row in context.Wave)
        {
            var actual=Source[checked((int)row.Ordinal-1)];
            if(actual.EventNs!=row.EventNs||actual.ReceiveNs!=row.AvailableNs||actual.Hash!=row.SourceRowHash||
                actual.TradePrice!=row.TradePrice||actual.Bid!=row.Bid||actual.Ask!=row.Ask||actual.Action[0]!=row.Action||actual.Size!=row.Size||
                row.ProviderSequence is{} suppliedSequence&&suppliedSequence!=actual.ProviderSequence)
                throw new InvalidDataException("IM.SOURCE.WAVE_NOT_ORIGINAL");
        }
        if(!context.Inputs.TryGetValue("calibration.json",out var calibration))throw new InvalidDataException("IM.SOURCE.CALIBRATION_REQUIRED");
        using var doc=JsonDocument.Parse(calibration.Bytes.AsMemory());var root=doc.RootElement;
        if(root.GetProperty("schema").GetString()!="ES.Daily.NativeFactCalibrationInput.v1"||root.GetProperty("classification").GetString()!="SyntheticControlled"||
            root.GetProperty("originalSourceSha256").GetString()!=context.SourceSha256)throw new InvalidDataException("IM.SOURCE.CALIBRATION_SOURCE");
        Atr=root.GetProperty("rows").EnumerateArray().ToImmutableDictionary(r=>r.GetProperty("rawOrdinal").GetInt64(),r=>r.GetProperty("atr14").GetDouble());
        if(Atr.Count>4096||Source.Any(r=>r.Action=="T"&&(!Atr.TryGetValue(r.Ordinal,out var n)||!double.IsFinite(n)||n<=0)))throw new InvalidDataException("IM.SOURCE.CALIBRATION_COVERAGE");
        var snapshot=context.OpeningSnapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
        var windows=context.OpeningSnapshots.SelectMany(s=>s.InstrumentSession.Value!.Windows.Value!.Items).Distinct().ToImmutableArray();
        Instrument=snapshot.InstrumentSession with{Value=snapshot.InstrumentSession.Value! with{Windows=EsDailyField<EsDailyWindowRoster>.Present(new(){Items=windows})}};
        Contract=snapshot.InstrumentSession.Value!.Contract.Value!;Day=DateOnly.ParseExact(snapshot.InstrumentSession.Value.ValueDate.Value!,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(root.GetProperty("contract").GetString()!=Contract||root.GetProperty("valueDate").GetString()!=Day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))throw new InvalidDataException("IM.SOURCE.CALIBRATION_SESSION");
        OpeningNs=Integer(snapshot.ObservationCut.Value!.ExchangeEventNs);RthOpenNs=Integer(snapshot.InstrumentSession.Value.RthStartNs);FlattenNs=Integer(snapshot.InstrumentSession.Value.FlattenNs);
        var indicators=snapshot.DcIndicators.Value??throw new InvalidDataException("IM.SOURCE.PREPARED_INDICATORS_REQUIRED");
        PublishedIndicatorsNs=Integer(indicators.PublishedNs);BarEndNs=Integer(indicators.BarEndNs);
        Ema20=Number(indicators.Ema20);Ema50=Number(indicators.Ema50);Ema200=Number(indicators.Ema200);
        if(publications is not null)foreach(var feed in publications.Document.Feed){if(feed.RawOrdinal<1||feed.RawOrdinal>Source.Length)throw new InvalidDataException("IM.PUBLICATIONS.ORIGINAL_ROW_REQUIRED");var row=Source[(int)feed.RawOrdinal-1];if(row.Action!="T"||row.EventNs!=feed.EventNs||row.ReceiveNs!=feed.AvailableNs||feed.Sequence!=row.Ordinal)throw new InvalidDataException("IM.PUBLICATIONS.ORIGINAL_CUT_MISMATCH");}
        Bindings=(bindings?.Values??context.OpeningSnapshots.AsEnumerable()).ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>
        {
            // Explicit wire-name migration only; the original sealed fixture is retained in Context.
            EsDailyField<EsDailyH2Manifest> Clock(EsDailyField<EsDailyH2Manifest> history)=>history.Value is{} h?h.ClockId.Value switch{
                "Bull.ATRmax10"=>history with{Value=h with{ClockId=EsDailyField<string>.Present(EsDailyNativeClockIdentity.Bull)}},
                "Bear.Fixed15"=>history with{Value=h with{ClockId=EsDailyField<string>.Present(EsDailyNativeClockIdentity.Bear)}},_=>history}:history;
            return s with{MorningBull=s.MorningBull.Value is{} mb?s.MorningBull with{Value=mb with{History=Clock(mb.History)}}:s.MorningBull,
                AfternoonBullFade=s.AfternoonBullFade.Value is{} ab?s.AfternoonBullFade with{Value=ab with{History=Clock(ab.History)}}:s.AfternoonBullFade,
                AfternoonBearExtension=s.AfternoonBearExtension.Value is{} ae?s.AfternoonBearExtension with{Value=ae with{History=Clock(ae.History)}}:s.AfternoonBearExtension};
        });
    }
    public static long Integer(EsDailyField<EsDailyNumber> field)=>long.Parse(field.Value?.ExactText??throw new InvalidDataException("IM.INTEGER_REQUIRED"),CultureInfo.InvariantCulture);
    public EsDailyField<EsDailyInstrumentSession> InstrumentAt(long rawOrdinal,long cut)
    {
        if(Publications is null)return Instrument;
        var context=Publications.FeedAt(rawOrdinal,cut)??throw new InvalidDataException("IM.PUBLICATIONS.EXACT_CONTEXT_CUT_REQUIRED");
        return Instrument with{SourceReceipt=Publications.SessionReceipt(context,Instrument.Value!.CalendarVersion.Value??PreparedPublicationDataset.Version)};
    }
    public static double Number(EsDailyField<EsDailyNumber> field)
    {
        var value=field.Value??throw new InvalidDataException("IM.NUMBER_REQUIRED");
        var number=value.NumericType==EsDailyNumericType.Float64?BitConverter.UInt64BitsToDouble(ulong.Parse(value.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)):double.Parse(value.ExactText!,CultureInfo.InvariantCulture);
        if(!double.IsFinite(number))throw new InvalidDataException("IM.FINITE_NUMBER_REQUIRED");return number;
    }
}
