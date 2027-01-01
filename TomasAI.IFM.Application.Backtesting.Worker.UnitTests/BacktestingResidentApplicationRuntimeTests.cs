using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Registration/context routing only: no server start, NATS connection, SQL, actor startup or trading.
public sealed class BacktestingResidentApplicationRuntimeTests
{
    const string Pg = "Host=127.0.0.1;Port=15432;Database=ifm_unit_not_opened;Username=unit";
    const string Raw = "host=127.0.0.1;port=9042;keyspace=ifm_unit_not_opened";
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed record Run(ResidentReplayRunContext Context, BacktestingResidentFinancialRunState State, BacktestingResidentRunServices Services);

    [Fact]
    public async Task Installation_uses_one_clock_router_broker_and_transport_namespace_without_starting_services()
    {
        var runtime = new BacktestingResidentApplicationRuntime(new());
        var builder = Builder(); using var container = new Container(); container.Options.AllowOverridingRegistrations = true;
        await using var nats = new NatsConnectionManager(); var application = Guid.NewGuid();
        runtime.Install(builder, container, NullLogger.Instance, application, nats, BacktestingNatsOptions.DedicatedUrl, Settings(), StopPolicy());
        await using var services = builder.Services.BuildServiceProvider();
        Assert.Same(runtime.Clock, services.GetRequiredService<TimeProvider>());
        Assert.Same(runtime.Clock, services.GetRequiredService<IReplayClockBinding>().BusinessClock);
        Assert.Same(runtime.Clock, services.GetRequiredService<IReplayBusinessScheduler>().BusinessClock);
        Assert.Same(runtime.Router, services.GetRequiredService<IActorMessageOriginScope>());
        var options = services.GetRequiredService<BacktestingResidentNatsOptions>();
        Assert.Same(nats, ((INatsRuntimeBinding)options).ConnectionManager);
        Assert.Same(runtime.Clock, ((INatsRuntimeBinding)options).BusinessClock);
        Assert.Same(runtime.Router, ((INatsRuntimeBinding)options).ReplayWork);
        Assert.Equal("ifm.backtest." + application.ToString("N"), options.SubjectPrefix);
        Assert.Throws<InvalidOperationException>(() => options.SubjectPrefix = "different-run");
        Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IDbConnectionSettings>()["PortfolioDbConnection"].ConnectionString);
        Assert.Throws<InvalidOperationException>(() => runtime.Install(builder, container, NullLogger.Instance, application, nats,
            BacktestingNatsOptions.DedicatedUrl, Settings(), StopPolicy()));
    }

    [Fact]
    public async Task Same_metadata_and_storage_ports_select_two_explicit_original_run_bindings()
    {
        var runtime = new BacktestingResidentApplicationRuntime(new()); var builder = Builder();
        using var container = new Container(); container.Options.AllowOverridingRegistrations = true;
        await using var nats = new NatsConnectionManager();
        runtime.Install(builder, container, NullLogger.Instance, Guid.NewGuid(), nats, BacktestingNatsOptions.DedicatedUrl,
            Settings(), StopPolicy());
        await using var provider = builder.Services.BuildServiceProvider();
        var metadata = provider.GetRequiredService<IParameterAccessPolicy>();
        var settings = provider.GetRequiredService<IDbConnectionSettings>();
        var first = Register(runtime, "ifm_unit_first"); var second = Register(runtime, "ifm_unit_second");
        using var a = runtime.BindRun(first.Context, first.Services); using var b = runtime.BindRun(second.Context, second.Services);
        using (runtime.Router.EnterRun(first.Context))
        {
            metadata.Demand(ParameterCapability.Read);
            Assert.Contains("ifm_unit_first", settings["PortfolioDbConnection"].ConnectionString);
            Assert.Same(first.Services, runtime.RequireCurrentServices());
            using (runtime.Router.EnterRun(second.Context))
            {
                metadata.Demand(ParameterCapability.Publish);
                Assert.Contains("ifm_unit_second", settings["PortfolioDbConnection"].ConnectionString);
                Assert.Same(second.Services, runtime.RequireCurrentServices());
            }
            Assert.Contains("ifm_unit_first", settings["PortfolioDbConnection"].ConnectionString);
        }
        first.Services.Metadata.Received(1).Demand(ParameterCapability.Read);
        first.Services.Metadata.DidNotReceive().Demand(ParameterCapability.Publish);
        second.Services.Metadata.Received(1).Demand(ParameterCapability.Publish);
        await first.Services.Storage.DisposeAsync(); await second.Services.Storage.DisposeAsync();
        first.State.Scheduler.Dispose(); second.State.Scheduler.Dispose(); runtime.Router.Release(first.Context); runtime.Router.Release(second.Context);
    }

    [Fact]
    public async Task Capability_binding_is_one_shot_and_missing_or_released_bindings_fail_explicitly()
    {
        var runtime = new BacktestingResidentApplicationRuntime(new()); var run = Register(runtime, "ifm_unit_first");
        using (runtime.Router.EnterRun(run.Context)) Assert.Throws<InvalidOperationException>(() => runtime.RequireCurrentServices());
        var lease = runtime.BindRun(run.Context, run.Services);
        Assert.Throws<InvalidOperationException>(() => runtime.BindRun(run.Context, run.Services));
        lease.Dispose();
        using (runtime.Router.EnterRun(run.Context)) Assert.Throws<InvalidOperationException>(() => runtime.RequireCurrentServices());
        Assert.Throws<InvalidOperationException>(() => runtime.BindRun(run.Context, run.Services));
        await run.Services.Storage.DisposeAsync(); run.State.Scheduler.Dispose(); runtime.Router.Release(run.Context);
    }

    [Fact]
    public async Task Run_provider_keeps_original_concrete_owners_without_rebuilding_application_provider()
    {
        var runtime = new BacktestingResidentApplicationRuntime(new()); var first = Register(runtime, "ifm_unit_first");
        var second = Register(runtime, "ifm_unit_second"); var fallback = Substitute.For<IServiceProvider>();
        using var a = runtime.BindRun(first.Context, first.Services); using var b = runtime.BindRun(second.Context, second.Services);
        var provider = runtime.CreateRunServiceProvider(first.Context, fallback);
        using (runtime.Router.EnterRun(second.Context))
        {
            Assert.Same(first.Context.Clock, provider.GetService(typeof(TimeProvider)));
            Assert.Same(first.State.Scheduler, provider.GetService(typeof(ReplayBusinessScheduler)));
            Assert.Same(first.State.Emulator.Ledger, provider.GetService(typeof(EmulatorLedger)));
            Assert.Same(first.Services.Observations, provider.GetService(typeof(BacktestingBrokerObservationContext)));
            Assert.Same(first.Services.Scenario, provider.GetService(typeof(EmulatorScenario)));
            Assert.Same(first.State.Paper.Broker, provider.GetService(typeof(ITradeBroker)));
            Assert.Same(first.State.Paper.Workflow, provider.GetService(typeof(IntrinsicTimeStrategyWorkflowOptions)));
            Assert.Same(second.Context, runtime.Router.RequireCurrent());
        }
        fallback.DidNotReceive().GetService(typeof(EmulatorLedger));
        fallback.DidNotReceive().GetService(typeof(ITradeBroker));
        fallback.DidNotReceive().GetService(typeof(IntrinsicTimeStrategyWorkflowOptions));
        await first.Services.Storage.DisposeAsync(); await second.Services.Storage.DisposeAsync();
        first.State.Scheduler.Dispose(); second.State.Scheduler.Dispose(); runtime.Router.Release(first.Context); runtime.Router.Release(second.Context);
        Assert.Throws<InvalidOperationException>(() => provider.GetService(typeof(TimeProvider)));
    }

    static WebApplicationBuilder Builder()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Backtesting" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:PostgresConnection"] = Pg,
            ["ConnectionStrings:TradeTickQuoteDbConnection"] = Raw });
        return builder;
    }
    static BacktestingNormalFinancialSettings Settings() => new("PAPER", 100000m, 1m, TimeSpan.FromSeconds(2), EmulatorFuturesCashPolicies.IntradayEsVariationMargin, null, 0, null);
    static EsDailyStopRiskPolicy StopPolicy() => new(1, .02m, 2m, 0);
    static Run Register(BacktestingResidentApplicationRuntime runtime, string database)
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        var emulatorClock = new BacktestingEmulatorClock(clock); var scenario = emulatorClock.CreateScenario("PAPER", 100000m, 1m, TimeSpan.FromSeconds(2));
        var store = new InMemoryEmulatorLedgerStore(); var observations = new BacktestingBrokerObservationContext(clock, work, "PAPER");
        var ledger = new EmulatorLedger(scenario, emulatorClock, store, observations);
        var broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger), timeProvider: clock, replayObservationContext: observations);
        var replay = new EsDailyReplayExecutionBinding(clock, scheduler, "PAPER", 1, 1, Guid.NewGuid());
        var state = new BacktestingResidentFinancialRunState(scheduler, new(Substitute.For<IServiceProvider>(), broker, new(), replay), new(emulatorClock, ledger, broker));
        var context = runtime.Router.Register(clock, barrier, work, state);
        var settings = ApplicationStorageConnections.Create(Pg.Replace("ifm_unit_not_opened", database, StringComparison.Ordinal), Raw);
        var storage = new DbConnectionScope(context.RunId, settings, BacktestingResidentApplicationRuntime.ConnectionNames);
        var services = new BacktestingResidentRunServices(Substitute.For<IParameterAccessPolicy>(), Substitute.For<IEsDailyPreparedDeploymentScope>(),
            Substitute.For<IBacktestingOpeningCapitalAuthority>(), scenario, observations, store, storage);
        return new(context, state, services);
    }
}
