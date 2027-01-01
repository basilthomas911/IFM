using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Bounded detached memory input. A local producer cannot mutate array-backed evidence after admission.</summary>
public static class EsDailySubmissionInputSnapshot
{
    public static bool TryFreeze(EsDailyExecutionProposal? source, out EsDailyExecutionProposal? frozen)
    {
        frozen = null;
        if (source is null || source.Contract is not { Length: > 0 and <= 64 } ||
            source.PolicyHash is not { Length: 64 } || source.PayloadHash is not { Length: 64 } ||
            source.ConsumptionKey is not { Length: > 0 and <= 512 } ||
            !EsDailySubmissionInputLimits.IsWithinBound(source.RiskCalculationInput) ||
            source.ExitEvidence is{} exit && (exit.Reason is not { Length: >0 and <=128 } || exit.ObservedNs<=0 || exit.SourceOrdinal is <=0 || source.ExistingTradeId<=0) ||
            !Bounded(source.Requirements) || !Bounded(source.IndependentlyDerivedRequirements)) return false;
        var requirements = Copy(source.Requirements);
        frozen = source with { Requirements = requirements, RiskCalculationInput = source.RiskCalculationInput.ToArray(), CalculatedRiskEvidence = null,
            IndependentlyDerivedRequirements = ReferenceEquals(source.Requirements, source.IndependentlyDerivedRequirements)
                ? requirements : Copy(source.IndependentlyDerivedRequirements) };
        return true;
    }

    static bool Bounded(CapacityRequirements? value) => value is not null && value.Currency is { Length: <= 3 } &&
        value.ContentHash is { Length: <= 64 } && value.Exposures is { Length: <= 256 } &&
        value.Exposures.All(x => x is not null && x.ScopeKey is { Length: <= 512 });
    static CapacityRequirements Copy(CapacityRequirements value) => value with { Exposures = value.Exposures.ToArray() };
}
