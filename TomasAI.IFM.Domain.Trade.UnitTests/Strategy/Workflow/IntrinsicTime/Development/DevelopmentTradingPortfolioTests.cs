using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Identity;
using TomasAI.IFM.Domain.Portfolio.Projection;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Development;

public sealed class DevelopmentTradingPortfolioTests
{
    [Fact]
    public void Daily_futures_workload_builds_only_original_daily_futures_catalog_without_an_option_product()
    {
        var method=typeof(DevelopmentTradingPortfolioProvisioner).GetMethod("BuildCatalogForWorkload",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        var manifest=method.Invoke(null,[new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogProduct(1,"ES","XCME","USD"),null,false])!;
        var definitions=(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogDefinition[])manifest.GetType().GetProperty("Definitions")!.GetValue(manifest)!;
        var deployments=definitions.Where(d=>d.Key.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment).ToArray();
        Assert.Single(deployments);Assert.Equal(TimeFrameType.Daily,deployments[0].Horizon);
        Assert.Equal("DevelopmentDailyFuture",deployments[0].Code);
        var full=method.Invoke(null,[new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogProduct(1,"ES","XCME","USD"),new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogProduct(2,"ES","XCME","USD"),true])!;
        var original=(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogDefinition[])full.GetType().GetProperty("Definitions")!.GetValue(full)!;
        var daily=original.Single(d=>d.Key==deployments[0].Key);
        Assert.Equal(TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical.StrategyCatalogValidation.ContentHash(daily),TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical.StrategyCatalogValidation.ContentHash(deployments[0]));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Product_acquisition_matches_the_explicit_workload_without_fabricating_option_metadata(bool includesOptions)
    {
        var market=Substitute.For<IMarketDataApi>();
        market.GetTradeStrategySymbolsAsync(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures,Arg.Any<CancellationToken>())
            .Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceOk<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.TradeStrategySymbolReadModel[]>([
                new(){Id=1,Symbol="ES",Exchange="XCME",Currency="USD"}]));
        market.GetTradeStrategySymbolsAsync(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.FuturesOption,Arg.Any<CancellationToken>())
            .Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceOk<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.TradeStrategySymbolReadModel[]>([
                new(){Id=2,Symbol="ES",Exchange="XCME",Currency="USD"}]));
        var sut=new DevelopmentTradingPortfolioProvisioner(new(),new FinancialDevelopmentPolicy(true),Substitute.For<IConfigurationDbContext>(),market,
            Substitute.For<IPortfolioBusinessIdAllocator>(),Substitute.For<IPortfolioCommandApi>(),Substitute.For<IPortfolioFundCommandApi>(),Substitute.For<IPortfolioFinancialPolicyCommandApi>(),
            Substitute.For<IPortfolioQueryApi>(),Substitute.For<IPortfolioFinancialApi>(),new(Substitute.For<IPortfolioDbReadContext>(),Substitute.For<IPortfolioProjectionRebuilder>(),Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>()),
            new(),Substitute.For<ILogger<DevelopmentTradingPortfolioProvisioner>>(),workload:includesOptions?TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full:TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFutures);
        var task=(Task)typeof(DevelopmentTradingPortfolioProvisioner).GetMethod("ProductsAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(sut,[CancellationToken.None])!;
        await task;
        await market.Received(1).GetTradeStrategySymbolsAsync(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures,Arg.Any<CancellationToken>());
        await market.Received(includesOptions?1:0).GetTradeStrategySymbolsAsync(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.FuturesOption,Arg.Any<CancellationToken>());
    }
    [Theory]
    [InlineData(2026, 11, 4)]
    [InlineData(2025, 12, 31)]
    public async Task Provisioning_publication_and_fund_authority_use_the_injected_business_clock(int year, int month, int day)
    {
        var at = new DateTimeOffset(year, month, day, 14, 30, 0, TimeSpan.Zero).AddTicks(1234560);
        var configuration = Substitute.For<IConfigurationDbContext>();
        var market = Substitute.For<IMarketDataApi>();
        market.GetTradeStrategySymbolsAsync(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures, Arg.Any<CancellationToken>())
            .Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceOk<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.TradeStrategySymbolReadModel[]>([
                new() { Id = 1, Symbol = "ES", Exchange = "XCME", Currency = "USD" }]));
        // Stop after the first real policy publication/read; this regression must not create financial authority.
        configuration.GetEffectiveTradeSelectionVersionAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection.ResolvedTradeSelectionParameterSet>(new InvalidOperationException("publication clock captured")));
        var sut = new DevelopmentTradingPortfolioProvisioner(new() { Enabled = true }, new FinancialDevelopmentPolicy(true), configuration, market,
            Substitute.For<IPortfolioBusinessIdAllocator>(), Substitute.For<IPortfolioCommandApi>(), Substitute.For<IPortfolioFundCommandApi>(), Substitute.For<IPortfolioFinancialPolicyCommandApi>(),
            Substitute.For<IPortfolioQueryApi>(), Substitute.For<IPortfolioFinancialApi>(),
            new(Substitute.For<IPortfolioDbReadContext>(), Substitute.For<IPortfolioProjectionRebuilder>(), Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>()),
            new(), Substitute.For<ILogger<DevelopmentTradingPortfolioProvisioner>>(),
            workload: TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFutures, timeProvider: new FixedBusinessClock(at));

        await sut.Invoking(x => x.EnsureAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("publication clock captured");
        await configuration.Received(1).PublishAsync(TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration.StrategyParameterSetKind.TradeSelection,
            Arg.Any<Guid>(), Arg.Any<int>(), at.UtcDateTime.AddSeconds(-1), Arg.Any<CancellationToken>());
        await configuration.Received(1).GetEffectiveTradeSelectionVersionAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<string>(), at.UtcDateTime, Arg.Any<CancellationToken>());
        var fund = (FundMandateReadModel)typeof(DevelopmentTradingPortfolioProvisioner)
            .GetMethod("Fund", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(sut, [101, 701, "daily", TimeFrameType.Daily, Array.Empty<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey>()])!;
        Assert.Equal(year, fund.TradingYear);
        Assert.Equal(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), fund.EffectiveFromUtc);
        Assert.Equal(new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc), fund.EffectiveUntilUtc);
    }

    sealed class FixedBusinessClock(DateTimeOffset at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }

    [Fact]
    public void Defaults_are_complete_stable_and_valid_for_all_three_horizons()
    {
        var first = DevelopmentTradingPortfolioDefaults.ConstructionPolicies();
        var second = DevelopmentTradingPortfolioDefaults.ConstructionPolicies();

        first.Select(x => x.ParameterSetId).Should().Equal(second.Select(x => x.ParameterSetId));
        first.Select(x => x.TargetHorizon()).Should().Equal(
            TimeFrameType.Daily, TimeFrameType.Weekly, TimeFrameType.Monthly);
        first.Should().OnlyContain(x => x.Version == (x.TargetHorizon() == TimeFrameType.Daily ? 2 : 3));
        first.Single(x => x.TargetHorizon() == TimeFrameType.Daily).SchemaVersion.Should().Be(1);
        first.Where(x => x.TargetHorizon() != TimeFrameType.Daily).Should().OnlyContain(x => x.SchemaVersion == 3 && x.MinimumWingWidth == 50 && x.MaximumWingWidth == 50);
        foreach (var profile in DevelopmentTradingPortfolioDefaults.OptionCacheProfiles())
        {
            profile.Enabled.Should().BeTrue();
            profile.BiasRows.Select(x => (x.PutDelta.Target, x.CallDelta.Target)).Should().Equal((.16m, .16m), (.20m, .10m), (.10m, .20m));
            profile.BiasRows.Should().OnlyContain(x => x.PutWingWidths.SequenceEqual(new[] { 50m }) && x.CallWingWidths.SequenceEqual(new[] { 50m }));
        }
        foreach (var policy in first) policy.Invoking(x => x.Validate()).Should().NotThrow();
        DevelopmentTradingPortfolioDefaults.ActivationId(2026, TimeFrameType.Daily)
            .Should().NotBe(DevelopmentTradingPortfolioDefaults.ActivationId(2027, TimeFrameType.Daily));
    }

    [Fact]
    public void Published_construction_hash_survives_a_feed_capacity_change()
    {
        var id = Guid.Parse("4e4b2777-5cc8-46d1-43ee-44f06b1e418d");
        var policy = DevelopmentTradingPortfolioDefaults.ConstructionPolicies().Single(x => x.ParameterSetId == id);

        policy.Version.Should().Be(3);
        policy.Hash().Should().Be("f72606746079d99262927eab7013c04798575f2127110902565a06f6938583d5");
    }

    [Fact]
    public void Published_manifest_has_daily_futures_and_only_weekly_monthly_options_with_exact_profiles()
    {
        var method = typeof(DevelopmentTradingPortfolioProvisioner).GetMethod("BuildCatalog", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var manifest = method.Invoke(null, [new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogProduct(1, "ES", "XCME", "USD"),
            new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogProduct(2, "ES", "XCME", "USD")])!;
        var definitions = (TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogDefinition[])manifest.GetType().GetProperty("Definitions")!.GetValue(manifest)!;
        var deployments = definitions.Where(x => x.Key.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment).ToArray();
        deployments.Should().HaveCount(5);
        deployments.Where(x => x.Horizon == TimeFrameType.Daily).Should().ContainSingle().Which.Code.Should().Be("DevelopmentDailyFuture");
        deployments.Where(x => x.Horizon != TimeFrameType.Daily).Should().OnlyContain(x => !x.Code.Contains("Future"));
        foreach (var deployment in deployments)
        {
            deployment.Key.Version.Should().Be(DevelopmentTradingPortfolioDefaults.DeploymentVersion(deployment.Horizon));
            deployment.PipelineParameters.Single(x => x.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.OrderComposition).Version.Should().Be(deployment.Horizon == TimeFrameType.Daily ? 2 : 3);
            var composition = DevelopmentTradingPortfolioDefaults.ConstructionPolicies().Single(x => x.TargetHorizon() == deployment.Horizon);
            var reference = deployment.PipelineParameters.Single(x => x.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.OrderComposition);
            reference.Hash.Should().Be(composition.Hash());
        }
        foreach (var definition in definitions.Where(x => x.Key.Kind == TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.ParameterSet))
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition.OrderCompositionRules>(definition.Settings.GetRawText())!;
            foreach (var rule in rules.VariantRules)
            {
                var variant = definitions.Single(x => x.Key == rule.VariantKey);
                if (variant.Code.Contains("Future")) continue;
                rule.AllowedWidths.Should().Equal(50m);
                var condor = variant.Code.Contains("IronCondor");
                rule.BaseParameters.MinimumDaysToExpiry.Should().Be(condor ? 30 : 5);
                rule.BaseParameters.MaximumDaysToExpiry.Should().Be(condor ? 45 : 10);
                rule.BaseParameters.TargetDaysToExpiry.Should().Be(condor ? 45 : 5);
                rule.BaseParameters.TargetPutDelta.Should().Be(variant.Bias == "Balanced" ? .16m : variant.Bias == "Bullish" ? .20m : .10m);
                rule.BaseParameters.TargetCallDelta.Should().Be(variant.Bias == "Balanced" ? .16m : variant.Bias == "Bullish" ? .10m : .20m);
            }
        }
    }

    [Fact]
    public void Exact_structure_cache_pins_round_trip_and_reject_duplicate_or_missing_bindings()
    {
        foreach (var horizon in new[] { TimeFrameType.Weekly, TimeFrameType.Monthly })
        {
            var policy = DevelopmentTradingPortfolioDefaults.ConstructionPolicies().Single(x => x.TargetHorizon() == horizon);
            var copy = TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.SelectionConstructionPolicy.Read(policy.Serialize());
            copy.Hash().Should().Be(policy.Hash());
            foreach (var profile in DevelopmentTradingPortfolioDefaults.OptionCacheProfiles())
            {
                var pin = copy.CachePolicy(new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Structure, profile.StrategyDefinitionId, profile.StrategyDefinitionVersion));
                pin!.ParameterSetId.Should().Be(profile.ParameterSetId);
                pin.ConfigurationDigest.Should().Be(profile.Hash());
            }
            copy.CachePolicy(new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Structure, Guid.NewGuid(), 1)).Should().BeNull();
            (copy with { OptionChainCachePolicies = [copy.OptionChainCachePolicies![0], copy.OptionChainCachePolicies[0]] }).Invoking(x => x.Validate()).Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void Migration_recognizes_only_the_exact_original_reserved_deployments()
    {
        var method = typeof(DevelopmentTradingPortfolioProvisioner).GetMethod("LegacyDeployments", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var expected = new[] { "Future", "Vertical", "IronCondor" }.Select(f => (TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey?)new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey(
            TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment,
            TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogExamples.StableId("DevelopmentWeekly" + f), 1)).ToArray();
        ((bool)method.Invoke(null, [expected, new[] { TimeFrameType.Weekly }])!).Should().BeTrue();
        ((bool)method.Invoke(null, [expected.Take(2), new[] { TimeFrameType.Weekly }])!).Should().BeFalse();
        ((bool)method.Invoke(null, [expected, new[] { TimeFrameType.Monthly }])!).Should().BeFalse();
    }

    [Fact]
    public void Migration_recognizes_exact_version_two_permissions_but_rejects_modified_or_mixed_sets()
    {
        var method = typeof(DevelopmentTradingPortfolioProvisioner).GetMethod("LegacyDeployments", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var frames = new[] { TimeFrameType.Daily, TimeFrameType.Weekly, TimeFrameType.Monthly };
        var previous = frames.SelectMany(h => (h == TimeFrameType.Daily ? new[] { "Future" } : new[] { "Vertical", "IronCondor" })
            .Select(f => (TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey?)new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey(
                TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment,
                TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogExamples.StableId($"Development{h}{f}"), 2))).ToArray();
        ((bool)method.Invoke(null, [previous, frames])!).Should().BeTrue();
        ((bool)method.Invoke(null, [previous.Skip(1), frames])!).Should().BeFalse();
        var changed = previous.ToArray();
        changed[1] = changed[1]! with { Version = 3 };
        ((bool)method.Invoke(null, [changed, frames])!).Should().BeFalse();
        changed[1] = changed[0];
        ((bool)method.Invoke(null, [changed, frames])!).Should().BeFalse();
    }

    [Theory]
    [InlineData(1000000, 1000000)]
    [InlineData(100, 100)]
    [InlineData(1, 1)]
    public void Capital_allocation_preserves_the_exact_separately_entered_total(decimal capital, decimal expected)
    {
        var allocations = DevelopmentTradingPortfolioDefaults.CapitalAllocations(capital);
        allocations.Should().HaveCount(3);
        allocations.Sum().Should().Be(expected);
        allocations.Should().OnlyContain(x => x > 0);
    }

    [Fact]
    public async Task Refresh_preserves_valid_assignment_after_parent_portfolio_version_advances()
    {
        var now = new DateTime(2026, 11, 17, 13, 24, 0, DateTimeKind.Utc);
        var deployment = new TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey(
            TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment, Guid.NewGuid(), 2);
        var workflow = new IntrinsicTimeStrategyWorkflowOptions();
        workflow.ConfigureAssignments([new(101, 701, "Daily", "Future", "ES", TimeFrameType.Daily, deployment, 2, now.AddDays(-1), null)]);
        var queries = Substitute.For<IPortfolioQueryApi>();
        var fund = new FundMandateReadModel
        {
            PortfolioId = 101, FundId = 701, Name = "Daily", FundMandateVersion = 2, OperatingState = FundOperatingState.Active,
            DecisionHorizon = "Daily", EffectiveFromUtc = now.AddDays(-1), UnderlyingUniverse = ["ES"],
            PermittedTradeStrategyFamilies = [new(0, 0) { CatalogDeployment = deployment }]
        };
        queries.GetPortfolioAsync(101, null, CancellationToken.None).Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceResult<PortfolioReadModel>(
            new PortfolioReadModel { PortfolioId = 101, PortfolioVersion = 4, OperatingState = PortfolioOperatingState.Active, EffectiveFromUtc = now.AddDays(-1) }));
        queries.GetFundAsync(101, 701, null, CancellationToken.None).Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceResult<FundMandateReadModel>(fund));
        queries.GetAssignmentsAsync(101, 701, 2, CancellationToken.None).Returns(new TomasAI.IFM.Shared.EventSourcing.ServiceResult<FundTradeTemplateAssignmentReadModel[]>(
            [new() { PortfolioId = 101, PortfolioVersion = 3, FundId = 701, FundMandateVersion = 2, Enabled = true,
                DecisionHorizon = "Daily", EffectiveFromUtc = now.AddDays(-1), UnderlyingUniverse = ["ES"],
                TradeStrategyFamily = new(0, 0) { CatalogDeployment = deployment } }]));
        var sut = new DevelopmentTradingPortfolioProvisioner(
            new DevelopmentTradingPortfolioOptions { Enabled = true }, new FinancialDevelopmentPolicy(true),
            Substitute.For<IConfigurationDbContext>(), Substitute.For<IMarketDataApi>(), Substitute.For<IPortfolioBusinessIdAllocator>(),
            Substitute.For<IPortfolioCommandApi>(), Substitute.For<IPortfolioFundCommandApi>(), Substitute.For<IPortfolioFinancialPolicyCommandApi>(),
            queries, Substitute.For<IPortfolioFinancialApi>(),
            new DevelopmentTradingPortfolioIdentityRecovery(Substitute.For<IPortfolioDbReadContext>(),
                Substitute.For<IPortfolioProjectionRebuilder>(), Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>()),
            workflow, Substitute.For<ILogger<DevelopmentTradingPortfolioProvisioner>>());
        var signal = new FuturesItiSignalEntityId("ES20261218", DateOnly.FromDateTime(now), TimeFrameType.Daily);

        await sut.RefreshAssignmentsAsync(now, CancellationToken.None);
        workflow.ResolveAssignment(signal, now)?.FundId.Should().Be(701);

        queries.GetFundAsync(101, 701, null, CancellationToken.None).Returns(
            new TomasAI.IFM.Shared.EventSourcing.ServiceResult<FundMandateReadModel>(fund with { OperatingState = FundOperatingState.Paused }));
        await sut.RefreshAssignmentsAsync(now, CancellationToken.None);
        workflow.ResolveAssignment(signal, now).Should().BeNull();
    }

    [Fact]
    public async Task Provisioner_refuses_non_development_host_before_any_external_access()
    {
        var configuration = Substitute.For<IConfigurationDbContext>();
        var market = Substitute.For<IMarketDataApi>();
        var sut = new DevelopmentTradingPortfolioProvisioner(
            new DevelopmentTradingPortfolioOptions { Enabled = true }, new FinancialDevelopmentPolicy(false), configuration,
            market, Substitute.For<IPortfolioBusinessIdAllocator>(), Substitute.For<IPortfolioCommandApi>(),
            Substitute.For<IPortfolioFundCommandApi>(), Substitute.For<IPortfolioFinancialPolicyCommandApi>(),
            Substitute.For<IPortfolioQueryApi>(), Substitute.For<IPortfolioFinancialApi>(),
            new DevelopmentTradingPortfolioIdentityRecovery(
                Substitute.For<IPortfolioDbReadContext>(), Substitute.For<IPortfolioProjectionRebuilder>(),
                Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>()),
            new IntrinsicTimeStrategyWorkflowOptions(), Substitute.For<ILogger<DevelopmentTradingPortfolioProvisioner>>());

        await sut.Invoking(x => x.EnsureAsync()).Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Development host environment*");
        await market.DidNotReceiveWithAnyArgs().GetTradeStrategySymbolsAsync(default);
        await configuration.DidNotReceiveWithAnyArgs().GetTradeSelectionVersionAsync(default, default);
    }

    [Fact]
    public async Task Identity_recovery_returns_the_existing_financial_owner_without_replaying_history()
    {
        var database = Substitute.For<IPortfolioDbReadContext>();
        var rebuilder = Substitute.For<IPortfolioProjectionRebuilder>();
        var book = Book(1201);
        var portfolio = Portfolio(1201);
        database.ReadActiveBookByExecutionAccountAsync("Emulator", "IFM-EMULATOR-PAPER", Arg.Any<CancellationToken>())
            .Returns(book);
        database.GetPortfolioAsync(1201, Arg.Any<CancellationToken>()).Returns(portfolio);
        foreach (var fund in book.Funds)
            database.GetFundAsync(fund.FundId, Arg.Any<CancellationToken>())
                .Returns(new FundMandateReadModel { PortfolioId = 1201, FundId = fund.FundId });
        database.GetPolicyAsync(1001, null, Arg.Any<CancellationToken>())
            .Returns(new PortfolioFinancialPolicyReadModel { PortfolioId = 1201, PolicyId = 1001 });
        var sut = new DevelopmentTradingPortfolioIdentityRecovery(
            database, rebuilder, Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>());

        var result = await sut.ResolveAsync("Emulator", "IFM-EMULATOR-PAPER");

        result.Should().BeSameAs(portfolio);
        await rebuilder.DidNotReceiveWithAnyArgs().RebuildAsync(default!, default);
    }

    [Fact]
    public async Task Identity_recovery_rebuilds_only_the_authoritative_owner_streams_when_its_projection_is_missing()
    {
        var database = Substitute.For<IPortfolioDbReadContext>();
        var rebuilder = Substitute.For<IPortfolioProjectionRebuilder>();
        var book = Book(1201);
        var portfolio = Portfolio(1201);
        database.ReadActiveBookByExecutionAccountAsync("Emulator", "IFM-EMULATOR-PAPER", Arg.Any<CancellationToken>())
            .Returns(book);
        database.GetPortfolioAsync(1201, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PortfolioReadModel?>(null), Task.FromResult<PortfolioReadModel?>(portfolio));
        foreach (var fund in book.Funds)
            database.GetFundAsync(fund.FundId, Arg.Any<CancellationToken>())
                .Returns(new FundMandateReadModel { PortfolioId = 1201, FundId = fund.FundId });
        database.GetPolicyAsync(1001, null, Arg.Any<CancellationToken>())
            .Returns(new PortfolioFinancialPolicyReadModel { PortfolioId = 1201, PolicyId = 1001 });
        rebuilder.RebuildAsync(Arg.Any<PortfolioProjectionRebuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PortfolioProjectionRebuildResult(27, 9001, new('a', 64)));
        var sut = new DevelopmentTradingPortfolioIdentityRecovery(
            database, rebuilder, Substitute.For<ILogger<DevelopmentTradingPortfolioIdentityRecovery>>());

        var result = await sut.ResolveAsync("Emulator", "IFM-EMULATOR-PAPER");

        result.Should().BeSameAs(portfolio);
        await rebuilder.Received(1).RebuildAsync(
            Arg.Is<PortfolioProjectionRebuildRequest>(request =>
                request.Portfolios.SequenceEqual(new[] { new PortfolioId(1201) })
                && request.Funds.Select(x => x.Format()).SequenceEqual(new[] { "1201.5401", "1201.5501", "1201.5502" })
                && request.Policies!.SequenceEqual(new[] { new PortfolioFinancialPolicyId(1201, 1001) })),
            Arg.Any<CancellationToken>());
    }

    static FinancialBookConfiguration Book(int portfolioId) => new()
    {
        BookId = 1,
        PortfolioId = portfolioId,
        Environment = "Emulator",
        ExecutionAccountReference = "IFM-EMULATOR-PAPER",
        Funds =
        [
            Authority(5401),
            Authority(5501),
            Authority(5502),
        ],
    };

    static FinancialFundAuthority Authority(int fundId) => new()
    {
        FundId = fundId,
        Reference = new() { PolicyId = 1001 },
    };

    static PortfolioReadModel Portfolio(int portfolioId) => new()
    {
        PortfolioId = portfolioId,
        Name = "IFM Development Paper Portfolio",
        BaseCurrency = "USD",
        BrokerAccountRefs = ["IFM-EMULATOR-PAPER"],
    };
}

static class DevelopmentPolicyTestExtensions
{

    extension(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.SelectionConstructionPolicy policy)
    {
        public TimeFrameType TargetHorizon() =>
            policy.ParameterSetId == DevelopmentTradingPortfolioDefaults.ConstructionId(TimeFrameType.Daily) ? TimeFrameType.Daily :
            policy.ParameterSetId == DevelopmentTradingPortfolioDefaults.ConstructionId(TimeFrameType.Weekly) ? TimeFrameType.Weekly : TimeFrameType.Monthly;
    }
}
