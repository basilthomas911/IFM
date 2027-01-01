using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayAnalyticsCompositionTests
{
    [Fact]
    public void Ordinary_startup_requires_receiver_registration_and_does_not_report_the_restricted_scopes_exclusions()
    {
        Assert.Contains("MarketDataClientReceiver/Reconcile",ReplayAnalyticsComposition.RequiredTimerOwners(true));
        Assert.DoesNotContain("MarketDataClientReceiver/Reconcile",ReplayAnalyticsComposition.RequiredTimerOwners(false));
        Assert.Equal(ReplayAnalyticsComposition.RequiredTimerOwners(true).Distinct().Count(),ReplayAnalyticsComposition.RequiredTimerOwners(true).Length);
        Assert.Empty(ReplayAnalyticsComposition.InactiveServices(true));
        Assert.NotEmpty(ReplayAnalyticsComposition.InactiveServices(false));
    }
    [Theory]
    [InlineData(true)][InlineData(false)]
    public void Ordinary_analytics_does_not_inherit_restricted_scope_or_es_only_contracts(bool ordinary)
    {
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"), new(Guid.NewGuid(), 1));
        var services = new ServiceCollection();
        services.AddSingleton(ApplicationAnalyticsScope.ForEsDailyReplay(clock));
        services.AddSingleton(RequiredFuturesContractSet.ReplayEsDaily);
        ReplayAnalyticsComposition.Apply(services, clock, ordinary);
        Assert.Equal(ordinary ? 0 : 1, services.Count(value => value.ServiceType == typeof(ApplicationAnalyticsScope)));
        var requirement = Assert.Single(services, value => value.ServiceType == typeof(RequiredFuturesContractSet)).ImplementationInstance;
        Assert.Same(ordinary ? RequiredFuturesContractSet.EsAndVx : RequiredFuturesContractSet.ReplayEsDaily, requirement);
    }
}
