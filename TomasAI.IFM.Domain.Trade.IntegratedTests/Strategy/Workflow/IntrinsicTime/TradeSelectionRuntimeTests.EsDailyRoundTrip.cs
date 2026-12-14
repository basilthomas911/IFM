using TomasAI.IFM.Framework.Caching;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.MarketCondition;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    static int esDailyExecutionDays;
    sealed class EsDailyShortSessionCalendar(DateOnly shortDate) : TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar
    {
        readonly TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar normal = new();
        public DateOnly GetValueDate(DateTimeOffset timestamp) => normal.GetValueDate(timestamp);
        public bool IsTradingDate(DateOnly date) => normal.IsTradingDate(date);
        public TomasAI.IFM.Application.MarketData.Contracts.Historical.MarketSessionBounds GetSession(DateOnly date)
        {
            var session = normal.GetSession(date);
            if (date != shortDate) return session;
            var close = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(13, 0)), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
            return session with { EndUtc = new DateTimeOffset(close) };
        }
    }
    sealed class EsDailyExecutionClock : TimeProvider
    {
        public DateTimeOffset Now;
        public DateOnly SessionDate { get; }
        public EsDailyExecutionClock(bool monthEnd = false)
        {
            // Shared indicator owners must advance chronologically across cases;
            // never rewind or delete their committed history between scenarios.
            var day = new DateOnly(2026, 12, 7);
            var preceding = Interlocked.Increment(ref esDailyExecutionDays) - 1;
            var calendar = new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar();
            while (preceding > 0) { day = day.AddDays(1); if (calendar.IsTradingDate(day)) preceding--; }
            if (monthEnd)
            {
                var month = day.Month;
                for (var next = day.AddDays(1); next.Month == month; next = next.AddDays(1))
                    if (calendar.IsTradingDate(next)) { day = next; Interlocked.Increment(ref esDailyExecutionDays); }
            }
            SessionDate = day;
            Now = new(day.ToDateTime(new TimeOnly(14, 30), DateTimeKind.Utc));
        }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory, Trait("Category", "EsDailyAutomaticInputRecovery")]
    [InlineData(EsDailyStrategyKind.MorningBear,false)]
    [InlineData(EsDailyStrategyKind.MorningBull,false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade,false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension,false)]
    [InlineData(EsDailyStrategyKind.MorningBear,true)]
    [InlineData(EsDailyStrategyKind.MorningBull,true)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade,true)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension,true)]
    public Task EsDaily_input_recovery_and_position_protection_use_real_actor_workflows_and_emulator_fills(EsDailyStrategyKind kind,bool protectExisting)
        => EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract(kind,protectExisting?"SourceUnavailable":"InputRecovery",false);

    [Theory, Trait("Category", "EsDailyAutomaticRoundTrip")]
    [InlineData(EsDailyStrategyKind.MorningBear, "Target", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "Stop", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "Cutoff", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "ShortCutoff", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "SourceUnavailable", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "LostOwnershipEnqueue", false)]
    [InlineData(EsDailyStrategyKind.MorningBear, "MonthRollover", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "Target", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "LostOwnershipEnqueue", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "Stop", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "Cutoff", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "ShortCutoff", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "PressureAccept", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "PressureReject", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "SourceUnavailable", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "Entry15", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "DownsideFallback", false)]
    [InlineData(EsDailyStrategyKind.MorningBull, "MonthRollover", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "Target", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "Stop", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "Cutoff", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "PressureAccept", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "PressureReject", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, "SourceUnavailable", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Target", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Stop", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Cutoff", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Target", true)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Stop", true)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "Cutoff", true)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "PressureAccept", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "PressureReject", false)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, "SourceUnavailable", false)]
    public async Task EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract(EsDailyStrategyKind kind, string exit, bool late)
    {
        var inputRecoveryCase=exit=="InputRecovery";
        if(inputRecoveryCase)exit="Target";
        await using var isolation = await SharedOpeningActorIsolation.EnterAsync();
        foreach (var assembly in new[] { typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipBridge).Assembly,
            typeof(TomasAI.IFM.Application.Api.Server.Core.Hosting.Contracts.IApiServerLifecycle).Assembly,
            typeof(TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.DurableSubscriptionIntentStore).Assembly })
            output.WriteLine("Canonical ownership loaded assembly: " + System.Text.Json.JsonSerializer.Serialize(new { assembly.Location,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(assembly.Location))) }));

        await using var infrastructure = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyroundtrip", includeCql: false);
        await infrastructure.StartBrokerOnlyAsync();
        var clock = new EsDailyExecutionClock(monthEnd: exit == "MonthRollover");
        var ownershipFault = exit == "LostOwnershipEnqueue" ? new OwnershipEnqueueFault() : null;
        if (ownershipFault is not null) exit = "Target";
        var pressureCase = exit.StartsWith("Pressure", StringComparison.Ordinal);
        var pressureReject = exit == "PressureReject";
        if (pressureCase) exit = pressureReject ? "Rejected" : "Target";
        if (pressureCase) clock.Now = new(clock.SessionDate.ToDateTime(new TimeOnly(13, 55), DateTimeKind.Utc));
        if (inputRecoveryCase) clock.Now = new(clock.SessionDate.ToDateTime(new TimeOnly(13, 55), DateTimeKind.Utc));
        var cutoffExit = exit.EndsWith("Cutoff", StringComparison.Ordinal);
        var contract = clock.SessionDate < new DateOnly(2026, 12, 14) ? "ES20261218" : "ES20270319";
        var rawSymbol = contract == "ES20261218" ? "ESZ6" : "ESH7";
        var expiry = contract == "ES20261218" ? new DateOnly(2026, 12, 18) : new DateOnly(2027, 3, 19);
        var account = "IFM-ESDAILY-" + Guid.NewGuid().ToString("N");
        var ledgerPath = Path.Combine(Path.GetTempPath(), "IFM-EsDailyRoundTrip", Guid.NewGuid().ToString("N"), "ledger.json");
        using var ledger = new FileEmulatorLedgerStore(ledgerPath);
        using var latency = new EsDailyLatencyProbe($"{kind}-{exit}-{late}");
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, ExecuteDevelopmentOpenings = true };
        decimal gatePrice = 6000;
        EsDailyIndicatorEvidence? gateIndicators = null;
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands.ExecuteIntrinsicTimeStrategyWorkflowCommand? observedStart = null;
        await using var host = Host(services =>
        {
            ownershipFault?.Configure(services);
            services.RemoveAll<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeInputQueue>();
            services.AddSingleton(_ => new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeInputQueue(
                Path.Combine(Path.GetDirectoryName(ledgerPath)!, "native-inputs")));
            var container = (SimpleInjector.Container)services.Single(value => value.ServiceType == typeof(SimpleInjector.Container)).ImplementationInstance!;
            if (exit == "ShortCutoff")
            {
                var calendar = new EsDailyShortSessionCalendar(clock.SessionDate);
                services.RemoveAll<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>();
                services.AddSingleton<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>(calendar);
                container.RegisterInstance<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>(calendar);
            }
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock); container.RegisterInstance<TimeProvider>(clock);
            services.RemoveAll<IntrinsicTimeStrategyWorkflowOptions>(); services.AddSingleton(options);
            container.RegisterInstance(EmulatorScenario.Development(account)); container.RegisterInstance<IEmulatorLedgerStore>(latency.Wrap(ledger));
            var access = new TomasAI.IFM.Domain.Reference.ParameterSets.Model.SingleUserDevelopmentParameterAccessPolicy("Development", true);
            services.RemoveAll<IParameterAccessPolicy>(); services.AddSingleton<IParameterAccessPolicy>(access); container.RegisterInstance<IParameterAccessPolicy>(access);
            var market = Substitute.For<IMarketConditionAssessmentSnapshotProvider>();
            market.CaptureAsync(Arg.Any<MarketConditionAssessmentParameterSet>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var frozen = call.Arg<MarketConditionAssessmentParameterSet>();
                var input = AssessmentFixture.Command(TimeFrameType.Daily, call.Arg<DateTime>()) with
                { ParameterSet = frozen, MarketProfileId = frozen.MarketProfileId };
                var snapshot = TradeSelectionFixture.Snapshot(input);
                return ValueTask.FromResult((snapshot with { Observations = snapshot.Observations.Select(value => value with { ObservedAtUtc = snapshot.EvaluatedAtUtc }).ToArray() }).Seal());
            });
            market.CaptureDailyFuturesMarketAsync(Arg.Any<MarketConditionAssessmentParameterSet>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var frozen = call.Arg<MarketConditionAssessmentParameterSet>();
                var snapshot = TomasAI.IFM.Tests.Support.DailyFuturesGateTestScenario.Create(timestamp: call.Arg<DateTime>()).Snapshot;
                var cohort = gateIndicators ?? throw new InvalidOperationException("The real EMA/ATR cohort is not ready.");
                var at = DateTime.UnixEpoch.AddTicks(cohort.BarEndNs / 100);
                return ValueTask.FromResult((snapshot with { MarketProfileId = frozen.MarketProfileId, ReferenceInstrumentId = contract,
                    Quote = new(gatePrice, gatePrice, 10, 10),
                    Observations = snapshot.Observations.Select(value => value.SourceId.StartsWith("Atr", StringComparison.Ordinal)
                        ? value with { ObservedAtUtc = at, Value = value.SourceId == "AtrBaselineRatio" ? 1 : (decimal)cohort.Atr14 }
                        : value.SourceId == "LastTrade" ? value with { Value = gatePrice } : value).ToArray() }).Seal());
            });
            services.RemoveAll<IMarketConditionAssessmentSnapshotProvider>(); services.AddSingleton(market);
            container.RegisterSingleton<ICompositionPreparationStore>(() => new WorkflowMarketFixture(container.GetInstance<IDbContextFactory>().MarketDataDb,
                async key => await container.GetInstance<IDbContextFactory>().TradeDb.GetIntrinsicTimeStrategyWorkflowViewAsync(new(key.WorkflowId), CancellationToken.None)
                    ?? throw new InvalidOperationException("The committed workflow view is not projected."), clock,
                container.GetInstance<ICompositionRoutePlanStore>()));
            services.RemoveAll<ICompositionPreparationStore>(); services.AddSingleton(_ => container.GetInstance<ICompositionPreparationStore>());
            // Only the external market-worker boundary is simulated. Ownership mutations,
            // source validation, preparation persistence and handoff acknowledgements remain real.
            var subscriptionGeneration = Guid.NewGuid();
            var subscriptionWorker = Substitute.For<TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>();
            subscriptionWorker.ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>()).Returns(async call =>
            {
                var ct = call.Arg<CancellationToken>();
                var intent = await container.GetInstance<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore>()
                    .ReadAsync("IFM", "GLBX.MDP3", ct);
                foreach (var lease in intent.Authorities.SelectMany(value => value.Leases))
                {
                    var plan = await container.GetInstance<ICompositionRoutePlanStore>().ReadAsync(lease.Ticker.PricingPlanId!, ct);
                    Assert.NotNull(plan); plan.Validate();
                    Assert.Contains(plan.Futures, future => future.ContractId == lease.Ticker.ContractId);
                }
                return new TomasAI.IFM.Application.MarketData.Subscriptions.DurableRealization(intent.Revision, subscriptionGeneration, true);
            });
            ConfigureSyntheticEsDailyCompositionMarket(services, container, subscriptionWorker, clock,
                contract, rawSymbol, expiry, () => gatePrice);
            services.RemoveAll<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.CompositionDiscoveryHandoff>();
            services.AddSingleton(p => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.CompositionDiscoveryHandoff(
                p.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.ICommittedBusinessEventJournal>(),
                p.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore>(),
                p.GetRequiredService<ICompositionPreparationStore>(), subscriptionWorker));
        }, infrastructure.NatsUrl, actualPortfolio: true, actualMarketData: true).WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["TradeBroker:Emulator:AccountAlias"] = account, ["TradeBroker:Emulator:LedgerPath"] = ledgerPath,
                ["TradeBroker:Emulator:OfflineSimulation:CompletionSeconds"] = "2" })));
        _ = host.CreateClient();
        var startupOwners = new List<Type> { typeof(TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService),
            typeof(TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake) };
        if (ownershipFault is not null) startupOwners.Add(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffRecoveryService));
        await IsolatedApplicationStartup.StartAsync(host.Services, startupOwners.ToArray());
        // Qualified H2 fixtures deliver more than 150 individually committed
        // native inputs, as well as six months of prerequisite owner receipts.
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(pressureCase || exit == "MonthRollover" ? 8 : 4)); var token = deadline.Token;
        var services = host.Services; var database = services.GetRequiredService<IConfigurationDbContext>();
        Assert.NotNull(services.GetRequiredService<IEsDailyOpeningPreparation>());
        Assert.NotNull(services.GetRequiredService<EsDailyCapacitySettlementService>());
        // Publish labelled synthetic reference prerequisites through the real catalog owner.
        var definitions = services.GetRequiredService<IContainerInstance>().Resolve<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>();
        var definitionSnapshot = Guid.NewGuid();
        var raw = System.Text.Json.JsonSerializer.Serialize(new
        {
            hd = new { publisher_id = 1, instrument_id = 123456, rtype = 19, ts_event = "1796653800000000000" },
            ts_recv = "1796653800000000000", raw_symbol = rawSymbol, asset = "ES", instrument_class = "F", underlying_id = 0,
            currency = "USD", exchange = "CME", security_update_action = "A", expiration = ((new DateTimeOffset(expiry.ToDateTime(new TimeOnly(14, 30), DateTimeKind.Utc)).UtcTicks - DateTime.UnixEpoch.Ticks) * 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
            activation = "1700000000000000000", contract_multiplier = "50", min_price_increment = "250000000"
        });
        var exact = TomasAI.IFM.Shared.MarketData.Definitions.ExactInstrumentDefinition.Parse("GLBX.MDP3", raw);
        await definitions.InsertAsync(definitionSnapshot, 0, exact, token);
        await definitions.IndexSelectionAsync(new() { SnapshotId = definitionSnapshot, Dataset = "GLBX.MDP3", PublisherId = 1,
            InstrumentId = 123456, RawSymbol = rawSymbol, Root = "ES", InstrumentClass = "F", Currency = "USD", Exchange = "CME",
            Multiplier = 50, TickSize = .25m, DefinitionTimestampUtc = clock.Now,
            DefinitionDigest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw))),
            RawDefinitionReference = "Synthetic isolated ES execution prerequisite" }, token);
        var definitionCompletion = await NextSyntheticInstrumentCatalogCompletionAsync(definitions, clock.Now, token);
        await definitions.PublishAsync(new(definitionSnapshot, definitionCompletion.UtcDateTime, 1, ["GLBX.MDP3"]),
            [new(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures, "ES", "USD", "CME")], token);
        var owner = Random.Shared.Next(10000000, 900000000); options.PortfolioId = owner; options.FundId = owner;
        var references = new Dictionary<EsDailyStrategyKind, EsDailyWorkflowPolicyReference>();
        TradeSelectionBinding? fundedBinding = null;
        foreach (var strategy in Enum.GetValues<EsDailyStrategyKind>())
        {
            var binding = await PublishEsDailyExecutionCatalogAsync(services, strategy, owner, clock.Now.UtcDateTime, token);
            var activation = new TradeSelectionActivation { SchemaVersion = 2, ParameterSetId = Guid.NewGuid(), Version = 1,
                PortfolioId = owner, FundId = owner, InstrumentRoot = "ES", TargetHorizon = TimeFrameType.Daily,
                SelectionPolicyReference = binding.CommonPolicy, DeploymentKeys = binding.DeploymentSnapshots.Select(value => value.DeploymentKey).ToArray() };
            await database.InsertTradeSelectionActivationDraftAsync(activation, "ES Daily execution fixture", "integration");
            await database.PublishAsync(StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow, activation.ParameterSetId, 1, clock.Now.UtcDateTime.AddMinutes(-1));
            references[strategy] = new(activation.ParameterSetId, 1, activation.Hash(), activation.DeploymentKeys.Single());
            if (strategy == kind) fundedBinding = binding;
        }
        await InitializeWorkflowPortfolioAsync(services, fundedBinding!, esDaily: true, authorityValidUntilUtc: clock.Now.UtcDateTime.Date.AddDays(1));
        var profile = AssessmentFixture.Command(TimeFrameType.Daily, clock.Now.UtcDateTime).WorkflowView;
        var regime = profile.RegimeDiscoveryParameterSet!;
        var assessment = profile.AssessmentBinding!.Parameters with { MarketProfileId = "ESDaily-" + owner };
        await database.InsertRegimeDiscoveryDraftAsync(regime, "ES Daily execution fixture", "integration");
        await database.PublishAsync(StrategyParameterSetKind.RegimeDiscovery, regime.ParameterSetId, regime.Version, clock.Now.UtcDateTime.AddMinutes(-1));
        await database.InsertMarketConditionAssessmentDraftAsync(assessment, "ES Daily execution fixture", "integration");
        await database.PublishAsync(StrategyParameterSetKind.MarketConditionAssessment, assessment.ParameterSetId, assessment.Version, clock.Now.UtcDateTime.AddMinutes(-1));
        options.MarketConditionAssessmentProfileId = assessment.MarketProfileId;
        var added = await services.GetRequiredService<IMarketDataCommandApi>().AddFuturesContractAsync(new FuturesContractV3ReadModel
        { ContractId = contract, Symbol = "ES", SecurityType = "FUT", Description = "Synthetic execution fixture", LocalSymbol = rawSymbol,
            Currency = "USD", Exchange = "CME", Multiplier = "50", LastTradeDate = expiry }, true);
        Assert.True(added.Success, added.ErrorMessage);
        var id = new EsDailySessionEntityId(Guid.NewGuid(), clock.SessionDate, contract, "RawWithInitialBarCalibration.v1");
        var morningChoice = exit is "Entry15" or "DownsideFallback" ? exit : "Default";
        var deployed = await DeployEsDailyExecutionParametersAsync(services, id, account, owner, references, token,
            failures: pressureCase, morningChoice: morningChoice);
        var legacyRouting = Assert.IsAssignableFrom<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.IEsDailyLegacyTriggerSuppression>(
            services.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.IIntrinsicTimeWorkflowStartPolicy>());
        Assert.True(await legacyRouting.SuppressLegacyTriggerAsync(new(contract, id.Date, TimeFrameType.Daily), clock.Now.UtcDateTime, token));
        var cache = services.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowPreparedConfigurationCache>();
        var generation = ReadCacheInvalidation.Configuration;
        cache.PublishRegime(TimeFrameType.Daily, (await database.GetEffectiveRegimeDiscoveryAsync(clock.Now.UtcDateTime, TimeFrameType.Daily))!, generation, clock.Now.UtcDateTime);
        cache.Publish(assessment.MarketProfileId, TimeFrameType.Daily, (await database.GetEffectiveMarketConditionAssessmentAsync(clock.Now.UtcDateTime, assessment.MarketProfileId, "ES", TimeFrameType.Daily))!, generation, clock.Now.UtcDateTime);
        var (indicators, indicatorEnd) = await SeedEsDailyIndicatorsAsync(services, id.Date, contract, token,
            bearish: kind is EsDailyStrategyKind.AfternoonBearExtension or EsDailyStrategyKind.MorningBear,
            barEnd: pressureCase || inputRecoveryCase ? new(8, 55) : kind is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear ? new(9, 25) : new(12, 55));
        var source = services.GetRequiredService<EsDailySourceReadStore>(); var actors = services.GetRequiredService<IActorService>();
        long ordinal = 0;
        var committedSources = new List<ObserveEsDailyFramesCommand>();
        var indicatorSequence = 221;
        var unavailableInputs = false;
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands.GenerateFuturesItiSignalCommand? burstPrototype = null;
        decimal priorPrice = 6000;
        async Task Observe(decimal price, int hour, int minute, int second = 0, long size = 10)
        {
            clock.Now = new(id.Date.ToDateTime(new TimeOnly(hour + 5, minute, second), DateTimeKind.Utc));
            // A controlled clock jumps across preparation-worker intervals. Run
            // that same read-only preparation before delivering the next source.
            var preparedAt = clock.Now.UtcDateTime;
            var currentGeneration = ReadCacheInvalidation.Configuration;
            cache.PublishRegime(TimeFrameType.Daily, (await database.GetEffectiveRegimeDiscoveryAsync(preparedAt, TimeFrameType.Daily))!, currentGeneration, preparedAt);
            cache.Publish(assessment.MarketProfileId, TimeFrameType.Daily, (await database.GetEffectiveMarketConditionAssessmentAsync(preparedAt, assessment.MarketProfileId, "ES", TimeFrameType.Daily))!, currentGeneration, preparedAt);
            while (indicatorEnd.AddMinutes(5) <= clock.Now)
            {
                indicatorEnd = indicatorEnd.AddMinutes(5);
                indicators = await AdvanceEsDailyIndicatorCohortAsync(services, id.Date, contract, indicatorEnd, ++indicatorSequence, priorPrice, token);
            }
            priorPrice = price;
            gatePrice = price; gateIndicators = indicators;
            var nativeOrdinal = ++ordinal;
            var indicatorSource = services.GetRequiredService<IEventSourceActorDbContext>();
            var originalEma = (TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesEmaSignalGeneratedEvent)
                (await indicatorSource.GetEventLogByEventIdAsync(indicators.EmaEventLogId, token))!.ToDomainEvent()!;
            var originalAtr = (TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesAtrSignalGeneratedEvent)
                (await indicatorSource.GetEventLogByEventIdAsync(indicators.AtrEventLogId, token))!.ToDomainEvent()!;
            var atrMetadata = originalAtr.FuturesAtrSignal.Metadata!;
            var raw = new TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands.GenerateFuturesItiSignalCommand(
                contract, id.Date, TimeFrameType.Daily, clock.Now.UtcDateTime, (double)price, 0)
            {
                CommandId = Guid.NewGuid(), InputsFrozen = true,
                SourceCursor = new("GLBX.MDP3", 1, 123, deployed.Receipt.Activation!.SourceEpoch, nativeOrdinal,
                    nativeOrdinal, clock.Now.UtcDateTime, clock.Now.UtcDateTime),
                DailyAtr = new(contract, originalAtr.FuturesAtrSignal.AtrValue, atrMetadata.MarketDataAsOfUtc.UtcDateTime,
                    atrMetadata.CalculatedAtUtc.UtcDateTime, atrMetadata.SourceSequence),
                MorningObservation = new() { SourceId = Guid.NewGuid(),
                    EventTimestampNanoseconds = (clock.Now.UtcTicks - DateTime.UnixEpoch.Ticks) * 100,
                    Size = size, TradeUsable = true, ContractVerified = true,
                    EmaObservationId = originalEma.FuturesEmaSignal.Metadata.ObservationId.Value,
                    EmaBarEndUtc = originalEma.Observation.IntervalEndUtc.UtcDateTime,
                    EmaPublishedAtUtc = originalEma.FuturesEmaSignal.Metadata.CalculatedAtUtc.UtcDateTime,
                    Ema20 = originalEma.FuturesEmaSignal.Ema20, Ema50 = originalEma.FuturesEmaSignal.Ema50,
                    Ema200 = originalEma.FuturesEmaSignal.Ema200 }
            };
            raw = raw with { EsDailyInputs = new(raw.MorningObservation!, raw.DailyAtr!, originalAtr.EntityId.ValueDate) };
            if (unavailableInputs)
                raw = raw with { EsDailyInputs = null, DailyAtr = null,
                    MorningObservation = raw.MorningObservation! with { EmaObservationId = Guid.Empty } };
            raw = raw with { CommandId = EsDailyNativeCommandFactory.SourceIdentity(contract, id.Date, raw.SourceCursor!) };
            var request = EsDailyNativeCommandFactory.Create(id, deployed.Receipt.Activation.SourceEpoch, [raw], [unavailableInputs ? new() : indicators])
                with {AllowInputRecovery=true};
            if (unavailableInputs) request = request with { NativeCursor = request.NativeCursor! with { EntryAllowed = false, IndicatorsUnavailable = true } };
            var staleCatchup=inputRecoveryCase && nativeOrdinal==2;
            if(staleCatchup)
            {
                clock.Now=clock.Now.AddSeconds(30);
                request=request with {Frames=request.Frames.Select(frame=>frame with {Indicators=new()}).ToArray(),
                    NativeCursor=request.NativeCursor! with {EntryAllowed=false,IndicatorsUnavailable=true}};
            }
            if(inputRecoveryCase && nativeOrdinal==1)
            {
                // Genuine upgrade boundary: the old actor operation committed,
                // but its input outbox ACK was lost. New delivery must recognize
                // that receipt instead of submitting a changed command payload.
                var legacy=request with {AllowInputRecovery=false};
                var committed=await actors.RequestAsync<ObserveEsDailyFramesCommand,EsDailySessionEntityId>(legacy,token);
                Assert.True(committed.Success,committed.ErrorMessage);
                request=legacy;
            }
            var intake = services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>();
            burstPrototype = raw;
            latency.Received(nativeOrdinal, raw.MorningObservation!.EventTimestampNanoseconds);
            using (latency.Span("input_wal_capture")) await intake.ConsumeAsync([raw], token);
            EsDailySessionDefinition? delivered = null;
            try
            {
                while (true)
                {
                    delivered = await source.SessionAsync(id, token);
                    if (delivered?.NativeCursor?.LastOrdinal >= nativeOrdinal) break;
                    if (!unavailableInputs && !(inputRecoveryCase && nativeOrdinal<=3)) Assert.Null(intake.Failure);
                    await Task.Delay(50, token);
                }
            }
            catch (OperationCanceledException error) when (token.IsCancellationRequested)
            {
                throw new TimeoutException($"Native intake timed out: session={id.Format()}; expected={nativeOrdinal}; "
                    + $"committed={delivered?.NativeCursor?.LastOrdinal}; health={intake.Failure}", error);
            }
            if (!unavailableInputs && !staleCatchup) Assert.Equal(indicators, request.Frames[0].Indicators);
            latency.Committed(nativeOrdinal);
            committedSources.Add(request);
            // Derive the normal command identity from committed evidence; never submit it here.
            var rows = await services.GetRequiredService<IEventSourceActorDbContext>().FindAggregateEventsAsync(id.CommandStream, request.CommandId, token);
            var row = rows.Single(value => value.ToDomainEvent() is EsDailySessionStateSnapshottedEvent);
            var fact = (EsDailySessionStateSnapshottedEvent)row.ToDomainEvent()!;
            if (fact.Definition.CapacityDecisionId is { } accepted && observedStart is null)
            {
                var decision = fact.Definition.Decisions.Single(value => value.Id == accepted);
                await latency.WaitForOpeningIfRequestedAsync(token);
                using var fixturePreparation = latency.Span("fixture_prepare_existing_opening");
                observedStart = await services.GetRequiredService<IEsDailyOpeningPreparation>().PrepareAsync(fact, new()
                { SessionId = id, Decision = decision, DecisionEventLogId = row.EventVersion, DecisionStreamVersion = row.StreamVersion,
                    DecisionSourceEventId = fact.Id, SourceEpoch = deployed.Receipt.Activation.SourceEpoch,
                    AssignmentId = deployed.Receipt.AssignmentId, AssignmentRevision = deployed.Receipt.AssignmentRevision,
                    Portfolio = deployed.Receipt.Activation.Portfolio, CalendarVersion = deployed.Receipt.Activation.CalendarVersion,
                    FlattenAtUtc = deployed.Receipt.Activation.FlattenUtc,
                    EntryWindowEndUtc = EsDailyDecisionSourceVerifier.EntryWindowEnd(deployed.Receipt.Activation, decision)!.Value }, token);
            }
        }
        if (exit == "RecordedBurstMeasurement")
        {
            await Observe(6000, 9, 30);
            await MeasureEsDailyRecordedBurstAsync(services, id, burstPrototype!, indicators, clock, token);
            return;
        }
        if(inputRecoveryCase)
        {
            unavailableInputs=true;await Observe(6000,8,58);
            unavailableInputs=false;await Observe(6000,8,59);
            var failed=(await source.SessionAsync(id,token))!;
            Assert.True(failed.SourceInputsIncomplete);Assert.Empty(failed.Decisions);
            unavailableInputs=false;await Observe(6000,9,0);
            while(services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>().Failure is not null)
                await Task.Delay(20,token);
            var recovered=(await source.SessionAsync(id,token))!;
            Assert.False(recovered.SourceInputsIncomplete);Assert.True(recovered.InputRecovery!.VerifiedAtNs>0);
            Assert.Equal(failed.InputRecovery?.FirstUnavailableNs??failed.LastEventNs,recovered.InputRecovery.FirstUnavailableNs);
            Assert.Empty(recovered.Decisions);Assert.Null(recovered.CapacityDecisionId);
        }
        if (pressureCase)
            for (var minute = 0; minute < 30; minute++)
            { await Observe(6000, 9, minute); await Observe(6000, 9, minute, 30); }
        if (kind == EsDailyStrategyKind.MorningBull)
        {
            await Observe(6000, 9, 30); await Observe(5985, 9, 31); await Observe(6000, 9, 32);
            if (morningChoice == "DownsideFallback") await Observe(5999, 9, 32, 15);
            if (morningChoice != "Default") await Observe(6001.5m, 9, 32, 30);
            if (pressureReject)
                for (var second = 35; second < 60; second++) await Observe(second % 2 == 1 ? 6001.25m : 6000m, 9, 32, second, 1000);
            else if (pressureCase) await Observe(6001.25m, 9, 32, 59, 1000);
            // Once the 15% crossing selects entry, let its real workflow fill
            // before advancing the controlled clock to another market frame.
            if (morningChoice != "Entry15") await Observe(6002.5m, 9, 33);
        }
        else if (kind == EsDailyStrategyKind.MorningBear)
        {
            await Observe(6000, 9, 30); await Observe(5985, 9, 31); await Observe(5977.5m, 9, 32);
        }
        else if (kind == EsDailyStrategyKind.AfternoonBullFade)
        {
            if (pressureCase)
                for (var minute = 30; minute < 60; minute++)
                { await Observe(6000, 12, minute); await Observe(6000, 12, minute, 30); }
            await Observe(6000, 13, 0); await Observe(5985, 13, 1); await Observe(6000, 13, 2);
            if (pressureCase)
            {
                for (var minute = 3; minute < 30; minute++)
                { await Observe(6000, 13, minute); await Observe(6000, 13, minute, 30); }
                if (pressureReject) await Observe(6009, 13, 29, 59, 1000);
                else for (var second = 35; second < 60; second++) await Observe(second % 2 == 1 ? 6009 : 6000, 13, 29, second, 1000);
            }
            await Observe(6010.25m, 13, 30);
        }
        else
        {
            var prices = new[] { 6000m, 5985, 5982, 5979, 5976, 5973, 5970, 5969.75m, 5967 };
            if (pressureCase)
                for (var minute = 30; minute < 60; minute++)
                { await Observe(6000, 12, minute); await Observe(6000, 12, minute, 30); }
            for (var index = 0; index < prices.Length; index++)
            {
                if (pressureCase && index == prices.Length - 1)
                {
                    for (var minute = 8; minute < 30; minute++)
                    { await Observe(5969.75m, 13, minute); await Observe(5969.75m, 13, minute, 30); }
                    if (pressureReject)
                        for (var second = 35; second < 60; second++) await Observe(second % 2 == 1 ? 5970.75m : 5969.75m, 13, 29, second, 1000);
                    else await Observe(5969.5m, 13, 29, 59, 1000);
                }
                await Observe(prices[index], index == prices.Length - 1 && late ? 15 : 13,
                    index == prices.Length - 1 ? late ? 10 : 30 : index);
            }
        }
        if (pressureCase)
        {
            var candidate = Assert.Single((await source.SessionAsync(id, token))!.Decisions, value => value.Policy == EsDailyPolicyIds.For(kind));
            Assert.True(candidate.Pressure.Qualified, System.Text.Json.JsonSerializer.Serialize(candidate));
            Assert.True(candidate.Pressure.HistoryQualified, System.Text.Json.JsonSerializer.Serialize(candidate));
            Assert.True(candidate.Pressure.CoverageSeconds >= 900);
            Assert.Equal(1, candidate.Pressure.FailureSeverity);
            Assert.True(candidate.Pressure.Activity >= 1);
            if (pressureReject)
            {
                Assert.False(candidate.Accepted);
                Assert.Equal(kind == EsDailyStrategyKind.AfternoonBullFade ? "RejectFadeStrongWavePressure" : "RejectContinuationPoorWaveProgress", candidate.Reason);
                Assert.Null(observedStart);
                Assert.Null((await source.SessionAsync(id, token))!.CapacityDecisionId);
                Assert.Empty(await services.GetRequiredService<IDbContextFactory>().TradeDb.GetFundOrderFillsAsync(owner, owner, id.Date, 0, Guid.Empty, token));
                await global::SupervisorTestLifecycle.ShutdownAsync(services);
                return;
            }
            Assert.True(candidate.Accepted);
            Assert.True(kind == EsDailyStrategyKind.AfternoonBullFade ? candidate.Pressure.Efficiency < .50 : candidate.Pressure.Efficiency > .10);
        }
        Assert.NotNull(observedStart);
        var repository = services.GetRequiredService<SimpleInjector.Container>().GetInstance<IEventSourceActorStateRepository<IntrinsicTimeStrategyWorkflowCommandState>>();
        IntrinsicTimeStrategyWorkflowView? view = null;
        try
        {
            do { view = (await repository.LoadStateAsync(observedStart!, token)).CurrentView; if (view?.Status != WorkflowStrategyMachineStatus.Started && view is not null) break; await Task.Delay(50, token); } while (true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            output.WriteLine("Workflow completion deadline; last persisted view: " + System.Text.Json.JsonSerializer.Serialize(new
            { view?.Status, view?.StopReasonCode, view?.RegimeDiscovery, view?.MarketCondition, view?.TradeSelection,
                view?.OrderComposition, view?.RiskManagement, view?.FinancialHandoff }));
            throw;
        }
        Assert.True(view!.Status == WorkflowStrategyMachineStatus.Completed, System.Text.Json.JsonSerializer.Serialize(new
        { view.Status, view.StopReasonCode, view.RegimeDiscovery, view.MarketCondition, view.TradeSelection, view.OrderComposition, view.RiskManagement }));
        Assert.Equal(StrategyWorkflowOutcome.Completed, view.Outcome);
        Assert.True(view.PortfolioRiskDecision?.Status == TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.PortfolioRiskDecisionStatus.ExecuteTradeOrders,
            System.Text.Json.JsonSerializer.Serialize(new { view.PortfolioRiskDecision, view.RiskExplanation, view.FinancialHandoff }));
        Assert.NotNull(view.OpeningExecutionRoute);
        Assert.Equal(2, view.SelectionBinding!.SchemaVersion);
        var openingSource = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events.WorkflowStrategyStateUpdatedEvent
        { State = view, WorkflowId = view.WorkflowId };
        Assert.Single(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Model.StrategyOpeningIntentFactory.Create(openingSource, clock.Now.UtcDateTime));
        if (exit == "UnfilledExpiry")
        {
            await AssertUnfilledEsDailyExpiryAsync(services, view, clock, ledger, owner, token);
            await global::SupervisorTestLifecycle.ShutdownAsync(services);
            return;
        }
        var opening = await AssertOpeningAsync(services, view, token);
        Assert.Equal(1, opening.Execution!.OrderQuantity);
        Assert.Equal(EsDailyPolicyIds.For(kind), view.DailyFuturesEntry!.Policy);
        if (morningChoice != "Default")
            Assert.Equal(morningChoice == "Entry15" ? .15m : .25m, view.DailyFuturesEntry.EsDaily!.Decision.EntryFraction);
        var exitPrice = kind switch { EsDailyStrategyKind.MorningBull => 6010.25m, EsDailyStrategyKind.MorningBear => 5967m,
            EsDailyStrategyKind.AfternoonBullFade => 6005m, _ => 5959.5m };
        var nextHour = kind is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear ? 9 : late ? 15 : 13;
        var nextMinute = kind is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear ? 34 : late ? 11 : 31;
        if (exit == "SourceUnavailable")
        {
            unavailableInputs = true;
            exitPrice = view.DailyFuturesEntry.EsDaily!.Decision.SignalPrice;
        }
        if (exit == "Stop")
        {
            var favorable = kind switch { EsDailyStrategyKind.MorningBull => 6008m, EsDailyStrategyKind.MorningBear => 5972m,
                EsDailyStrategyKind.AfternoonBullFade => 6005.25m, _ => 5961m };
            await Observe(favorable, nextHour, nextMinute++);
            var monitoredId = StrategyPositionId.Create(new TradeEntityId(owner, owner, opening.Order.Id.OrderId,
                opening.Order.Components.Single().ReservedTradeId), TradeStrategyKind.FuturesOutright);
            EsDailyPositionMonitoring? marked;
            while ((marked = (await services.GetRequiredService<IDbContextFactory>().TradeDb.GetStrategyPositionAsync(monitoredId))?.EsDailyMonitoring)
                is null || marked.LastOrdinal < ordinal) await Task.Delay(50, token);
            Assert.Equal(view.DailyFuturesEntry.EsDaily!.Decision.TrailDistance, marked.TrailDistance);
            Assert.Equal(favorable, marked.Extreme);
            var beforeRestart = MessagePack.MessagePackSerializer.Serialize(await source.SessionAsync(id, token));
            var supervisor = services.GetRequiredService<IActorSupervisor>();
            await supervisor.RestartAsync(new ActorMailboxId(ActorType.Command, ObserveEsDailyFramesCommand.Actor), token);
            await supervisor.RestartAsync(new ActorMailboxId(ActorType.Command,
                TomasAI.IFM.Domain.Trade.Shared.Futures.Position.FuturesPositionActorNames.Command), token);
            Assert.Equal(beforeRestart, MessagePack.MessagePackSerializer.Serialize(await source.SessionAsync(id, token)));
            exitPrice = favorable - view.DailyFuturesEntry.EsDaily!.Decision.TradeDirection * view.DailyFuturesEntry.EsDaily.Decision.TrailDistance;
        }
        if (cutoffExit)
        {
            // No market observation at the deadline: the hosted clock owner must initiate the close.
            exitPrice = view.DailyFuturesEntry.EsDaily!.Decision.SignalPrice;
            clock.Now = new DateTimeOffset(deployed.Receipt.Activation!.FlattenUtc).AddSeconds(1);
        }
        else await Observe(exitPrice, nextHour, nextMinute);
        // Exit orders must be generated by strategy monitoring, never by a manual close command.
        var tradeId = new TradeEntityId(owner, owner, opening.Order.Id.OrderId, opening.Order.Components.Single().ReservedTradeId);
        var trades = services.GetRequiredService<IDbContextFactory>().TradeDb;
        var positionId = StrategyPositionId.Create(tradeId, TradeStrategyKind.FuturesOutright);
        var broker = services.GetRequiredService<IContainerInstance>().Resolve<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
        EstablishedTradeDefinition? trade;
        var closingQuoted = false;
        var closeDiagnosticTimer = System.Diagnostics.Stopwatch.StartNew();
        var closeDiagnosticCaptured = false;
        do
        {
            var orders = await trades.GetFundOrderFillsAsync(owner, owner, id.Date, 0, Guid.Empty, token);
            foreach (var row in orders.Where(value => value.OrderId != opening.Order.Id.OrderId))
            {
                var order = await trades.GetTradeOrderAsync(new(owner, owner, row.OrderId), token);
                Assert.Equal(TradeOrderPositionType.Closing, order!.PositionType);
                Assert.Equal(positionId, order.TargetPositionId);
                if (row.Status == OrderExecutionStatus.Submitted.ToString() && !closingQuoted)
                {
                    var matched = await broker.PublishMarketQuoteAsync(new(contract, exitPrice, exitPrice, 1, 1,
                        clock.Now.UtcDateTime, broker.Generation, clock.Now.UtcTicks), token);
                    closingQuoted = matched > 0;
                }
            }
            trade = await trades.GetEstablishedTradeAsync(tradeId, token);
            if (!closeDiagnosticCaptured && closeDiagnosticTimer.Elapsed > TimeSpan.FromSeconds(20))
            {
                closeDiagnosticCaptured = true;
                using var diagnosticDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    var diagnostics = await FinancialBoundaryTransactions().ExecuteOnceAsync(async (db, ct) =>
                        await db.ScalarAsync("SELECT jsonb_build_object('projectors',(SELECT jsonb_agg(to_jsonb(p)) FROM event_projector_state p WHERE outcome<>'Completed' OR errormessage<>''),'sources',(SELECT jsonb_agg(to_jsonb(e)) FROM (SELECT e.eventversion,e.streamversion,n.eventname,s.eventstream,encode(e.eventpayload,'base64') AS original_payload FROM event_log e JOIN event_name_id n USING(eventnameid) JOIN event_stream_id s USING(eventstreamid) WHERE s.eventstream LIKE '%.'||$1::text||'.%' ORDER BY e.eventversion DESC LIMIT 16) e))::text;", [owner], ct), diagnosticDeadline.Token);
                    var actualPosition = await trades.GetStrategyPositionAsync(positionId, diagnosticDeadline.Token);
                    var ownership = await services.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore>().ReadAsync("IFM", "GLBX.MDP3", diagnosticDeadline.Token);
                    var captured = System.Text.Json.JsonSerializer.Serialize(new { Kind="SyntheticControlledActorFixtureCloseDiagnostic", Owner=owner,
                        CurrentTrade=trade, Position=actualPosition, Ownership=ownership, BrokerCheckpoint=ledger.Load(), OriginalSourceRows=diagnostics });
                    var path = Path.Combine("E:/IFM/Backtesting/qualification/20261206", "canonical-actor-close-diagnostic-" + owner + ".json");
                    await File.WriteAllTextAsync(path, captured, diagnosticDeadline.Token);
                    output.WriteLine("Bounded close-phase diagnostic: " + path);
                }
                catch (Exception diagnosticError) { output.WriteLine("Bounded close-phase diagnostic failed: " + diagnosticError); }
            }
            if (trade?.Status == EstablishedTradeStatus.Closed) break;
            await Task.Delay(50, token);
        } while (true);
        var position = await WaitManualPositionAsync(services, positionId, false);
        Assert.Single(trade!.OriginalFills); Assert.Single(trade.ClosingFills);
        Assert.Equal(-trade.OriginalFills.Single().SignedQuantity, trade.ClosingFills.Single().SignedQuantity);
        Assert.Equal(exitPrice, trade.ClosingFills.Single().Price);
        Assert.False(position.IsOpen);
        Assert.All((await broker.GetAccountSnapshotAsync(token)).Positions, value => Assert.Equal(0, value.SignedQuantity));
        var emulatorCheckpoint = ledger.Load();
        Assert.NotNull(emulatorCheckpoint);
        Assert.Equal(2, emulatorCheckpoint.Orders.Length);
        Assert.All(emulatorCheckpoint.Orders, order =>
        {
            Assert.True(order.Filled);
            Assert.False(order.Cancelled);
            Assert.Equal(1, order.FilledStrategyUnits);
        });
        Assert.Equal(50m, position.ContractCashMultiplier);
        var grossPoints = trade.OriginalFills.Single().SignedQuantity * (exitPrice - trade.OriginalFills.Single().Price);
        Assert.Equal(grossPoints, position.RealizedPnl);
        var expectedReason = exit == "SourceUnavailable" ? "ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE"
            : exit == "Stop" ? kind == EsDailyStrategyKind.MorningBear ? "PLAN.ES_DAILY.TRAILING_DRAWDOWN" : "PLAN.ES_DAILY.TRAILING_STOP" : cutoffExit ? "PLAN.ES_DAILY.SESSION_FLATTEN"
            : kind is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear ? "PLAN.ES_DAILY.NATIVE_EXTENSION" : "PLAN.ES_DAILY.PRICE_TARGET";
        var exitWorkflow = await services.GetRequiredService<IDbContextFactory>().TradePlanDb.GetCurrentExitWorkflowAsync(positionId, id.Date, token);
        Assert.NotNull(exitWorkflow);
        Assert.True(exitWorkflow.ExitPlan.RequiresExit);
        Assert.Equal(expectedReason, exitWorkflow.ExitPlan.ReasonCode);
        Assert.NotEqual(Guid.Empty, exitWorkflow.SourcePlanEventId);
        // Clock decisions belong to the durable exit workflow. The raw-price
        // journal monitor advances only when a market frame is committed.
        if (!cutoffExit) Assert.Equal(expectedReason, position.EsDailyMonitoring!.ExitReason);
        while ((await source.SessionAsync(id, token))!.CapacityDecisionId is not null) await Task.Delay(50, token);
        var fees = trade.OriginalFills.Concat(trade.ClosingFills).Sum(value => value.Commission);
        var net = grossPoints * 50 - fees;
        Assert.Equal(net, position.DailyPnl);
        var financial = services.GetRequiredService<TomasAI.IFM.Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi>();
        var balances = await financial.GetAccountBalancesAsync(new() { PortfolioId = owner, FundId = owner,
            Access = new("EsDailyRoundTripQualification", ["LedgerRead"], [owner]) }, new(), token);
        Assert.True(balances.Success, balances.ErrorMessage);
        Assert.Equal(1_000_000_000m + net, balances.Value!.Value!.Accounts.Single(value => value.AccountId == 101).Balance);
        var capacity = await financial.GetCapacityUsageAsync(new() { PortfolioId = owner, FundId = owner,
            Access = new("EsDailyRoundTripQualification", ["LedgerRead"], [owner]) }, new(), token);
        Assert.True(capacity.Success, capacity.ErrorMessage);
        Assert.NotNull(capacity.Value!.Value);
        Assert.Equal(0m, capacity.Value.Value.ReservedFundLossCapital ?? 0m);
        Assert.All(capacity.Value.Value.Scopes, scope =>
        {
            Assert.Equal(0m, scope.Held);
            Assert.Equal(0m, scope.Working);
            Assert.Equal(0m, scope.Position);
        });
        Assert.Equal(EmulatorScenario.Development(account).StartingCash + net, (await broker.GetAccountSnapshotAsync(token)).CashBalance);
        // Actual actor/NATS post-commit ownership transfer, independently of financial capacity release.
        // This fixture remains the explicit legacy synthetic $1bn execution profile, not a historical/50k claim.
        if (exit == "Target")
        {
            if (ownershipFault is not null)
            {
                await services.GetRequiredService<IActorSupervisor>().RestartAsync(new(ActorType.Command,
                    TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor.ActorName), token);
                await services.GetRequiredService<IActorSupervisor>().RestartAsync(new(ActorType.Command,
                    TomasAI.IFM.Domain.Trade.Order.Execution.Command.Actor.OrderExecutionCommandActor.ActorName), token);
                ownershipFault.Release();
            }
            var subscriptionStore = services.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore>();
            var expectedSources = new[] { "IntrinsicTimeWorkflow:" + view.WorkflowId,
                "TradeOrder:" + new OrderExecutionId(opening.Order.Id, opening.Execution.ExecutionAttemptId).Format(),
                "TradePosition:" + positionId.Format() };
            while (true)
            {
                var snapshot = await subscriptionStore.ReadAsync("IFM", "GLBX.MDP3", token);
                var owners = snapshot.Authorities.Where(value => expectedSources.Contains(value.SourceId, StringComparer.Ordinal)).ToArray();
                var handoffs = await services.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.ICommittedBusinessEventJournal>().ReadPendingHandoffsAsync(token);
                IReadOnlyList<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.DurableCompactionProof> compacted = [];
                var missing = expectedSources.Where(source => !owners.Any(value => value.SourceId == source)).ToArray();
                if (missing.Length > 0)
                {
                    try
                    {
                        compacted = await subscriptionStore.ReadCompactionProofsAsync("IFM", "GLBX.MDP3", snapshot.Revision,
                            missing.Select(source => { var colon = source.IndexOf(':'); return new TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.DurableCompactionRequest(source,
                                new(source[..colon], source[(colon + 1)..], "SelectedContracts")); }).ToArray(), token);
                    }
                    catch (InvalidDataException) { /* Missing or not-yet-terminal owners remain unproven and keep waiting. */ }
                    catch (InvalidOperationException error) when (error.Message == "Committed source was superseded by a newer handoff")
                    { /* Retry a fresh exact snapshot; never accept a proof at a superseded revision. */ }
                }
                if (owners.All(value => value.Status == TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.DurableAuthorityStatus.Terminal && value.Leases.Count == 0)
                    && missing.All(source => compacted.Any(proof => proof.SourceId == source && proof.SourceVersion > 0 && proof.SourceEventId != Guid.Empty && proof.FactDigest.Length == 64 && proof.FactDigest.All(Uri.IsHexDigit)))
                    && !handoffs.Any(value => value.ToDomainEvent() is TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events.WorkflowStrategyStateUpdatedEvent pending && pending.WorkflowId == view.WorkflowId))
                    break;
                await Task.Delay(50, token);
            }
            // Delayed old source deliveries after terminal compaction must not resurrect a lease or emit another marker.
            var beforeRetry = System.Text.Json.JsonSerializer.Serialize(await subscriptionStore.ReadAsync("IFM", "GLBX.MDP3", token));
            var verifier = services.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipVerifier>();
            var bridge = services.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipBridge>();
            var creations = new[] { await verifier.ReadOrderCreationAsync(opening.Execution.Id, token), await verifier.ReadPositionCreationAsync(positionId, token) };
            foreach (var original in creations)
                await bridge.ProjectAsync(original.ToDomainEvent(), new(nameof(TradeSelectionRuntimeTests), original.EventVersion, original.EventStreamId,
                    new(nameof(TradeSelectionRuntimeTests), original.EventVersion, TomasAI.IFM.Shared.EventProjector.EventProjectorEffectKind.TargetProjection),
                    original.CommandId, TomasAI.IFM.Shared.EventProjector.EventProjectionIdempotencyStrategy.NaturalKeyMutation, token, original.StreamVersion));
            Assert.Equal(beforeRetry, System.Text.Json.JsonSerializer.Serialize(await subscriptionStore.ReadAsync("IFM", "GLBX.MDP3", token)));
            ownershipFault?.AssertStableRetries();
            // Every committed candidate in this fixture-owned workflow/order/position scope must have
            // its normal owning disposition receipt, including filled openings, closing orders and settlement snapshots.
            while (true)
            {
                var missingReceipts = await FinancialBoundaryTransactions().ExecuteOnceAsync(async (db, ct) =>
                    await db.ScalarAsync("SELECT count(*) FROM event_log e JOIN event_name_id n USING(eventnameid) JOIN event_stream_id s USING(eventstreamid) LEFT JOIN business_subscription_projection_receipt r ON r.event_id=e.eventversion WHERE n.eventname IN ('WorkflowStrategyStateUpdatedEvent','WorkflowSubscriptionOwnershipTransferredEvent','OrderSubscriptionOwnershipTransferredEvent','OrderExecutionChangedEvent','FuturesPositionChangedEvent') AND (s.eventstream LIKE '%.'||$1::text||'.%' OR s.eventstream LIKE '%~'||$1::text||'~%') AND r.event_id IS NULL;", [owner], ct), token);
                if (Convert.ToInt64(missingReceipts, System.Globalization.CultureInfo.InvariantCulture) == 0) break;
                await Task.Delay(50, token);
            }
            var rejectedReceipts = await FinancialBoundaryTransactions().ExecuteOnceAsync(async (db, ct) =>
                await db.ScalarAsync("SELECT count(*) FROM business_subscription_projection_issue r JOIN event_log e ON e.eventversion=r.event_id JOIN event_stream_id s USING(eventstreamid) WHERE s.eventstream LIKE '%.'||$1::text||'.%' OR s.eventstream LIKE '%~'||$1::text||'~%';", [owner], ct), token);
            Assert.Equal(0, Convert.ToInt64(rejectedReceipts, System.Globalization.CultureInfo.InvariantCulture));
        }

        var settledRevision = (await source.SessionAsync(id, token))!.Revision;
        clock.Now = clock.Now.AddMinutes(1);
        var replayed = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(committedSources[0], token);
        Assert.True(replayed.Success, replayed.ErrorMessage);
        Assert.Equal(settledRevision, (await source.SessionAsync(id, token))!.Revision);
        if (exit == "MonthRollover")
        {
            await Observe(exitPrice, 15, 55);
            while (!(await source.HistoryAsync(id.HistoryId, token))!.Sessions.Any(session => session.Date == id.Date)) await Task.Delay(50, token);
            var supervisor = services.GetRequiredService<IActorSupervisor>();
            await supervisor.RestartAsync(new ActorMailboxId(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor), token);
            await supervisor.RestartAsync(new ActorMailboxId(ActorType.Command, ObserveEsDailyFramesCommand.Actor), token);
            var calendar = services.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>();
            var nextDate = id.Date.AddDays(1);
            while (!calendar.IsTradingDate(nextDate)) nextDate = nextDate.AddDays(1);
            Interlocked.Increment(ref esDailyExecutionDays);
            clock.Now = new(nextDate.ToDateTime(new TimeOnly(14, 25), DateTimeKind.Utc));
            var coordinator = services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySessionCoordinator>();
            var renewed = await coordinator.ResolveAsync(account, owner, owner, contract, nextDate, token);
            Assert.NotNull(renewed);
            Assert.NotEqual(id.Date.Month, nextDate.Month);
            Assert.Equal(new DateOnly(nextDate.Year, nextDate.Month, 1), renewed.Activation.Guard.ForecastMonth);
            Assert.Equal(deployed.Receipt.Activation!.Portfolio.Version + 1, renewed.Activation.Portfolio.Version);
            Assert.Equal(deployed.Receipt.AssignmentRevision + 1, renewed.Activation.AssignmentRevision);
            Assert.True(renewed.Activation.PressureHistoryOnly);
            Assert.Contains(id.Date, renewed.Activation.PriorEligibleSessions);
            Assert.Equal(renewed.Revision, (await coordinator.ResolveAsync(account, owner, owner, contract, nextDate, token))!.Revision);
            Assert.Equal(2, (await source.HistoryAsync(id.HistoryId, token))!.Calibrations.Length);
            // The deliberate cutoff observation above committed another old-
            // session frame before the new month's activation.
            settledRevision = (await source.SessionAsync(id, token))!.Revision;
        }
        var conflict = committedSources[0] with { Frames = [committedSources[0].Frames[0] with { Price = 6000.25m }] };
        Assert.False((await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(conflict, token)).Success);
        Assert.Equal(settledRevision, (await source.SessionAsync(id, token))!.Revision);
        var afterReplay = ledger.Load()!;
        Assert.Equal(emulatorCheckpoint.Orders.Length, afterReplay.Orders.Length);
        Assert.Equal(emulatorCheckpoint.Journal.Length, afterReplay.Journal.Length);
        Assert.Equal(emulatorCheckpoint.Cash, afterReplay.Cash);
        var intakeHealth = services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>().Failure;
        if (exit == "SourceUnavailable") Assert.Equal("ES_DAILY.SESSION_ORIGINAL_INPUTS_INCOMPLETE", intakeHealth);
        else Assert.Null(intakeHealth);
        output.WriteLine($"Automatic {kind}/{exit}/late={late} round trip: {tradeId.Format()}; entry={trade.OriginalFills.Single().Price}; exit={exitPrice}; gross={position.RealizedPnl}; net={net}; reason={position.EsDailyMonitoring?.ExitReason}");
        latency.Complete(observedStart!.EsDailyEntry!.Decision.SignalNs, observedStart.EsDailyEntry.Decision.SignalOrdinal);
        await global::SupervisorTestLifecycle.ShutdownAsync(services);
    }
}
