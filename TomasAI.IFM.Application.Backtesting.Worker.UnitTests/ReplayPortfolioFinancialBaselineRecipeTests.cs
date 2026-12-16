using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayPortfolioFinancialBaselineRecipeTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
    static ReplayPortfolioFinancialBaselineRecipe Recipe() => new(1, new("8adcbb72-ec4b-4788-a111-9920455e2cd6"),
        101, 701, 102, 201, "explicit-isolated-run", new(100, 1000, 5000, 25000, 500000, 10000, 1, 1),
        new(301, 302, 303, 304, 305, 306), new(2026, 11, 4), new(2026, 11, 4), At, At.AddDays(1),
        FuturesCashAccountingPolicy.IntradayEsVariationMargin);
    static StoredStrategyCatalogDefinition[] Published() => new[] { EsDailyStrategyKind.MorningBull, EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension }
        .Select(kind => EsDailyExecutionCatalog.Create(kind, 42).Definitions.Single(value => value.Key.Kind == StrategyCatalogKind.Deployment))
        .Select(definition => new StoredStrategyCatalogDefinition(definition, new('b', 64), CatalogLifecycleStatus.Published,
            At, "test", At, "test", null, null)).ToArray();

    [Fact]
    public void Explicit_run_capital_reauthors_normal_policy_allocation_and_exact_grant_without_changing_frozen_caps()
    {
        var recipe = Recipe(); var before = FinancialCanonicalHash.Compute(recipe);
        var restored = JsonSerializer.Deserialize<ReplayPortfolioFinancialBaselineRecipe>(JsonSerializer.Serialize(recipe))!;
        var first = restored.Author(50000, Published()); var second = restored.Author(60000, Published());
        Assert.Equal(50000, first.Policy.CapitalBase); Assert.Equal(60000, second.Policy.CapitalBase);
        Assert.Equal(49900, first.Allocation.AllocatedCapital); Assert.Equal(59900, second.Allocation.AllocatedCapital);
        Assert.Equal(59900, second.Envelope.AvailableCapital);
        Assert.Equal(first.Policy.MaximumRiskPerTrade, second.Policy.MaximumRiskPerTrade);
        Assert.Equal(first.Envelope.MaximumContracts, second.Envelope.MaximumContracts);
        Assert.Equal(before, FinancialCanonicalHash.Compute(restored));
        Assert.NotEqual(FinancialCanonicalHash.Compute(first), FinancialCanonicalHash.Compute(second));
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var grant = restored.CreateOpeningGrant(60000, recipe.PeriodStart, new('a', 64), a, b, c);
        Assert.Equal(second.Policy.CapitalBase, grant.Amount); Assert.Equal(second.Ledger.Book!.BookId, grant.BookId);
        Assert.Equal(second.Fund.FundId, grant.FundId); Assert.Equal(recipe.AccountAlias, grant.AccountAlias);
        var input = new ReplayPortfolioFinancialInput(1, new('a', 64), FinancialCanonicalHash.Compute(second), second,
            recipe.PeriodStart, 60000, a, b, c);
        ReplayPortfolioFinancialPreparation.Validate(input);
        Assert.Equal(grant, ReplayPortfolioFinancialPreparation.CreateGrant(input));
    }

    [Fact]
    public void Four_policy_authority_requires_explicit_authoring_and_exact_frozen_assignments()
    {
        var recipe=Recipe(); var frozenRecipe=FinancialCanonicalHash.Compute(recipe);
        var bear=EsDailyExecutionCatalog.Create(EsDailyStrategyKind.MorningBear,42).Definitions.Single(x => x.Key.Kind==StrategyCatalogKind.Deployment);
        var deployments=Published().Append(new StoredStrategyCatalogDefinition(bear,new('b',64),CatalogLifecycleStatus.Published,At,"test",At,"test",null,null)).ToArray();
        Assert.Throws<InvalidDataException>(() => recipe.Author(50000,deployments));
        Assert.Throws<InvalidDataException>(() => recipe.Author(50000,Published(),includeMorningBear:true));
        var baseline=recipe.Author(50000,deployments,includeMorningBear:true);
        Assert.Equal(4,baseline.Assignments.Length);
        Assert.Equal(1,baseline.Ledger.Book!.AuthorityEpoch);
        Assert.Equal(0,recipe.Author(50000,Published()).Ledger.Book!.AuthorityEpoch);
        Assert.Equal(50000,baseline.Policy.CapitalBase);
        Assert.Equal(1,baseline.Envelope.MaximumContracts);
        Assert.Equal(frozenRecipe,FinancialCanonicalHash.Compute(recipe));
        ReplayPortfolioFinancialInput Input(ReplayPortfolioFinancialBaseline b) => new(1,new('a',64),FinancialCanonicalHash.Compute(b),b,
            recipe.PeriodStart,50000,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
        ReplayPortfolioFinancialPreparation.Validate(Input(baseline));
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(Input(baseline with { Assignments=baseline.Assignments[..3] })));
        var duplicate=baseline.Assignments.ToArray(); duplicate[^1]=duplicate[0];
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(Input(baseline with { Assignments=duplicate })));
        Assert.Throws<InvalidDataException>(() => ReplayPortfolioFinancialPreparation.Validate(Input(baseline with { Policy=baseline.Policy with { TradeFamilyLimits=baseline.Policy.TradeFamilyLimits[..3] } })));
    }

    [Fact]
    public void Invalid_recipe_capital_source_and_unpublished_binding_fail_without_business_writes()
    {
        var recipe = Recipe();
        Assert.Throws<InvalidDataException>(() => recipe.Author(0, Published()));
        Assert.Throws<InvalidDataException>(() => recipe.Author(100, Published()));
        Assert.Throws<InvalidDataException>(() => recipe.Author(50000, []));
        Assert.Throws<InvalidDataException>(() => (recipe with { FuturesCashPolicy = "unknown" }).Validate());
        Assert.Throws<InvalidDataException>(() => recipe.CreateOpeningGrant(50000, recipe.PeriodEnd.AddDays(1), new('a',64), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        var op = Guid.NewGuid();
        Assert.Throws<InvalidDataException>(() => recipe.CreateOpeningGrant(50000, recipe.PeriodStart, new('a',64), op, op, Guid.NewGuid()));
    }
}
