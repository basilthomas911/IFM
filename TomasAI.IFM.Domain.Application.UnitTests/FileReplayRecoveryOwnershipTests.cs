using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Recovery;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class FileReplayRecoveryOwnershipTests
{
    [Theory]
    [InlineData(MarketDataRecoveryOwnership.FileReplay)]
    [InlineData(MarketDataRecoveryOwnership.TokioDatasetOwner)]
    public async Task BackendOwnedFeedsNeverStartCompetingApiRecoveryPollingOrNotifications(MarketDataRecoveryOwnership ownership)
    {
        var market = Substitute.For<IMarketDataApi>(); market.DatasetRecoveryOwnership.Returns(ownership);
        var producer = Substitute.For<IJSActorProducer>(); var runtime = Substitute.For<IOptionPipelineRecoveryRuntime>();
        var coordinator = new OptionPipelineRecoveryCoordinator(runtime, NullLogger<OptionPipelineRecoveryCoordinator>.Instance);
        using var notification = new OptionFeedRecoveryNotificationService(market, producer,
            NullLogger<OptionFeedRecoveryNotificationService>.Instance, recovery: coordinator);
        using var supervision = new OptionPipelineRecoveryHostedService(coordinator,
            NullLogger<OptionPipelineRecoveryHostedService>.Instance, market);
        await notification.StartAsync(default); await supervision.StartAsync(default);
        await Task.WhenAll(notification.ExecuteTask!, supervision.ExecuteTask!).WaitAsync(TimeSpan.FromSeconds(2));
        runtime.DidNotReceive().Inspect();
        await market.DidNotReceive().GetBackendStatusAsync(Arg.Any<CancellationToken>());
        Assert.Empty(producer.ReceivedCalls());
        await notification.StopAsync(default); await supervision.StopAsync(default);
    }
}
