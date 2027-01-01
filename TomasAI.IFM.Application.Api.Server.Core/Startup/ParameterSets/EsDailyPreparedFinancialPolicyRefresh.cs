using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Reuses published immutable policy identity, with the same normal funding calculation
/// over contemporaneous financial-book data. It does not extend publication or financial expiry.</summary>
public static class EsDailyPreparedFinancialPolicyRefresh
{
    public static EsDailyPublishedPortfolioRiskPolicy[] Refresh(IReadOnlyList<EsDailyPublishedPortfolioRiskPolicy> policies,
        FinancialAuthorityPreparationSnapshot snapshot,int fundId,DateTime now)
    {
        var fund=snapshot.Book.Funds.Single(f=>f.FundId==fundId);
        var loss=fund.Limits.Single(l=>l.ScopeKind==CapacityScopeKind.Fund&&l.ScopeKey==FinancialScopeKeys.Fund(fundId)&&l.Measure==CapacityMeasure.LossCharge&&l.Enabled&&l.Unit==CapacityUnit.Usd);
        var cash=snapshot.AvailableCash[fundId];
        return policies.Select(policy=>
        {
            var old=policy.SizingAuthority;
            var deployment=fund.Deployments.Single(d=>d.Reference.DeploymentKey==old.DeploymentKey&&d.Reference==policy.Authority);
            if(old.PortfolioId!=snapshot.Book.PortfolioId||old.FundId!=fundId||old.ValidUntilUtc<=now)throw new InvalidDataException("FINANCIAL.MEMORY.PUBLISHED_POLICY_SCOPE_OR_EXPIRY_CHANGED");
            return policy with{SizingAuthority=old with{AvailableCash=cash,RiskCapital=Math.Max(0,cash),PerTradeLossBudget=Math.Min(loss.Maximum,deployment.MaximumRiskPerTrade),
                Limits=[..fund.Limits,..deployment.Limits],Usage=[],EvaluatedAtUtc=now,ValidUntilUtc=new[]{old.ValidUntilUtc,fund.Reference.ValidUntilUtc,deployment.Reference.ValidUntilUtc}.Min()}};
        }).ToArray();
    }
}
