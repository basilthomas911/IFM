using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record EsDailyPressureBar([property: Key(0)] long EndNs, [property: Key(1)] double Close,
    [property: Key(2)] double Volume, [property: Key(3)] double AbsoluteChange, [property: Key(4)] double GapVolume);

[MessagePackObject]
public sealed record EsDailyPriceVolumeState([property: Key(0)] long FirstSourceEndNs,
    [property: Key(1)] EsDailyPressureBar[] Bars);
