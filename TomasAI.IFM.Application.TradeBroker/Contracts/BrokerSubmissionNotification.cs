using MessagePack;
namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Original material operation correlation, never the latest signal.</summary>
[MessagePackObject]
public sealed record BrokerSubmissionContext(
 [property: Key(0)] Guid RunId, [property: Key(1)] string WorkflowId,
 [property: Key(2)] string SourceEventId, [property: Key(3)] string Broker,
 [property: Key(4)] BrokerEnvironment Environment, [property: Key(5)] string AccountAlias,
 [property: Key(6)] Guid OwnerGeneration, [property: Key(7)] long BrokerOwnerEpoch,
 [property: Key(8)] Guid OperationId, [property: Key(9)] string Contract,
 [property: Key(10)] int? SignedQuantity, [property: Key(11)] DateTime RequestedAtUtc,
 [property: Key(12)] Guid TechnicalRequestId = default);

public enum BrokerSubmissionFailureCertainty : byte { DefiniteRejected=1, DefiniteNotSubmitted=2, OutcomeUnknown=3 }

[Union(0, typeof(OrderSubmissionAcceptedEvent))]
[Union(1, typeof(OrderSubmissionFailedEvent))]
public interface IBrokerSubmissionNotification {
 Guid NotificationId { get; }
 BrokerSubmissionContext Context { get; }
 DateTime OccurredAtUtc { get; }
}

/// <summary>Authoritative broker acceptance, not dispatch/enqueue, fill or cash posting.</summary>
[MessagePackObject]
public sealed record OrderSubmissionAcceptedEvent(
 [property: Key(0)] Guid NotificationId, [property: Key(1)] BrokerSubmissionContext Context,
 [property: Key(2)] string BrokerOrderId, [property: Key(3)] string EvidenceId,
 [property: Key(4)] DateTime OccurredAtUtc, [property: Key(5)] string Category) : IBrokerSubmissionNotification
{
 [Key(6)] public int SchemaVersion {get;init;}=1;
}

/// <summary>Failed submission/wait. OutcomeUnknown does not establish rejection or flatness.</summary>
[MessagePackObject]
public sealed record OrderSubmissionFailedEvent(
 [property: Key(0)] Guid NotificationId, [property: Key(1)] BrokerSubmissionContext Context,
 [property: Key(2)] BrokerSubmissionFailureCertainty Certainty, [property: Key(3)] string Code,
 [property: Key(4)] string Explanation, [property: Key(5)] string? BrokerOrderId,
 [property: Key(6)] string EvidenceId, [property: Key(7)] DateTime OccurredAtUtc) : IBrokerSubmissionNotification
{
 [Key(8)] public int SchemaVersion {get;init;}=1;
}
