using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record EsDailySourceTuple([property: Key(0)] long Ordinal,
    [property: Key(1)] long EventNs, [property: Key(2)] decimal Price);

/// <summary>Measurements only: no assignment, guard, window, pressure or eligibility admission.</summary>
public static class EsDailyWaveSourceFacts
{
    public static EsDailySourceTuple Tuple(EsDailySourceFrame frame) => new(frame.OriginalSourceOrdinal ?? frame.Ordinal, frame.EventNs, frame.Price);

    public static EsDailyWaveCheckpoint Observe(EsDailyWaveCheckpoint wave, EsDailySourceFrame frame)
    {
        if (frame.Ordinal <= wave.DcOrdinal || wave.SourceFactsCompleteSinceDc != true) return wave;
        bool Crossed(double f) => wave.Direction > 0
            ? (double)frame.Price >= (double)wave.DcPrice + f * wave.Threshold
            : (double)frame.Price <= (double)wave.DcPrice - f * wave.Threshold;
        var first15=wave.First15Crossing is null&&Crossed(.15);
        var first25=wave.First25Crossing is null&&Crossed(.25);
        var firstHalf=wave.FirstHalfCrossing is null&&Crossed(.5);
        if(!first15&&!first25&&!firstHalf)return wave;
        var tuple = Tuple(frame);
        return wave with
        {
            First15Crossing = first15 ? tuple : wave.First15Crossing,
            First25Crossing = first25 ? tuple : wave.First25Crossing,
            FirstHalfCrossing = firstHalf ? tuple : wave.FirstHalfCrossing
        };
    }
}
