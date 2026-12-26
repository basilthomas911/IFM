using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventSourcing;

namespace Ifm.SnapshotNormalQualificationTests;

public sealed class PreparationAccountScopeTests
{
    [Theory]
    [InlineData(null, "IFM-EMULATOR-PAPER")]
    [InlineData("IFM-OWNED-SNAPSHOT-ACCOUNT", "IFM-OWNED-SNAPSHOT-ACCOUNT")]
    public async Task UnavailableAssignmentUsesConfiguredIdentityWithoutResolvingBrokerOrHistoryStore(string? configuredAlias, string expectedAlias)
    {
        var configuration = new ConfigurationManager();
        if (configuredAlias is not null) configuration["TradeBroker:Emulator:AccountAlias"] = configuredAlias;
        configuration["AppSettings:IntrinsicTimeStrategyWorkflow:FundId"] = "2";
        configuration["AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId"] = "3";
        var api = Substitute.For<IParameterSetsApi>();
        api.AssignedEsDailyBundleAsync(Arg.Any<ParameterAssignmentScope>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServiceResult<AssignedEsDailyPublicationBundle> { Success = false }));
        var brokerResolutions = 0;
        var services = new ServiceCollection();
        services.AddSingleton(api);
        services.AddSingleton<ITradeBroker>(_ => { ++brokerResolutions; throw new InvalidOperationException("Broker must remain unavailable"); });
        services.AddEsDailySnapshotCapture(configuration, "Development");
        configuration["TradeBroker:Emulator:AccountAlias"] = "IFM-CHANGED-AFTER-REGISTRATION";
        await using var provider = services.BuildServiceProvider();
        Assert.Equal(expectedAlias, provider.GetRequiredService<EsDailyConfiguredAccountScope>().AccountAlias);
        var memory = provider.GetRequiredService<EsDailySnapshotPreparationMemory>();
        var owner = new EsDailySnapshotPreparationOwner(provider, configuration,
            Substitute.For<IMarketSessionCalendar>(), TimeProvider.System,
            NullLogger<EsDailySnapshotPreparationOwner>.Instance, memory);
        using (owner)
            await owner.RefreshAsync("ES20261218", new DateOnly(2026, 11, 4), CancellationToken.None);
        var expectedScope = EsDailyParameterScopeModel.Create(expectedAlias, 2, 3);
        await api.Received(1).AssignedEsDailyBundleAsync(expectedScope, CancellationToken.None);
        Assert.Equal(0, brokerResolutions);
        Assert.Equal("AuthorizationUnavailable", memory.Read("ES20261218", new DateOnly(2026, 11, 4), long.MaxValue)!.Diagnostic);
        // No EsDailySourceReadStore was registered. An absent assignment needs no history query.
    }
}
