using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ifm.InMemoryCSharp;

public sealed record InputPin(string Path, string Sha256, long MaximumBytes);
public sealed record PreparedInput(string Sha256, ImmutableArray<byte> Bytes);
public readonly record struct WaveObservation(long Ordinal, long EventNs, long AvailableNs, char Action,
    decimal TradePrice, long Size, decimal Bid, decimal Ask, long? ProviderSequence, string SourceRowHash);
public sealed record PreparedLimits(long ContextBytes=64*1024*1024, long WaveBytes=8*1024*1024, int MaximumRows=65536);

/// <summary>Caller supplies the unchanged contracts' snapshot decoder once at load; replay performs no input I/O.</summary>
public sealed class PreparedContext<TSnapshot>
{
    public string CaseId { get; }
    public string SourceSha256 { get; }
    public string Classification { get; }
    public long StartExclusiveOrdinal { get; }
    public ImmutableArray<TSnapshot> OpeningSnapshots { get; }
    public ImmutableArray<WaveObservation> Wave { get; }
    public ImmutableDictionary<string, PreparedInput> Inputs { get; }
    public long LoadedBytes { get; }
    internal PreparedContext(string id,string source,long start,ImmutableArray<TSnapshot> snapshots,
        ImmutableArray<WaveObservation> wave,ImmutableDictionary<string,PreparedInput> inputs,long bytes)
    {CaseId=id;SourceSha256=source;Classification="SyntheticControlled";StartExclusiveOrdinal=start;OpeningSnapshots=snapshots;Wave=wave;Inputs=inputs;LoadedBytes=bytes;}
    public WaveCursor CreateCursor()=>new(Wave,StartExclusiveOrdinal);
    public PreparedContext<TSnapshot> WithOverlay(int index,Func<WaveObservation,WaveObservation> overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        var changed=overlay(Wave[index]);var old=Wave[index];
        // Faults may alter observations, not the original source cursor/order or causal availability.
        if(changed.Ordinal!=old.Ordinal||changed.EventNs!=old.EventNs||changed.AvailableNs!=old.AvailableNs)
            throw new InvalidDataException("IM.OVERLAY.CURSOR_IDENTITY_CHANGED");
        return new(CaseId,SourceSha256,StartExclusiveOrdinal,OpeningSnapshots,Wave.SetItem(index,changed),Inputs,LoadedBytes);
    }
}

public static class PreparedContextLoader
{
    public static PreparedContext<T> Load<T>(InputPin casePin,InputPin tapePin,IReadOnlyDictionary<string,InputPin> otherInputs,
        Func<JsonElement,T> decodeSnapshot,PreparedLimits? limits=null)
    {
        limits??=new();ArgumentNullException.ThrowIfNull(decodeSnapshot);
        if(limits.ContextBytes<=0||limits.WaveBytes<=0||limits.MaximumRows<=0)throw new ArgumentOutOfRangeException(nameof(limits));
        long total=0;var inputs=ImmutableDictionary.CreateBuilder<string,PreparedInput>(StringComparer.Ordinal);
        byte[] Read(string key,InputPin pin)
        {
            if(pin.MaximumBytes<=0||!Hash(pin.Sha256))throw new InvalidDataException("IM.INPUT.PIN_REQUIRED");
            // Read a held file, bound before allocation and again after reading to reject growth.
            using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var length=stream.Length;if(length<=0||length>pin.MaximumBytes||length>int.MaxValue||length>limits.ContextBytes-total)
                throw new InvalidDataException("IM.INPUT.BYTE_LIMIT");
            var bytes=new byte[(int)length];stream.ReadExactly(bytes);if(stream.ReadByte()!=-1)throw new InvalidDataException("IM.INPUT.CHANGED_LENGTH");
            if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("IM.INPUT.HASH_MISMATCH: "+key);
            total=checked(total+length);inputs.Add(key,new(pin.Sha256,ImmutableArray.CreateRange(bytes)));return bytes;
        }
        using var caseDoc=JsonDocument.Parse(Read("case",casePin));using var tapeDoc=JsonDocument.Parse(Read("wave",tapePin));
        var c=caseDoc.RootElement;var t=tapeDoc.RootElement;
        if(c.GetProperty("profile").GetString()!="ApplicationLifecycle"||
            c.GetProperty("provenance").GetProperty("classification").GetProperty("value").GetString()!="SyntheticControlled"||
            t.GetProperty("schema").GetString()!="EsDailySyntheticControlledFutureTape.v1"||t.GetProperty("classification").GetString()!="SyntheticControlled"||
            t.GetProperty("financialOutputsInjected").GetBoolean()||t.GetProperty("nativeExtensionEventsInjected").GetBoolean())
            throw new InvalidDataException("IM.INPUT.SOURCE_CLASSIFICATION");
        var source=t.GetProperty("originalSourceSha256").GetString()!;if(!Hash(source))throw new InvalidDataException("IM.INPUT.SOURCE_HASH");
        var manifests=c.GetProperty("causalSourceManifests").EnumerateArray().ToArray();
        if(!manifests.Any(m=>m.GetProperty("contentSha256").GetString()==tapePin.Sha256&&m.GetProperty("id").GetString()=="complete-future-tape.json")||
            !manifests.Any(m=>m.GetProperty("contentSha256").GetString()==source&&m.GetProperty("id").GetString()=="Raw.DBN"))
            throw new InvalidDataException("IM.INPUT.CASE_SOURCE_BINDING");
        foreach(var pair in otherInputs)
        {
            if(!manifests.Any(m=>m.GetProperty("id").GetString()==pair.Key&&m.GetProperty("contentSha256").GetString()==pair.Value.Sha256))
                throw new InvalidDataException("IM.INPUT.MANIFEST_BINDING: "+pair.Key);
            Read(pair.Key,pair.Value);
        }
        var snapshots=c.GetProperty("snapshots").EnumerateArray().Select(decodeSnapshot).ToImmutableArray();
        if(snapshots.Length!=4)throw new InvalidDataException("IM.INPUT.FOUR_TARGETS_REQUIRED");
        var start=t.GetProperty("startExclusiveOrdinal").GetInt64();var end=t.GetProperty("endInclusiveOrdinal").GetInt64();
        var rows=t.GetProperty("records");if(rows.GetArrayLength()>limits.MaximumRows||rows.GetArrayLength()*320L>limits.WaveBytes)
            throw new InvalidDataException("IM.INPUT.WAVE_LIMIT");
        var wave=ImmutableArray.CreateBuilder<WaveObservation>(rows.GetArrayLength());long ordinal=start,eventNs=0,available=0;
        foreach(var r in rows.EnumerateArray())
        {
            var action=r.GetProperty("action").GetString();var hash=r.GetProperty("hash").GetString()!;
            var v=new WaveObservation(r.GetProperty("ordinal").GetInt64(),r.GetProperty("eventNs").GetInt64(),r.GetProperty("receiveNs").GetInt64(),
                action is{Length:1}?action[0]:'?',r.GetProperty("tradePrice").GetDecimal(),r.GetProperty("size").GetInt64(),r.GetProperty("bid").GetDecimal(),r.GetProperty("ask").GetDecimal(),r.TryGetProperty("providerSequence",out var sequence)?sequence.GetInt64():null,hash);
            if(v.Ordinal!=ordinal+1||v.EventNs<=0||v.EventNs<eventNs||v.AvailableNs<v.EventNs||v.AvailableNs<available||v.Action is not('M' or 'T')||
                v.Bid<=0||v.Ask<v.Bid||v.Bid%.25m!=0||v.Ask%.25m!=0||v.ProviderSequence<0||!Hash(hash)||
                (v.Action=='T'&&(v.TradePrice<=0||v.TradePrice%.25m!=0||v.Size<=0)))throw new InvalidDataException("IM.INPUT.WAVE_ORDER_OR_VALUE");
            wave.Add(v);ordinal=v.Ordinal;eventNs=v.EventNs;available=v.AvailableNs;
        }
        if(wave.Count==0||ordinal!=end)throw new InvalidDataException("IM.INPUT.WAVE_ENDPOINT");
        return new(c.GetProperty("caseId").GetString()!,source,start,snapshots,wave.MoveToImmutable(),inputs.ToImmutable(),total);
    }
    static bool Hash(string? value)=>value is{Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>Only released observations are readable. Equal-time records preserve declared ordinal order.</summary>
public sealed class WaveCursor
{
    readonly ImmutableArray<WaveObservation> wave;int next;long cut;
    internal WaveCursor(ImmutableArray<WaveObservation> wave,long start){this.wave=wave;LastOrdinal=start;}
    public int ReleasedCount=>next;
    public long LastOrdinal{get;private set;}
    public long? NextAvailableNs=>next<wave.Length?wave[next].AvailableNs:null;
    public void AdvanceCut(long availableNs){if(availableNs<cut)throw new InvalidOperationException("IM.CURSOR.REGRESSION");cut=availableNs;}
    public bool TryRelease(out WaveObservation observation)
    {if(next>=wave.Length||wave[next].AvailableNs>cut){observation=default;return false;}observation=wave[next++];LastOrdinal=observation.Ordinal;return true;}
}
