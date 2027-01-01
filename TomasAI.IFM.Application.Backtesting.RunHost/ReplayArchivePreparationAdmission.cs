using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Additive historical preparation admission. The existing archive reader's authorization descriptor
/// is private to that reader; it never selects or disables ordinary application analytics.</summary>
public sealed class ReplayArchivePreparationAdmission
{
    readonly ApplicationAnalyticsScope authorization;
    readonly ReplayTimeProvider clock;
    public ReplayArchivePreparationAdmission(ReplayTimeProvider clock)
    {this.clock=clock;authorization=ApplicationAnalyticsScope.ForEsDailyReplay(clock);}
    public void Apply(IServiceCollection services)
    {
        services.RemoveAll<IEsDailyArchiveImportReader>();
        services.AddSingleton<IEsDailyArchiveImportReader>(provider=>new EsDailyArchiveImportReader(
            provider.GetRequiredService<IConfiguration>(),provider.GetRequiredService<IHostEnvironment>(),
            provider.GetRequiredService<SimpleInjector.Container>().GetInstance<ITradeBroker>(),provider.GetRequiredService<IMarketSessionCalendar>(),clock,
            authorization,provider.GetRequiredService<EsDailyPreparedHistoryFixture>()));
    }
    public void Configure(ActorSystemBootstrap bootstrap)
    {
        authorization.RequireClock(clock);
        bootstrap.ConfigurePreparationCommands(authorization.PreparationCommands);
        bootstrap.ConfigureStartupActors(authorization.PreparationReadActors);
    }
}
