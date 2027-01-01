using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class StoneXSnapshotFinancialProjectionTests
{
    const long At = 1793802780000000000;
    static readonly CatalogKey Deployment = new(StrategyCatalogKind.Deployment, Guid.Parse("a2dcaa72-e6c1-4ce3-8109-e3590021069c"), 1);
    static readonly EsDailyFinancialPublicationRequest Request = new("UnitOnly.StoneX", "Fresh.Unit.Scope", "ES20261218", new(2026, 11, 4));
    static DateTime Time(long ns) => DateTime.UnixEpoch.AddTicks(ns / 100);
    static EsDailyField<T> P<T>(T value) where T : class => EsDailyField<T>.Present(value);
    static EsDailyField<EsDailyNumber> Amount(string value, string unit = "USD/contract") => P(new EsDailyNumber(EsDailyNumericType.Decimal, unit, "UnitOnly", ExactText: value));
    static EsDailyBoundFundingRecipe Funding() => EsDailyFundingRecipeContract.Bind(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures/stonex-cap15-buffered.candidate.json")),
        "9a67c052f6e2f85b5559e326cf2fc947b66dcd7071775b04b9d14d2f406c54f3", "IsolatedCandidate/StoneX.Cap15.Buffered/v1", new(128, 1048576, 100000));

    static PortfolioDecisionFinancialState State(decimal gross)
    {
        var values = new List<CapacityLimit>();
        void Scope(CapacityScopeKind kind, string key, bool contracts)
        {
            foreach (var pair in new[] { (CapacityMeasure.SettlementCash, CapacityUnit.Usd), (CapacityMeasure.LossCharge, CapacityUnit.Usd),
                         (CapacityMeasure.Margin, CapacityUnit.Usd), (CapacityMeasure.GrossNotional, CapacityUnit.Usd), (CapacityMeasure.PositionSlots, CapacityUnit.Positions) })
                values.Add(new(kind, key, pair.Item1, pair.Item2, pair.Item1 == CapacityMeasure.PositionSlots ? 1 : 1000000m, true));
            if (contracts) values.Add(new(kind, key, CapacityMeasure.GrossContracts, CapacityUnit.Contracts, gross, true));
        }
        Scope(CapacityScopeKind.Portfolio, FinancialScopeKeys.Portfolio(10), false);
        Scope(CapacityScopeKind.Fund, FinancialScopeKeys.Fund(20), true);
        Scope(CapacityScopeKind.Deployment, FinancialScopeKeys.Deployment(Deployment), true);
        var underlying = FinancialScopeKeys.Underlying("ES", "CME", "USD");
        values.Add(new(CapacityScopeKind.Underlying, underlying, CapacityMeasure.Delta, CapacityUnit.NormalizedDelta, 1000000m));
        values.Add(new(CapacityScopeKind.Underlying, underlying, CapacityMeasure.Gamma, CapacityUnit.NormalizedGamma, 1000000m));
        values.Add(new(CapacityScopeKind.Underlying, underlying, CapacityMeasure.Vega, CapacityUnit.NormalizedVega, 1000000m));
        var reference = new FinancialAuthorityReference { DeploymentKey = Deployment, ValidUntilUtc = Time(At + 3000000000) };
        var fund = new FinancialFundAuthority { FundId = 20, CanSpend = true, Reference = reference, Limits = values.ToArray(), Deployments = [new(reference, [], 100000m)] };
        return new(new() { PortfolioId = 10, BookId = 1, Currency = "USD", Environment = "Emulator", ExecutionAccountReference = "Actual.Unit.Account",
            MigrationQualified = true, AuthorityEpoch = 9, Funds = [fund] }, 17, [new(20, 250000m, [])], Time(At), Time(At + 3000000000), 7);
    }

    static ImmutableDictionary<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget> Targets(string? profile, string? recipe)
    {
        var product = new EsDailyCanonicalValue.Map(new Dictionary<string, EsDailyCanonicalValue>
        {
            ["symbol"] = new EsDailyCanonicalValue.String("ES"), ["exchange"] = new EsDailyCanonicalValue.String("CME"),
            ["currency"] = new EsDailyCanonicalValue.String("USD")
        }.ToImmutableArray());
        // Derive the positive fixture through the same pinned recipe parser, binding and metadata
        // producer as the full harness, rather than duplicating an assumed numeric unit/shape here.
        var funding = Funding();
        var configuration = EsDailyCandidateFundingBinding.Apply(new(), funding);
        var actualMetadata = (EsDailyCanonicalValue.Map)EsDailyFundingRecipeContract.Metadata(funding);
        var metadata = new EsDailyCanonicalValue.Map(actualMetadata.Entries.Select(pair => pair.Key == "recipeId"
            ? KeyValuePair.Create<string, EsDailyCanonicalValue>(pair.Key, new EsDailyCanonicalValue.String(recipe ?? "absent")) : pair).ToImmutableArray());
        return Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(code => code, _ => new EsDailySnapshotAuxiliaryTarget
        {
            Catalog = P(new EsDailyCatalogAssignment { DeploymentId = P(TradeSelectionContracts.KeyText(Deployment)) }),
            Configuration = profile is null ? null : P(configuration with { FundingPolicy = P(profile) }),
            Extensions = recipe is null
                ? ImmutableDictionary<string, EsDailyCanonicalValue>.Empty.Add("ES.Daily.ResolvedProduct.v1", product)
                : ImmutableDictionary<string, EsDailyCanonicalValue>.Empty.Add("ES.Daily.ResolvedProduct.v1", product).Add(EsDailyFundingRecipeContract.ExtensionKey, metadata)
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void Explicit_StoneX_profile_publishes_real_scoped_authority_without_forcing_the_fund_cap_to_one(int cap)
    {
        var prepared = Targets(EsDailyFundingRecipeContract.StoneXPolicyId, EsDailyFundingRecipeContract.StoneXPolicyId);
        Assert.All(prepared.Values, target =>
        {
            Assert.Equal("USD/contract", target.Configuration!.Value!.MinimumMarginPerContract.Value!.Unit);
            Assert.Equal("USD/contract", target.Configuration.Value.RequiredCapitalPerContract.Value!.Unit);
        });
        var publication = EsDailySnapshotFinancialProjection.Create(Request, State(cap), 20, prepared, At + 100);
        Assert.Equal(4, publication.Targets.Count);
        foreach (var target in publication.Targets.Values)
        {
            var authority = EsDailyCapturedRiskAuthorityCodec.Read(target.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
            Assert.True(authority.AllScopesCaptured);
            Assert.True(EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(authority.Authority));
            Assert.Equal("Recorded", authority.ProvenanceKind);
            Assert.Equal(250000m, authority.Authority.AvailableCash);
            Assert.Equal(100000m, authority.Authority.PerTradeLossBudget);
            Assert.Equal(cap, Assert.Single(authority.Authority.Limits,
                limit => limit.ScopeKind == CapacityScopeKind.Fund && limit.Measure == CapacityMeasure.GrossContracts).Maximum);
            Assert.Equal("17", authority.Receipt.StreamRevision.Value!.ExactText);
        }
    }

    [Fact]
    public void Legacy_one_contract_publication_remains_available_without_StoneX_metadata()
    {
        var publication = EsDailySnapshotFinancialProjection.Create(Request, State(1), 20, Targets(null, null), At + 100);
        Assert.All(publication.Targets.Values, target => Assert.Equal(250000m,
            EsDailyCapturedRiskAuthorityCodec.Read(target.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]).Authority.AvailableCash));
    }

    [Theory]
    [InlineData("legacy-fifteen")]
    [InlineData("sixteen")]
    [InlineData("zero")]
    [InlineData("fractional-cap")]
    [InlineData("missing-metadata")]
    [InlineData("wrong-recipe")]
    [InlineData("wrong-profile")]
    [InlineData("missing-configuration")]
    public void Larger_or_mismatched_authority_fails_closed_instead_of_fabricating_a_one_contract_publication(string fault)
    {
        decimal cap = fault switch { "sixteen" => 16, "zero" => 0, "fractional-cap" => 1.5m, _ => 15 };
        string? profile = fault switch { "legacy-fifteen" or "missing-configuration" => null, "wrong-profile" => "Unknown.Funding", _ => EsDailyFundingRecipeContract.StoneXPolicyId };
        string? recipe = fault switch { "legacy-fifteen" or "missing-metadata" => null, "wrong-recipe" => EsDailyFundingRecipeContract.PolicyId, _ => EsDailyFundingRecipeContract.StoneXPolicyId };
        var publication = EsDailySnapshotFinancialProjection.Create(Request, State(cap), 20, Targets(profile, recipe), At + 100);
        Assert.All(publication.Targets.Values, target => Assert.IsType<EsDailyCanonicalValue.Null>(target.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]));
    }

    [Theory]
    [InlineData("margin")]
    [InlineData("capital")]
    [InlineData("wrong-unit-usd")]
    [InlineData("authority-claim")]
    public void StoneX_projection_requires_exact_candidate_funding_data_and_no_trading_authority_claim(string fault)
    {
        var targets = Targets(EsDailyFundingRecipeContract.StoneXPolicyId, EsDailyFundingRecipeContract.StoneXPolicyId);
        targets = targets.ToImmutableDictionary(pair => pair.Key, pair =>
        {
            var target = pair.Value;
            if (fault is "margin" or "capital" or "wrong-unit-usd")
                return target with { Configuration = P(fault switch
                {
                    "margin" => target.Configuration!.Value! with { MinimumMarginPerContract = Amount("25000") },
                    "wrong-unit-usd" => target.Configuration!.Value! with { MinimumMarginPerContract = Amount("1450", "USD") },
                    _ => target.Configuration!.Value! with { RequiredCapitalPerContract = Amount("50000") }
                }) };
            var map = (EsDailyCanonicalValue.Map)target.Extensions[EsDailyFundingRecipeContract.ExtensionKey];
            return target with { Extensions = target.Extensions.SetItem(EsDailyFundingRecipeContract.ExtensionKey,
                new EsDailyCanonicalValue.Map(map.Entries.Select(value => value.Key == "suppliesTradingAuthority"
                    ? KeyValuePair.Create<string, EsDailyCanonicalValue>(value.Key, new EsDailyCanonicalValue.Boolean(true)) : value).ToImmutableArray())) };
        });
        var publication = EsDailySnapshotFinancialProjection.Create(Request, State(15), 20, targets, At + 100);
        Assert.All(publication.Targets.Values, target => Assert.IsType<EsDailyCanonicalValue.Null>(target.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]));
    }
}
