using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Real DI/owning context and joined schedule composition. No actor,
/// database connection, financial request, provider or broker order is started.</summary>
public sealed class ReplayFinancialAuthorityMaintenanceCompositionTests
{
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026,11,4,14,30,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly InMemoryEmulatorLedgerStore Store = new();
        internal readonly EmulatorLedger Ledger;
        internal readonly IPortfolioFinancialApi Financial = Substitute.For<IPortfolioFinancialApi>();
        internal readonly ServiceProvider Services;
        internal Fixture(bool registerFinancial = true)
        {
            Barrier = new(Clock.Identity);
            Scheduler = new(Clock, Barrier, new ReplayCausalWorkRegistry(Clock, Barrier));
            var settings = new DbConnectionSettings().Add(PortfolioDbContext.PortfolioDbConnection,
                "Host=127.0.0.1;Port=1;Database=ifm_backtest_authority_composition;Pooling=false", "System.Data.Postgres");
            var portfolio = new PortfolioDbContext(settings, NullLogger<DbProvider>.Instance);
            var factory = new DbContextFactory(new DbContextResolver(_ => portfolio));
            var services = new ServiceCollection().AddSingleton<IDbContextFactory>(factory);
            if(registerFinancial) services.AddSingleton(Financial);
            Services = services.BuildServiceProvider();
            var brokerClock = new BacktestingEmulatorClock(Clock);
            Ledger = new(brokerClock.CreateScenario("COMPOSITION-ONLY",50000,1,TimeSpan.FromSeconds(2)),brokerClock,Store);
        }
        internal ReplayFinancialAuthorityMaintenance Create() => ActivatorUtilities.CreateInstance<ReplayFinancialAuthorityMaintenance>(
            Services,Clock,Barrier,Services.GetRequiredService<IDbContextFactory>().PortfolioDb,Ledger,Store);
        public async ValueTask DisposeAsync(){Scheduler.Dispose();await Services.DisposeAsync();}
    }

    static ReplayPortfolioFinancialInput Input(DateTime at)
    {
        var deployments = Enum.GetValues<EsDailyStrategyKind>().Select(kind => EsDailyExecutionCatalog.Create(kind,42).Definitions
            .Single(value => value.Key.Kind == StrategyCatalogKind.Deployment)).Select(definition => new StoredStrategyCatalogDefinition(
                definition,new('b',64),CatalogLifecycleStatus.Published,at,"controlled composition",at,"controlled composition",null,null)).ToArray();
        var baseline = ReplayPortfolioFinancialBaselineBuilder.Create(Guid.NewGuid(),101,701,102,201,"COMPOSITION-ONLY",50000,
            new(0,1000,5000,24000,500000,10000,1,1),new(301,302,303,304,305,306),new(2026,11,4),new(2026,11,4),at,at.AddDays(1),deployments,includeMorningBear:true);
        return new(1,new('a',64),FinancialCanonicalHash.Compute(baseline),baseline,new(2026,11,4),50000,
            Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
    }

    [Fact]
    public async Task ActualRunStyleActivatorBindsOwningFactoryWithoutPrematureFinancialOrBrokerWork()
    {
        await using var f = new Fixture();var before=f.Ledger.LedgerHash;
        Assert.Null(f.Services.GetService<IPortfolioDbReadContext>());
        await using var owner=f.Create();
        Assert.Empty(f.Financial.ReceivedCalls());Assert.Equal(before,f.Ledger.LedgerHash);Assert.Null(f.Store.Load());
        Assert.DoesNotContain(ReplayFinancialAuthorityMaintenance.Owner,f.Scheduler.RegisteredOwners);
    }

    [Fact]
    public async Task MissingFinancialApiFailsActualActivatorBeforeAnyScheduleCanSatisfyReadiness()
    {
        await using var f=new Fixture(registerFinancial:false);
        Assert.Throws<InvalidOperationException>(()=>f.Create());
        Assert.DoesNotContain(ReplayFinancialAuthorityMaintenance.Owner,f.Scheduler.RegisteredOwners);
        Assert.Null(f.Store.Load());
    }

    [Fact]
    public async Task RequiredMaintenanceRegistrationBlocksReadinessUntilStartedAndRetiresOnJoinedDisposalWithFrozenClock()
    {
        await using var f=new Fixture();var at=f.Clock.GetUtcNow();var owner=f.Create();
        await Assert.ThrowsAsync<TimeoutException>(()=>f.Scheduler.WaitForOwnersAsync(
            [ReplayFinancialAuthorityMaintenance.Owner],TimeSpan.FromMilliseconds(30),default));
        owner.Start(Input(at.UtcDateTime),f.Scheduler,()=>new(2026,11,4));
        await f.Scheduler.WaitForOwnersAsync([ReplayFinancialAuthorityMaintenance.Owner],TimeSpan.FromMilliseconds(30),default);
        await owner.DisposeAsync();
        await Assert.ThrowsAsync<TimeoutException>(()=>f.Scheduler.WaitForOwnersAsync(
            [ReplayFinancialAuthorityMaintenance.Owner],TimeSpan.FromMilliseconds(30),default));
        Assert.Equal(at,f.Clock.GetUtcNow());Assert.Empty(f.Financial.ReceivedCalls());Assert.Null(f.Store.Load());
    }
}
