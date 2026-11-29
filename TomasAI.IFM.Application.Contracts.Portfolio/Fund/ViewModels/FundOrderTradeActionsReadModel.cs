using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;

/// <summary>One backend decision; a disabled action includes its business reason.</summary>
[MessagePackObject]
public sealed record FundTradeActionEligibility
{
    [Key(0)] public bool Enabled { get; init; }
    [Key(1)] public string? Reason { get; init; }
}

/// <summary>Selection and projection revisions fence a copied set of action decisions.</summary>
[MessagePackObject]
public sealed record FundOrderTradeActionsReadModel
{
    [Key(0)] public int PortfolioId { get; init; }
    [Key(1)] public int FundId { get; init; }
    [Key(2)] public int OrderId { get; init; }
    [Key(3)] public int TradeId { get; init; }
    [Key(4)] public long OrderVersion { get; init; }
    [Key(5)] public long TradeVersion { get; init; }
    [Key(6)] public Dictionary<string, FundTradeActionEligibility> Actions { get; init; } = new(StringComparer.Ordinal);
}
