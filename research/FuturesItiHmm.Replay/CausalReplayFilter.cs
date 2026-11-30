namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record Filtered(ReplayEvent Event,HmmObservation Standardized,HmmForwardStep Forward,
    double[]? CausalHead,HeadRow? HeadRow,ReplayWave? Wave);

/// <summary>Forecast features depend only on the event and forward prefix. Eventual labels annotate training/metrics,
/// never whether an otherwise input-ready historical forecast can be calculated.</summary>
public static class CausalReplayFilter
{
    public static IEnumerable<Filtered> Filter(ReplayResult replay,HmmParameters model,double[] means,double[] scales)
    {
        var filter=new HmmForwardFilter(model);var waves=replay.Waves.ToDictionary(w=>w.Id);var ids=new HashSet<string>();
        foreach(var e in replay.Events)
        {
            if(!ids.Add(e.Id))throw new InvalidDataException("Duplicate source event identity.");
            var standardized=new HmmObservation(e.CanonicalEvent,e.Context,e.Raw.Select((v,d)=>e.Mask[d]?(v-means[d])/scales[d]:double.NaN).ToArray(),e.Mask);
            var forward=filter.Observe(standardized);
            var features=e.Geometry is not null&&e.Unavailable is null&&e.WaveId.HasValue
                ?HeadSchema.Compose(forward.Alpha.ToArray(),e.CanonicalEvent,e.Context,e.Direction,e.Raw,e.Geometry):null;
            ReplayWave? wave=e.WaveId is {} id?waves.GetValueOrDefault(id):null;HeadRow? row=null;
            if(features is not null&&wave?.Label is {} y&&BeforeTerminal(e,wave))
                row=new(wave.Id.ToString(),e.Session,e.DcAnchor,y,features);
            yield return new(e,standardized,forward,features,row,wave);
        }
    }
    static bool BeforeTerminal(ReplayEvent e,ReplayWave wave)
    {
        if(wave.TerminalNs is not {} terminalNs)throw new InvalidDataException("Resolved label needs a terminal boundary.");
        if(wave.TerminalSourceId is not {} terminalId)return e.AtNs<terminalNs;
        var eventSplit=e.Id.LastIndexOf(':');var terminalSplit=terminalId.LastIndexOf(':');
        if(eventSplit<0||terminalSplit<0||e.Id[..eventSplit]!=terminalId[..terminalSplit]
            ||!long.TryParse(e.Id[(eventSplit+1)..],out var row)||!long.TryParse(terminalId[(terminalSplit+1)..],out var terminalRow))
            throw new InvalidDataException("Ambiguous terminal source order.");
        return e.AtNs<=terminalNs&&row<terminalRow;
    }
}
