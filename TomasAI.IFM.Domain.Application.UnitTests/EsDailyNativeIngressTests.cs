using System.Reflection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyNativeIngressTests
{
    public class UnusedServiceProxy : DispatchProxy
    {
        public int Calls { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        { Calls++; throw new InvalidOperationException("A pre-activation service was called."); }
    }
    static T Unused<T>() where T : class => DispatchProxy.Create<T, UnusedServiceProxy>();
    [Fact]
    public async Task Native_business_handoff_cannot_read_or_dispatch_before_application_activation()
    {
        var supervisor = Unused<IActorSupervisor>();
        var bootstrap = ActorSystemBootstrap.For(supervisor);
        bootstrap.RequireCoordinatedStartup(); bootstrap.Complete();
        var actors = Unused<IActorService>();
        var database = Unused<IEventSourceActorDbContext>();
        using var reader = new EsDailyIndicatorReceiptReader(database);
        var ingress = new EsDailyNativeSessionIngress(supervisor, actors, reader, TimeProvider.System);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ingress.ForwardAsync(
            new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 12, 7), "ES20261218", "Raw.v1"), Guid.NewGuid(),
            [new GenerateFuturesItiSignalCommand()], CancellationToken.None));
        Assert.Equal("ES_DAILY.APPLICATION_NOT_ACTIVE", error.Message);
        Assert.Equal(0, ((UnusedServiceProxy)(object)actors).Calls); Assert.Equal(0, ((UnusedServiceProxy)(object)database).Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_original_frozen_indicator_identity_is_not_replaced_with_current_database_values(bool frozen)
    {
        var database = Unused<IEventSourceActorDbContext>();
        using var reader = new EsDailyIndicatorReceiptReader(database);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(
            new GenerateFuturesItiSignalCommand { InputsFrozen = frozen, MorningObservation = new() }, CancellationToken.None));
        Assert.Equal("ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_REQUIRED", error.Message);
        Assert.Equal(0, ((UnusedServiceProxy)(object)database).Calls);
    }
}
