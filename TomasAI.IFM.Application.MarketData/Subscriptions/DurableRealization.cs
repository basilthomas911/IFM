using MessagePack;

namespace TomasAI.IFM.Application.MarketData.Subscriptions;

/// <summary>Worker acknowledgement of one complete committed intent revision, including all selected legs.</summary>
[MessagePackObject]
public sealed record DurableRealization(
    [property: Key(0)] long Revision,
    [property: Key(1)] Guid GenerationId,
    [property: Key(2)] bool AllRoutesReady);
