using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace IFM.Qualification.EsDailyLiveSource;

public sealed record LiveBoundaryAttestation(string BoundaryIdentityModel,LiveRawTradeTail OriginalPrefixTail,
    LiveRawTradeTail MatchedReplayTail,long ReceiveTimestampDeltaNs);

/// <summary>Cold prefix and SDK replay meet at an exact, unique exchange-event identity.
/// Both receiver observations remain unchanged. No historical event is executable strategy intent.</summary>
public sealed class LiveSourceBoundary
{
    public const string IdentityModel="IN04.UniqueExchangeTradeBoundary.v2";
    readonly LiveRawTradeTail tail;
    readonly long lastPrefixOrdinal;
    readonly LivePrefixTrade[] sameTimestampPrefix;
    int nextOverlap;
    public bool TailMatched { get; private set; }
    public bool ReplayComplete { get; private set; }
    public LiveBoundaryAttestation? Attestation { get; private set; }
    public LiveSourceBoundary(IReadOnlyList<LivePrefixTrade> prefix,LiveRawTradeTail tail)
    {
        if (prefix.Count == 0) throw new InvalidDataException("LIVE.PINNED_PREFIX_REQUIRED");
        this.tail = tail;lastPrefixOrdinal=prefix[^1].Ordinal;
        var last=prefix[^1];
        if(last.EventNs!=tail.EventNs||last.ReceiveNs!=tail.ReceiveNs||last.SourceSequence!=tail.Sequence||last.Price!=tail.Price||last.Size!=tail.Size||tail.PublisherId==0||tail.InstrumentId==0||tail.EventNs<=0||tail.ReceiveNs<tail.EventNs||tail.Price<=0||tail.Size<=0)throw new InvalidDataException("LIVE.RAW_PREFIX_TAIL_CONFLICT");
        // Receive timestamps identify capture observations, not exchange events.
        // A second receipt cannot make an ambiguous exchange identity unique.
        var overlap = new List<LivePrefixTrade>();
        var identities = new HashSet<(long Sequence,decimal Price,long Size)>();
        foreach (var row in prefix) if (row.EventNs==tail.EventNs)
        {
            if (!identities.Add((row.SourceSequence,row.Price,row.Size)))
                throw new InvalidDataException("LIVE.PREFIX_TAIL_AMBIGUOUS");
            overlap.Add(row);
        }
        sameTimestampPrefix=overlap.ToArray();
    }
    public long ReplayStartNs => tail.EventNs;
    public long LastPrefixOrdinal => lastPrefixOrdinal;
    public bool AcceptTrade(in TradeRecord64 trade)
    {
        if (ReplayComplete) return true;
        var ns = trade.Header.EventTimestampNanoseconds;
        if (ns < ReplayStartNs) return false;
        if(ns<=0||trade.Header.ReceiveTimestampNanoseconds<ns||!LiveWireTradeRules.IsUsableNewTrade(trade))
            throw new InvalidDataException("LIVE.REPLAY_RECEIPT_TIME_OR_ACTION_INVALID");
        if (!TailMatched)
        {
            // Timestamp-inclusive replay can begin with earlier already-captured
            // trades at the tail's nanosecond. Ignore only exact known coordinates,
            // in original order, until the unique tail itself is authenticated.
            for (var index=0;index<sameTimestampPrefix.Length;index++)
                if (Matches(trade,sameTimestampPrefix[index]))
                {
                    if(index<nextOverlap)throw new InvalidDataException("LIVE.REPLAY_PREFIX_TUPLE_DUPLICATE_OR_OUT_OF_ORDER");
                    nextOverlap=index+1;
                    TailMatched=index==sameTimestampPrefix.Length-1;
                    if(TailMatched)Attestation=new(IdentityModel,tail,
                        new(ns,trade.Header.ReceiveTimestampNanoseconds,trade.Header.Sequence,trade.Header.PublisherId,trade.Header.InstrumentId,trade.Price/1_000_000_000m,trade.Size),
                        checked(trade.Header.ReceiveTimestampNanoseconds-tail.ReceiveNs));
                    return false;
                }
            throw Conflict(trade);
        }
        if (ns==ReplayStartNs)
            foreach(var known in sameTimestampPrefix)
                if(Matches(trade,known))throw new InvalidDataException("LIVE.REPLAY_PREFIX_TAIL_DUPLICATE");
        return true;
    }
    public void CompleteReplay()
    {
        if (!TailMatched || Attestation is null || ReplayComplete) throw new InvalidDataException("LIVE.REPLAY_BOUNDARY_UNVERIFIED");
        ReplayComplete = true;
    }
    bool Matches(in TradeRecord64 trade,LivePrefixTrade row)
    {
        return trade.Header.PublisherId == tail.PublisherId && trade.Header.InstrumentId == tail.InstrumentId &&
            trade.Header.Sequence == row.SourceSequence && trade.Header.EventTimestampNanoseconds == row.EventNs &&
            trade.Price / 1_000_000_000m == row.Price && trade.Size == row.Size;
    }
    InvalidDataException Conflict(in TradeRecord64 trade)
    {
        var reason=trade.Header.PublisherId!=tail.PublisherId?"Publisher":trade.Header.InstrumentId!=tail.InstrumentId?"Instrument":
            trade.Header.EventTimestampNanoseconds!=tail.EventNs?"EventNs":
            trade.Header.Sequence!=tail.Sequence?"Sequence":trade.Price/1_000_000_000m!=tail.Price?"Price":trade.Size!=tail.Size?"Size":"UnknownOverlap";
        return new($"LIVE.REPLAY_PREFIX_TAIL_CONFLICT[{reason}] actualEventNs={trade.Header.EventTimestampNanoseconds}; expectedEventNs={tail.EventNs}; actualReceiveNs={trade.Header.ReceiveTimestampNanoseconds}; expectedReceiveNs={tail.ReceiveNs}; actualSequence={trade.Header.Sequence}; expectedSequence={tail.Sequence}; actualPublisher={trade.Header.PublisherId}; expectedPublisher={tail.PublisherId}; actualInstrument={trade.Header.InstrumentId}; expectedInstrument={tail.InstrumentId}; actualPriceNanounits={trade.Price}; expectedPriceNanounits={tail.Price*1_000_000_000m}; actualSize={trade.Size}; expectedSize={tail.Size}; actualFlags={trade.Header.Flags}; actualSchema={trade.Header.SourceSchema}; actualKind={(byte)trade.Header.RecordKind}; actualAction={trade.Action}; knownOverlapCount={sameTimestampPrefix.Length}; nextOverlap={nextOverlap}");
    }
}

/// <summary>One synchronous same-row milestone slot. An actual emitted ITI covers that source
/// row; otherwise the original milestone is forwarded unchanged. There is no intent queue.</summary>
public sealed class LiveMilestoneCoalescer(IEsDailyNativePriceObservationIngress actual) : IEsDailyNativePriceObservationIngress
{
    GenerateFuturesItiSignalCommand? source;
    EsDailyFactOnlyNativePublication? publication;
    public int CoveredByActualIti { get; private set; }
    public int ForwardedMilestones { get; private set; }
    public EsDailySnapshotIngressReceipt Enqueue(GenerateFuturesItiSignalCommand value, EsDailyFactOnlyNativePublication facts, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (source is not null) throw new InvalidOperationException("LIVE.UNRESOLVED_SAME_ROW_MILESTONE");
        source = value; publication = facts;
        return new("SameRowPendingActualProducer", 0, 0);
    }
    public void CompleteRow(bool actualItiPublished, bool executable, CancellationToken token = default)
    {
        var s = source; var p = publication; source = null; publication = null;
        if (s is null) return;
        if (actualItiPublished) { CoveredByActualIti++; return; }
        if (executable) { actual.Enqueue(s, p!, token); ForwardedMilestones++; }
    }
}

public static class LiveSourceWindow
{
    public static bool IsRth(DateTimeOffset now, DateOnly date)
    {
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var time = TimeOnly.FromDateTime(local.DateTime);
        return DateOnly.FromDateTime(local.DateTime) == date && time >= new TimeOnly(9, 30) && time < new TimeOnly(15, 45);
    }
    public static bool IsFresh(long eventNs, DateTimeOffset now) => eventNs > 0 &&
        now.UtcTicks - DateTime.UnixEpoch.Ticks - eventNs / 100 is >= 0 and <= 20_000_000;
    public static bool IsPreparedRth(DateTimeOffset now,DateOnly date,long openNs,long flattenNs,bool tradingSession,TimeSpan duration)
    {
        var ns=checked((now.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
        return tradingSession&&IsRth(now,date)&&duration>=TimeSpan.Zero&&openNs>0&&flattenNs>openNs&&ns>=openNs&&ns+duration.Ticks*100<flattenNs;
    }
}

public static class LiveWireTradeRules
{
 public static bool IsUsableNewTrade(in TradeRecord64 trade)=>trade.Action is (byte)'A' or (byte)'F' or (byte)'T'
  &&trade.Header.EventTimestampNanoseconds>0&&trade.Header.ReceiveTimestampNanoseconds>0&&(trade.Header.Flags&4)==0&&(trade.DbnFlags&8)==0;
}


