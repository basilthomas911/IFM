using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Cold authoring compatibility only. These tests allocate no database, broker or financial authority.</summary>
public sealed class StoneXPreparedFinancialConfigurationTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
    static readonly EsDailyStopRiskPolicy Stop = new(1, 1m, 4.38m, 2);
    static ReplayPortfolioFinancialBaselineRecipe Recipe() => new(1, Guid.NewGuid(), 101, 701, 102, 201,
        "unit-only-stonex", new(0, 100000, 100000, 300000, 10000000, 100000, 15, 1),
        new(301, 302, 303, 304, 305, 306), new(2026, 11, 4), new(2026, 11, 4), At, At.AddDays(1),
        FuturesCashAccountingPolicy.IntradayEsVariationMargin) { CapitalPolicyVersion = EsDailyCapitalPolicy.StoneXVersion };

    static StoredStrategyCatalogDefinition[] Published() => Enum.GetValues<EsDailyStrategyKind>()
        .Select(kind => EsDailyExecutionCatalog.Create(kind, 42).Definitions.Single(x => x.Key.Kind == StrategyCatalogKind.Deployment))
        .Select(x => new StoredStrategyCatalogDefinition(x, new('b', 64), CatalogLifecycleStatus.Published, At, "unit", At, "unit", null, null)).ToArray();

    [Fact]
    public void Null_profile_keeps_legacy_one_contract_authority_and_omits_the_new_json_property()
    {
        var recipe = Recipe() with { CapitalPolicyVersion = null };
        Assert.Throws<InvalidDataException>(recipe.Validate);
        recipe = recipe with { Limits = recipe.Limits with { MaximumContracts = 1 } };
        recipe.Validate();
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(recipe));
        Assert.False(json.RootElement.TryGetProperty(nameof(recipe.CapitalPolicyVersion), out _));
        var restored = JsonSerializer.Deserialize<ReplayPortfolioFinancialBaselineRecipe>(json.RootElement)!;
        Assert.Null(restored.CapitalPolicyVersion);
        Assert.Equal(FinancialCanonicalHash.Compute(recipe), FinancialCanonicalHash.Compute(restored));
        Assert.Equal(1, restored.Author(250000m, Published(), includeMorningBear: true).Envelope.MaximumContracts);
    }

    [Fact]
    public void Explicit_StoneX_variation_recipe_preserves_fifteen_contract_cap_through_authoring_and_json()
    {
        var recipe = Recipe();
        recipe.Validate();
        var restored = JsonSerializer.Deserialize<ReplayPortfolioFinancialBaselineRecipe>(JsonSerializer.Serialize(recipe))!;
        Assert.Equal(EsDailyCapitalPolicy.StoneXVersion, restored.CapitalPolicyVersion);
        var baseline = restored.Author(250000m, Published(), includeMorningBear: true);
        Assert.Equal(15, baseline.Envelope.MaximumContracts);
        Assert.Equal(1, baseline.Envelope.MaximumOpenPositions);
        Assert.Equal(4, baseline.Assignments.Length);
        Assert.Equal(250000m, baseline.Policy.CapitalBase);
    }

    [Theory]
    [InlineData("unknown-profile")]
    [InlineData("sixteen-contracts")]
    [InlineData("zero-contracts")]
    [InlineData("principal-accounting")]
    public void Invalid_recipe_profile_or_quantity_cannot_author_funded_models(string fault)
    {
        var recipe = Recipe();
        recipe = fault switch
        {
            "unknown-profile" => recipe with { CapitalPolicyVersion = "StoneX.Unconfirmed.Other" },
            "sixteen-contracts" => recipe with { Limits = recipe.Limits with { MaximumContracts = 16 } },
            "zero-contracts" => recipe with { Limits = recipe.Limits with { MaximumContracts = 0 } },
            _ => recipe with { FuturesCashPolicy = FuturesCashAccountingPolicy.LegacyPrincipal }
        };
        Assert.Throws<InvalidDataException>(recipe.Validate);
        Assert.Throws<InvalidDataException>(() => recipe.Author(250000m, Published(), includeMorningBear: true));
    }

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.MorningBear)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public void Legacy_five_argument_catalog_is_equivalent_to_explicit_null_and_StoneX_has_distinct_risk_identity(EsDailyStrategyKind kind)
    {
        var legacy = EsDailyExecutionCatalog.Create(kind, 42, "CME", Stop, 2);
        var explicitNull = EsDailyExecutionCatalog.Create(kind, 42, "CME", Stop, 2, null);
        Assert.Equal(legacy.Reference, explicitNull.Reference);
        Assert.Equal(legacy.Risk.Serialize(), explicitNull.Risk.Serialize());
        Assert.Equal(legacy.Definitions.Select(StrategyCatalogValidation.ContentHash), explicitNull.Definitions.Select(StrategyCatalogValidation.ContentHash));

        var stone = EsDailyExecutionCatalog.Create(kind, 42, "CME", Stop, 2, EsDailyCapitalPolicy.StoneXVersion);
        Assert.NotEqual(legacy.Risk.ParameterSetId, stone.Risk.ParameterSetId);
        Assert.NotEqual(legacy.Risk.Hash(), stone.Risk.Hash());
        Assert.Equal(1450m, stone.Risk.MarginPerGrossContract);
        Assert.Equal(4.38m, stone.Risk.FeePerGrossContract);
        Assert.Equal(15075m, stone.Risk.VariationReservePerGrossContract);
        Assert.Equal(4.38m, stone.Risk.FuturesRoundTripCommissionUsd);
        Assert.Equal(2, stone.Risk.FuturesExecutionAllowanceTicks);
        Assert.Equal(1, stone.Risk.MaximumUnits); // One logical strategy unit, not fifteen competing positions.
        var pin = Assert.Single(stone.Definitions.Single(x => x.Key.Kind == StrategyCatalogKind.Deployment).PipelineParameters,
            p => p.Kind == CatalogPipelineParameterKind.RiskManagement);
        Assert.Equal(stone.Risk.ParameterSetId, pin.Id);
        Assert.Equal(stone.Risk.Hash(), pin.Hash);
    }

    [Theory]
    [InlineData("unknown-profile")]
    [InlineData("missing-stop-policy")]
    [InlineData("wrong-fees")]
    [InlineData("wrong-slippage")]
    public void StoneX_catalog_refuses_unknown_profile_or_incompatible_costs(string fault)
    {
        var policy = fault == "missing-stop-policy" ? null : Stop;
        if (fault == "wrong-fees") policy = Stop with { RoundTripCommissionUsd = 5m };
        if (fault == "wrong-slippage") policy = Stop with { ExecutionAllowanceTicks = 4 };
        Assert.Throws<ArgumentException>(() => EsDailyExecutionCatalog.Create(EsDailyStrategyKind.MorningBear, 42, "CME", policy, 2,
            fault == "unknown-profile" ? "Unknown" : EsDailyCapitalPolicy.StoneXVersion));
    }

    [Fact]
    public void Consistent_saved_StoneX_setup_validates_without_accessing_files_or_services() => Setup().Validate();

    [Theory]
    [InlineData("settings-profile")]
    [InlineData("recipe-profile")]
    [InlineData("published-cap")]
    [InlineData("unknown-profile")]
    [InlineData("sixteen-contracts")]
    [InlineData("fees")]
    [InlineData("margin")]
    [InlineData("slippage")]
    [InlineData("funding-profile")]
    [InlineData("funding-minimum")]
    [InlineData("funding-capital")]
    public void Saved_setup_refuses_profile_cap_cost_and_funding_disagreement(string fault)
    {
        var setup = Setup();
        setup = fault switch
        {
            "settings-profile" => setup with { FinancialSettings = setup.FinancialSettings with { CapitalPolicyVersion = null } },
            "recipe-profile" => setup with { FinancialRecipe = setup.FinancialRecipe with { CapitalPolicyVersion = null, Limits = setup.FinancialRecipe.Limits with { MaximumContracts = 1 } } },
            "published-cap" => setup with { Deployment = setup.Deployment with { Request = setup.Deployment.Request with { Portfolio = setup.Deployment.Request.Portfolio with { MaximumContracts = 14 } } } },
            "unknown-profile" => setup with { Deployment = setup.Deployment with { Request = setup.Deployment.Request with { Portfolio = setup.Deployment.Request.Portfolio with { ContractCapitalPolicyVersion = "Unknown" } } } },
            "sixteen-contracts" => setup with { FinancialRecipe = setup.FinancialRecipe with { Limits = setup.FinancialRecipe.Limits with { MaximumContracts = 16 } } },
            "fees" => setup with { FinancialSettings = setup.FinancialSettings with { CommissionPerContractSideUsd = 3m } },
            "margin" => setup with { FinancialSettings = setup.FinancialSettings with { IntradayFuturesMarginPerContractUsd = 1500m } },
            "slippage" => setup with { FinancialSettings = setup.FinancialSettings with { SlippageTicks = 2 } },
            "funding-profile" => setup with { Funding = setup.Funding with { Recipe = setup.Funding.Recipe with { RecipeId = EsDailyFundingRecipeContract.PolicyId } } },
            "funding-minimum" => setup with { Funding = setup.Funding with { Recipe = setup.Funding.Recipe with { MinimumMarginPerContract = Amount("25000") } } },
            _ => setup with { Funding = setup.Funding with { Recipe = setup.Funding.Recipe with { RequiredCapitalPerContract = Amount("50000") } } }
        };
        Assert.Throws<InvalidDataException>(setup.Validate);
    }

    static EsDailyNumber Amount(string exact) => new(EsDailyNumericType.Decimal, "USD/contract", "UnitOnly", ExactText: exact);
    internal static BacktestingPreparedFinancialHostSetup Setup()
    {
        var recipe = Recipe();
        var request = new EsDailyDeploymentRequest
        {
            SessionId = new(Guid.NewGuid(), recipe.PeriodStart, "ES20261218", "UnitOnly.StoneXConfiguration"),
            Portfolio = new() { ParameterSetId = Guid.NewGuid(), PortfolioId = recipe.PortfolioId, FundId = recipe.FundId,
                AccountAlias = recipe.AccountAlias, MaximumContracts = 15, ContractCapitalPolicyVersion = EsDailyCapitalPolicy.StoneXVersion },
            Strategies = Enum.GetValues<EsDailyStrategyKind>().Select(EsDailyStrategyParameterSet.Create).ToArray()
        };
        var candidate = new EsDailyCandidateFundingRecipe(new(EsDailyFundingRecipeContract.SchemaName), EsDailyFundingRecipeContract.StoneXPolicyId,
            1, "UnitOnly.NoPublicationAuthority", "Candidate", "ScenarioUtc", new(EsDailyNumericType.Int64, "nanoseconds", "UnitOnly", ExactText: "0"),
            null, Amount("1450"), Amount("16529.38"), "USD", "PerContract", "Unit-only data", new('a', 64), false);
        var definition = ExactInstrumentDefinition.Parse("GLBX.MDP3", """
            {"hd":{"rtype":19,"publisher_id":1,"instrument_id":42,"ts_event":"1"},"ts_recv":"1","raw_symbol":"ESZ6",
             "asset":"ES","instrument_class":"F","currency":"USD","exchange":"XCME","underlying_id":"0"}
            """);
        var root = Path.Combine(Path.GetTempPath(), "ifm-stonex-authoring-unit");
        return new(root, Path.Combine(root, "runs"), new()
        {
            ["Storage:PostgresConnection"] = "Host=127.0.0.1;Database=ifm_unit_{RunId}",
            ["Nats:Username"] = "unit_{RunId}", ["Nats:Password"] = "not-a-real-credential",
            ["IFM_TEST_NATS_URL"] = BacktestingNatsOptions.IsolatedQualificationUrl
        }, new(recipe.AccountAlias, 250000m, 2.19m, TimeSpan.FromSeconds(5), recipe.FuturesCashPolicy, 1450m, 1, null)
            { CapitalPolicyVersion = EsDailyCapitalPolicy.StoneXVersion }, recipe,
            new(request, new(), Stop), new("ES20261218", 42, 1, TomasAI.IFM.Application.MarketData.Rust.Delivery.MarketDataLane.FuturesGlbx),
            [definition], new(candidate, new('a', 64), new(), new('b', 64)),
            new("UnitOnly", Path.Combine(root, "source.json"), 100, 100, 100, 100, 1048576), 100, 4, 1048576,
            Path.Combine(root, "not-a-recovery-receipt.json"), new('c', 64));
    }
}
