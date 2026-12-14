namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

/// <summary>Only definitive initial broker decisions are receipts. Ambiguous communication throws and must be reconciled.</summary>
public sealed record FrameworkAcknowledgedSubmissionReceipt(bool AcceptedForProcessing, Guid OperationId,
    string BrokerOrderId, long OwnerEpoch, string Category, DateTime AcknowledgedAtUtc);
