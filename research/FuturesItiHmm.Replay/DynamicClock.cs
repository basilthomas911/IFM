using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record TickWave(Guid Id,string DcSourceId,int Direction,long DcNs,long CutoffNs,decimal Price,decimal DcPrice,
    decimal Threshold,StopAudit Stop,decimal? Target);
public sealed record ReplayFrame(ReplayTick Tick,IndicatorSnapshot Indicators,FuturesItiSignalV2ReadModel Detector,
    ReplayEvent LastEvent,ReplayEvent? AcceptedEvent,TickWave? Wave,ReplayWave? ClosedWave)
{
    public static ReplayFrame Create(ReplayTick tick,IndicatorSnapshot indicators,FuturesItiSignalV2ReadModel detector,
        ReplayEvent last,ReplayEvent? accepted,ResearchEpisode? wave,ReplayWave? closed=null)
        =>new(tick,indicators,detector,last,accepted,wave is null?null:new(wave.Id,wave.DcSourceId,wave.Direction,wave.DcNs,
            wave.CutoffNs,tick.Price,wave.DcPrice,wave.Threshold,wave.Stop!,ResearchDetector.Project(detector,tick.EventNs,tick.Price)),closed);
}
public sealed record DynamicSnapshot(string Source,string Session,long Order,long AtNs,decimal Price,string Wave,bool Dc,bool Native,
    long LastEventNs,string LastEventId,int LastMode,long HmmCount,double EventAge,double[] Raw,double[] LastEmission,
    int Context,int Direction,double[] Geometry,double[] Alpha,double[] NoMemoryAlpha,IndicatorSnapshot Indicators,
    WaveGeometry WaveGeometry,double[] Prior,double[] LogEmission,double LogEvidence)
{
    public double[] Features(HeadFamily family)=>WaveProtocol.Geometry(family,
        family==HeadFamily.GNoMemory?NoMemoryAlpha:Alpha,LastMode,Context,Direction,Raw,Geometry,EventAge,Native);
    public WaveRow Row(int label)=>new(Wave,Session,Source,Order,Dc,Native,label,Geometry[0],Geometry[1],[]);
}
public sealed class DynamicClock
{
    readonly HmmForwardFilter filter,noMemory; readonly double[] means,scales;readonly HashSet<string> accepted=[];
    HmmForwardStep? step,memoryless;
    public long Count=>filter.ObservationCount;
    public long Unavailable {get;private set;}
    public Dictionary<string,long> UnavailableReasons {get;}=new(StringComparer.Ordinal);
    public DynamicClock(HmmParameters model,double[] means,double[] scales,double[] occupancy)
    {
        if(means.Length!=7||scales.Length!=7||scales.Any(x=>!double.IsFinite(x)||x<1e-6)||means.Any(x=>!double.IsFinite(x)))throw new ArgumentException("Invalid HMM transform.");
        this.means=(double[])means.Clone();this.scales=(double[])scales.Clone();filter=new(model);
        noMemory=new(new(occupancy,Enumerable.Range(0,3).Select(_=>(double[])occupancy.Clone()).ToArray(),
            ParameterData.From(model).Events,ParameterData.From(model).Contexts,ParameterData.From(model).Means,ParameterData.From(model).Variances));
    }
    public DynamicSnapshot? Observe(ReplayFrame frame,long openNs)
    {
        if(frame.AcceptedEvent is {} e)
        {
            if(!accepted.Add(e.Id))throw new InvalidDataException("Duplicate event update.");
            var observation=new HmmObservation(e.CanonicalEvent,e.Context,e.Raw.Select((v,d)=>e.Mask[d]?(v-means[d])/scales[d]:double.NaN).ToArray(),e.Mask);
            step=filter.Observe(observation);memoryless=noMemory.Observe(observation);
        }
        if(frame.Wave is not {} wave)return null;
        if(step is null||frame.Tick.EventNs>=wave.CutoffNs||frame.Tick.EventNs<wave.DcNs)throw new InvalidDataException("Wave/clock chronology invalid.");
        var indicator=frame.Indicators;var adx=indicator.Adx;var atr=indicator.Atr;
        var di=adx?.Adx is not null?(adx.PlusDi+adx.MinusDi==0?0:(double)((adx.PlusDi-adx.MinusDi)/(adx.PlusDi+adx.MinusDi))):double.NaN;
        double[] raw=[wave.Direction,adx?.Adx is {} a?(double)(a/100):double.NaN,
            adx?.Change is {} c?(double)(c/100):double.NaN,di,
            atr>0&&indicator.Ema20.HasValue&&indicator.Ema50.HasValue?(double)((indicator.Ema20.Value-indicator.Ema50.Value)/atr.Value):double.NaN,
            atr>0&&indicator.Ema50.HasValue&&indicator.Ema200.HasValue?(double)((indicator.Ema50.Value-indicator.Ema200.Value)/atr.Value):double.NaN,
            frame.LastEvent.Raw[6]];
        if(raw.Any(x=>!double.IsFinite(x))){Missing("IndicatorsUnavailable");return null;}
        if(!wave.Target.HasValue){Missing("ProjectionUnavailable");return null;}
        double[] geometry=[(double)(wave.Direction*(wave.Price-wave.Stop.Stop)/wave.Threshold),
            (double)(wave.Direction*(wave.Target.Value-wave.Price)/wave.Threshold),wave.Stop.Tightened?1:0,
            (double)(wave.Direction*(wave.Stop.Extreme-wave.DcPrice)/wave.Threshold),
            Math.Clamp((double)(wave.CutoffNs-frame.Tick.EventNs)/(wave.CutoffNs-openNs),0,1)];
        if(geometry[0]<=0||geometry[1]<=0){Missing("InvalidUnresolvedGeometry");return null;}
        var age=(frame.Tick.EventNs-frame.LastEvent.AtNs)/1e9;
        return new($"{frame.LastEvent.Id[..frame.LastEvent.Id.LastIndexOf(':')]}:{frame.Tick.SourceRow}",frame.LastEvent.Session,
            frame.Tick.SourceRow,frame.Tick.EventNs,wave.Price,wave.Id.ToString(),frame.LastEvent.Id==wave.DcSourceId&&frame.Tick.SourceRow==SourceRow(wave.DcSourceId),
            frame.AcceptedEvent is not null,frame.LastEvent.AtNs,frame.LastEvent.Id,frame.LastEvent.CanonicalEvent,Count,age,raw,
            (double[])frame.LastEvent.Raw.Clone(),MarketContext.Classify(indicator),wave.Direction,geometry,step.Alpha.ToArray(),memoryless!.Alpha.ToArray(),
            indicator,new(wave.DcPrice,wave.Threshold,wave.Stop,wave.Target),step.Prior.ToArray(),step.LogEmission.ToArray(),step.LogEvidence);
    }
    void Missing(string reason){Unavailable++;UnavailableReasons[reason]=UnavailableReasons.GetValueOrDefault(reason)+1;}
    static long SourceRow(string id)=>long.Parse(id[(id.LastIndexOf(':')+1)..],System.Globalization.CultureInfo.InvariantCulture);
}
[Flags] public enum SampleReason { None=0,Dc=1,Native=2,Second=4,TargetTick=8,TargetTwoTicks=16,TargetTenth=32,
    TargetQuarter=64,StopTick=128,StopTwoTicks=256,StopTenth=512,StopQuarter=1024 }
public sealed class SnapshotUnion
{
    readonly Dictionary<string,(long Bucket,SampleReason Seen)> state=[];
    readonly HashSet<(string Wave,string Source)> emitted=[];
    public SampleReason Select(DynamicSnapshot snapshot)
    {
        if(emitted.Contains((snapshot.Wave,snapshot.Source)))return SampleReason.None;
        var prior=state.GetValueOrDefault(snapshot.Wave,(-1,SampleReason.None));var reason=SampleReason.None;
        if(snapshot.Dc)reason|=SampleReason.Dc;
        if(snapshot.Native)reason|=SampleReason.Native;
        long bucket=snapshot.AtNs/1_000_000_000L;if(bucket!=prior.Bucket)reason|=SampleReason.Second;
        var g=snapshot.Geometry;var targetGap=Math.Abs(snapshot.WaveGeometry.ProjectedExtension!.Value-snapshot.Price);var stopGap=Math.Abs(snapshot.Price-snapshot.WaveGeometry.Stop.Stop);
        (bool,SampleReason)[] predicates=[(targetGap<=.25m,SampleReason.TargetTick),(targetGap<=.5m,SampleReason.TargetTwoTicks),
            (g[1]<=.1,SampleReason.TargetTenth),(g[1]<=.25,SampleReason.TargetQuarter),(stopGap<=.25m,SampleReason.StopTick),
            (stopGap<=.5m,SampleReason.StopTwoTicks),(g[0]<=.1,SampleReason.StopTenth),(g[0]<=.25,SampleReason.StopQuarter)];
        foreach(var (hit,flag) in predicates)if(hit&&!prior.Seen.HasFlag(flag))reason|=flag;
        state[snapshot.Wave]=(bucket,prior.Seen|reason);
        if(reason!=SampleReason.None)emitted.Add((snapshot.Wave,snapshot.Source));return reason;
    }
}
