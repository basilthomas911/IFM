using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

/// <summary>Whole-order funding quoted from the exact published ES/Daily risk
/// policy. Margin, cash funding, fees and variation buffer are distinct from loss.</summary>
[MessagePackObject]
public sealed record PortfolioFuturesFunding(
    [property:Key(0)] string Basis,
    [property:Key(1)] int StrategyUnits,
    [property:Key(2)] decimal SettlementPrincipalUsd,
    [property:Key(3)] decimal MarginRequirementUsd,
    [property:Key(4)] decimal MarginFundingUsd,
    [property:Key(5)] decimal EntryFeeReserveUsd,
    [property:Key(6)] decimal VariationReserveUsd,
    [property:Key(7)] Guid PolicyId,
    [property:Key(8)] int PolicyVersion,
    [property:Key(9)] string PolicyHash,
    [property:Key(10)] string CompositionHash,
    [property:Key(11)] string ExecutionAccount,
    [property:Key(12)] FinancialEvidenceReference Evidence,
    [property:Key(13)] string ContentHash)
{
    public const string Version="ES.Daily.PublishedFunding.v1";
    [IgnoreMember,System.Text.Json.Serialization.JsonIgnore,Newtonsoft.Json.JsonIgnore]
    public decimal TotalCashFundingUsd=>SettlementPrincipalUsd+MarginFundingUsd+EntryFeeReserveUsd+VariationReserveUsd;
    [IgnoreMember,System.Text.Json.Serialization.JsonIgnore,Newtonsoft.Json.JsonIgnore]
    public bool IsValid=>Basis==Version&&StrategyUnits==1&&SettlementPrincipalUsd==0
        &&MarginRequirementUsd is >0 and <=1000000&&MarginFundingUsd==MarginRequirementUsd
        &&EntryFeeReserveUsd is >=0 and <=1000&&VariationReserveUsd is >=0 and <=1000000
        &&PolicyId!=Guid.Empty&&PolicyVersion>=2&&PolicyHash is{Length:64}&&PolicyHash.All(char.IsAsciiHexDigitLower)
        &&CompositionHash is{Length:64}&&ExecutionAccount is{Length:>0 and <=128}
        &&Evidence is{EvidenceId:var id,Version:1,Source:"IBKR-Emulator/GrossContractMargin/v1",Environment:"Emulator"}
        &&id!=Guid.Empty&&Evidence.ContentHash is{Length:64}
        &&Evidence.ObservedAtUtc.Kind==DateTimeKind.Utc&&Evidence.ValidUntilUtc.Kind==DateTimeKind.Utc
        &&Evidence.ValidUntilUtc>Evidence.ObservedAtUtc
        &&ContentHash==FinancialCanonicalHash.Compute(this with{ContentHash=""});
    public PortfolioFuturesFunding Seal()=>this with{ContentHash=FinancialCanonicalHash.Compute(this with{ContentHash=""})};
}
