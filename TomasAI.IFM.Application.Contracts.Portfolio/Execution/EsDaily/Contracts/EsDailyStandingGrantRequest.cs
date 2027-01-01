using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Off-path Portfolio/Fund envelope request; it does not create a fictitious order or trade.</summary>
[MessagePackObject]
public sealed record EsDailyStandingGrantRequest
{
    [Key(0)] public Guid GrantId { get; init; }
    [Key(1)] public int BookId { get; init; }
    [Key(2)] public int FundId { get; init; }
    [Key(3)] public Guid OwnerGeneration { get; init; }
    [Key(4)] public string AccountAlias { get; init; } = string.Empty;
    [Key(5)] public string ExactContract { get; init; } = string.Empty;
    [Key(6)] public string PolicyHash { get; init; } = string.Empty;
    [Key(7)] public DateTime ValidUntilUtc { get; init; }
    [Key(8)] public int MaximumConsumedIntents { get; init; }
    [Key(9)] public CapacityRequirements Envelope { get; init; } = new();
    [Key(10)] public FinancialAuthorityReference Authority { get; init; } = new();
    [Key(11)] public decimal InitialAccountCash { get; init; }
    [Key(12), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FinancialAuthorityReference[]? DeploymentAuthorities { get; init; }
    [Key(13), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyCapitalPolicy? CapitalPolicy { get; init; }
}
