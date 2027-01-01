using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Committed Portfolio/Fund standing authority; preparation is off-path and never supplied as arbitrary strategy approval.</summary>
[MessagePackObject]
public sealed record EsDailyExecutionGrant
{
    [Key(0)] public Guid GrantId { get; init; }
    [Key(1)] public int PortfolioId { get; init; }
    [Key(2)] public int FundId { get; init; }
    [Key(3)] public int BookId { get; init; }
    [Key(4)] public string AccountAlias { get; init; } = string.Empty;
    [Key(5)] public string Lane { get; init; } = string.Empty;
    [Key(6)] public Guid OwnerGeneration { get; init; }
    [Key(7)] public long GrantRevision { get; init; }
    [Key(8)] public long CommittedEventId { get; init; }
    [Key(9)] public string PolicyHash { get; init; } = string.Empty;
    [Key(10)] public DateTime ValidUntilUtc { get; init; }
    [Key(11)] public CapacityRequirements Envelope { get; init; } = new();
    [Key(12)] public decimal AvailableCash { get; init; }
    [Key(13)] public CapacityLimit[] Limits { get; init; } = [];
    [Key(14)] public int MaximumConsumedIntents { get; init; }
    [Key(15)] public long AuthorityEpoch { get; init; }
    [Key(16)] public decimal InitialAccountCash { get; init; }
    [Key(17)] public string ExactContract { get; init; } = string.Empty;
    [Key(18), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FinancialAuthorityReference[]? DeploymentAuthorities { get; init; }
    [Key(19), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyCapitalPolicy? CapitalPolicy { get; init; }
}
