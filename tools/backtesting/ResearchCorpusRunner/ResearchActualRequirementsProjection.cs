using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public static class ResearchActualRequirementsProjection {
 public static ResearchPortfolioExposure Exposure(string candidateId,EsDailyStrategyCode owner,int direction,CapacityRequirements actual,bool pending)=>new(candidateId,owner,direction,actual.SettlementCash+actual.MarginFunding+actual.FeeReserve+actual.VariationReserve,actual.LossCharge,actual.MarginRequirement,actual.GrossNotional,pending);
}
