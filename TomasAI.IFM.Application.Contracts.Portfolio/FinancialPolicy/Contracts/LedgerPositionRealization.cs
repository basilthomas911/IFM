using MessagePack;
namespace TomasAI.IFM.Domain.Portfolio.Shared.Financial;
/// <summary>Matched closed quantity and original valuation owner, derived from confirmed fill history.</summary>
[MessagePackObject] public sealed record LedgerPositionRealization([property:Key(0)] int OpeningOrderId,
    [property:Key(1)] int PriorContracts,[property:Key(2)] int ClosedContracts);
