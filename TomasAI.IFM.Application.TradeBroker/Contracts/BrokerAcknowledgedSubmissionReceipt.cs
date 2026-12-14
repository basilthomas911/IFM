namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Definitive initial acceptance/refusal, not an enqueue receipt, fill or financial posting.</summary>
public sealed record BrokerAcknowledgedSubmissionReceipt(bool AcceptedForProcessing, Guid OperationId,
    string BrokerOrderId, long OwnerEpoch, string Category, DateTime AcknowledgedAtUtc);
