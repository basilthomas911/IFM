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
    [Fact]
    public void Durable_intake_failure_is_required_live_pipeline_evidence_and_clears_after_recovery()
    {
        var now = DateTime.UtcNow;
        var failed = TomasAI.IFM.Application.Api.Server.Core.Development.Verification.RemoteLivePipelineProbe.NativeIntakeCheck(
            "ES_DAILY.PREOPEN_INPUTS_REQUIRE_POSITION_RECOVERY", now, true);
        Assert.True(failed.Required);
        Assert.Equal("Unhealthy", failed.Status);
        Assert.Contains("PREOPEN_INPUTS_REQUIRE_POSITION_RECOVERY", failed.Reason);
        var recovered = TomasAI.IFM.Application.Api.Server.Core.Development.Verification.RemoteLivePipelineProbe.NativeIntakeCheck(null, now, true);
        Assert.Equal("Healthy", recovered.Status);
        Assert.DoesNotContain("PREOPEN_INPUTS_REQUIRE_POSITION_RECOVERY", recovered.Reason);
    }

    [Fact]
    public void Unrelated_options_and_other_futures_do_not_block_unfunded_ES_preopen_replay()
    {
        var account = new TomasAI.IFM.Application.TradeBroker.Contracts.BrokerAccountSnapshot(
            "IFM-EMULATOR-TEST-PREOPEN", "USD", 50000, 50000, true, true, 1, DateTime.UtcNow,
            [new("ES20261120P7375", -1, 19.4m), new("ES20261120C7400", 1, 1m), new("NQ20261218", 1, 20000m)]);
        Assert.False(EsDailyNativeIntake.RequiresPreopenPositionRecovery(account, "ES20261218", false));
        Assert.True(EsDailyNativeIntake.RequiresPreopenPositionRecovery(account with { Complete = false }, "ES20261218", false));
        Assert.True(EsDailyNativeIntake.RequiresPreopenPositionRecovery(account, "ES20261218", true));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void Same_contract_exposure_retains_the_preopen_recovery_fence(int quantity, bool requiresRecovery)
    {
        var account = new TomasAI.IFM.Application.TradeBroker.Contracts.BrokerAccountSnapshot(
            "IFM-EMULATOR-TEST-PREOPEN", "USD", 50000, 50000, true, true, 1, DateTime.UtcNow,
            [new("ES20261218", quantity, 6000m)]);
        Assert.Equal(requiresRecovery, EsDailyNativeIntake.RequiresPreopenPositionRecovery(account, "ES20261218", false));
    }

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
