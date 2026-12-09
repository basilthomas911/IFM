using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Durable delayed dispatch intent. It is not an acknowledgement or a fill.</summary>
public sealed record EmulatorPendingBrokerOperation(Guid OperationId, string InputHash, DateTime DueAtUtc,
    FrameworkOrderRequest? Place, FrameworkLimitUpdate? Modify, FrameworkCancelRequest? Cancel);
