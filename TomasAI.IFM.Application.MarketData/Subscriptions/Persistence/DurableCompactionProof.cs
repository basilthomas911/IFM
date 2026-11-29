namespace TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;

/// <summary>Identifies an exact prior owner whose absence requires durable retirement evidence.</summary>
public sealed record DurableCompactionRequest(string SourceId, DurableSubscriptionOwner Owner);

/// <summary>A SQL replay fence for a terminal authority absent at the requested snapshot revision.</summary>
public sealed record DurableCompactionProof(string SourceId, long SourceVersion, Guid SourceEventId, string FactDigest);
