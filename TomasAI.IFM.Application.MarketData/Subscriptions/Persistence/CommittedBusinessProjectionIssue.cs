namespace TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;

/// <summary>A retained rejection of an original committed business source. A
/// receipt does not turn this source into a successful projection.</summary>
public sealed record CommittedBusinessProjectionIssue(long EventStreamId, long EventVersion,
    long StreamVersion, string EventName, Guid CommandId, string ReasonCode, string Detail);
