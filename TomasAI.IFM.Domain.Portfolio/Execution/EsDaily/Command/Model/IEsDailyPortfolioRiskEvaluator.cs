using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Pure Portfolio-owned policy calculation. No service lookup, I/O or order effect is permitted.</summary>
public interface IEsDailyPortfolioRiskEvaluator
{
    EsDailyPortfolioRiskEvaluation Calculate(EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal, DateTime atUtc);
}

public sealed record EsDailyPortfolioRiskEvaluation(bool Approved, string Reason, CapacityRequirements? Requirements = null,
    EsDailyExecutionRiskEvidence? Evidence = null);
