using System.Collections.Immutable;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

/// <summary>Unsealed numeric calculation values. They are not financial evidence or authority.</summary>
public sealed record RuntimeRiskFunding(int StrategyUnits,decimal MarginRequirement,decimal MarginFunding,decimal EntryFees,decimal VariationReserve,int Version,string Source,string Environment,DateTime ObservedAtUtc,DateTime ValidUntilUtc,FinancialEvidenceReference? BoundaryEvidence=null);
public sealed record RuntimeRiskRequirements
{
 public string Currency{get;init;}="";
 public decimal SettlementCash{get;init;}
 public decimal MarginFunding{get;init;}
 public decimal FeeReserve{get;init;}
 public decimal VariationReserve{get;init;}
 public decimal LossCharge{get;init;}
 public decimal MarginRequirement{get;init;}
 public decimal GrossNotional{get;init;}
 public int GrossContracts{get;init;}
 public int PositionSlots{get;init;}
 public ImmutableArray<CapacityExposure> Exposures{get;init;}=[];
 public int AccountingMethodVersion{get;init;}
}
public sealed record RuntimeRiskSizing(int StrategyUnits,RuntimeRiskRequirements? Requirements,RuntimeRiskFunding? Funding,ImmutableArray<string> Reasons,CapacityRequirements? BoundaryRequirements=null);
