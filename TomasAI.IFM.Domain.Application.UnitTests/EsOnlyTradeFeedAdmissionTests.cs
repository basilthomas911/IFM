using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Recovery;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class EsOnlyTradeFeedAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saved_option_intent_is_checked_without_restoring_any_feed(bool savedIntent)
    {
        var date=new DateOnly(2026,11,9);
        var market=Substitute.For<IMarketDataApi>();
        TradeFeedRecoveryRegistration[] rows=savedIntent
            ? [new("retained-options",date,["ES-option"],DateTimeOffset.UtcNow)] : [];
        market.ReadTradeFeedRecoveryAsync(date,Arg.Any<CancellationToken>()).Returns(rows);
        using var service=new TradeFeedRecoveryStartupService(market,Substitute.For<IFuturesMarketSessionAuthority>(),
            Substitute.For<IActorSupervisor>(),Substitute.For<IJSActorProducer>(),NullLogger<TradeFeedRecoveryStartupService>.Instance,
            workload:TradingWorkloadPolicy.EsOnly);
        if (savedIntent)
        {
            var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>service.RestoreSessionAsync(date,CancellationToken.None));
            Assert.StartsWith("WORKLOAD.DISABLED:",error.Message);
            Assert.False(service.Current!.Restored);
        }
        else
        {
            await service.RestoreSessionAsync(date,CancellationToken.None);
            Assert.True(service.Current!.Restored);
        }
        await market.Received(1).ReadTradeFeedRecoveryAsync(date,Arg.Any<CancellationToken>());
        await market.DidNotReceiveWithAnyArgs().LoadTradeFeedRecoveryAsync(default!,default,default);
        await market.DidNotReceiveWithAnyArgs().EnableTradeFeedRecoveryAsync(default!,default,default);
        await market.DidNotReceiveWithAnyArgs().DisableTradeFeedRecoveryAsync(default!,default,default);
        await market.DidNotReceiveWithAnyArgs().CloseTradeFeedRecoveryAsync(default,default);
        await market.DidNotReceiveWithAnyArgs().GetBackendStatusAsync(default);
    }
}
