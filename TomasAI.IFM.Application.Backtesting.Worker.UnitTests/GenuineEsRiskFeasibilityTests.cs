using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class GenuineEsRiskFeasibilityTests
{
    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull, 1)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, -1)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, -1)]
    public void Published_one_percent_policy_rejects_one_genuine_ES_even_when_cash_and_other_caps_fit(EsDailyStrategyKind strategy, int sign)
    {
        // A verified original record, not a synthetic $100 quote or a manufactured strategy entry.
        using var original = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "es-20261104-risk-quote.json")));
        var quote = original.RootElement;
        Assert.Equal("bbfb06d556f8ec0804a4979af8887d253d6284f1112e356c7c05da067a676232", quote.GetProperty("OriginalArchiveSha256").GetString());
        Assert.Equal(2, quote.GetProperty("OriginalOrdinal").GetInt32());
        Assert.Equal(0, quote.GetProperty("Flags").GetInt32() & 0x28);
        decimal bid = quote.GetProperty("BidNanounits").GetInt64() / 1_000_000_000m;
        decimal ask = quote.GetProperty("AskNanounits").GetInt64() / 1_000_000_000m;
        decimal mid = (bid + ask) / 2;
        Assert.Equal(7602.25m, bid); Assert.Equal(7602.75m, ask);
        var draft = EsDailyExecutionCatalog.Create(strategy, 42);
        var policy = draft.Risk;
        Assert.Equal(.01m, policy.PerTradeRiskFraction); Assert.Equal(1, policy.MaximumUnits);
        var leg = new RiskLegInput("ES20261218", "ES20261218", true, false, 0, sign, 50, mid, 0, 0, 0, 1, 0, 0, 0);
        // These explicit analytical stop/stress inputs are deliberately smaller than the unchanged 20% scenario.
        var unit = RiskUnitModel.Calculate([leg], sign > 0 ? ask : -bid, policy.FeePerGrossContract,
            policy.IncrementalLossReserve, 750, 1500);
        Assert.Equal(76042.50m, unit.ScenarioLoss);
        Assert.Equal(unit.ScenarioLoss, unit.LossCharge);
        Assert.Equal(0, unit.SettlementCash);
        var at = DateTime.UnixEpoch.AddTicks(quote.GetProperty("ReceiveNs").GetInt64() / 100);
        var authority = new RiskSizingAuthority(101, 701, draft.Activation.DeploymentKeys.Single(), "ES", 50000, 50000,
            1_000_000, [], [], at, at.AddSeconds(10), "Emulator");
        var evidence = new FinancialEvidenceReference { EvidenceId = new("ef216813-9a7b-4890-af83-253fd2e2464e"), Version = 1,
            ContentHash = policy.Hash(), Source = "PublishedRiskParameterSet/configured-emulator-margin", Environment = "Emulator",
            ObservedAtUtc = at, ValidUntilUtc = authority.ValidUntilUtc };
        var funding = new RiskQuantityFunding(1, policy.MarginPerGrossContract, policy.MarginPerGrossContract,
            policy.FeePerGrossContract, policy.VariationReservePerGrossContract, evidence);
        var requirements = RiskSizingModel.Requirements(unit, authority, funding);
        authority = authority with { Limits = requirements.Exposures.Select(x =>
            new CapacityLimit(x.ScopeKind, x.ScopeKey, x.Measure, x.Unit, 1_000_000_000)).ToImmutableArray() };
        var inspected = new List<RiskQuantityCheck>();
        var result = RiskSizingModel.Calculate(unit, policy.Sizing(), authority, 1, [funding], 1, default, inspected.Add);
        Assert.Equal(500, authority.RiskCapital * policy.PerTradeRiskFraction);
        var check = Assert.Single(inspected);
        Assert.Equal(26005, check.Cash); Assert.True(check.CashFits);
        Assert.All(check.Limits, limit => Assert.True(limit.Fits));
        Assert.False(check.LossFits); Assert.Equal(0, result.StrategyUnits);
        Assert.Contains("RM.CAPACITY.NO_FEASIBLE_QUANTITY", result.Reasons);
    }
}

