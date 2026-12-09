using System.Collections.Immutable;
using Moq;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class SupervisorProjectionContractPlanTests
{
    [Fact]
    public void Only_actual_registered_sources_are_read_and_missing_capabilities_remain_visible()
    {
        var runtime = new SupervisorRuntimeContext();
        Assert.Empty(runtime.CaptureProjectionContractPlan().Contracts);
        var owner = new Source("Owner", typeof(string), true);
        runtime.RegisterProjector(owner);
        var unknown = new Mock<ISupervisorProjectorMetricsSource>(MockBehavior.Strict);
        unknown.SetupGet(value => value.SupervisorProjectorKey).Returns("UnknownOwner");
        runtime.RegisterProjector(unknown.Object);
        var plan = runtime.CaptureProjectionContractPlan();
        var contract = Assert.Single(plan.Contracts);
        Assert.Equal(typeof(string), contract.SourceEventType);
        Assert.True(contract.UseDurableReplay);
        Assert.Equal("UnknownOwner", Assert.Single(plan.UnavailableProjectors));
        unknown.Verify(value => value.CaptureSupervisorSnapshot(), Times.Never);
        Assert.Equal(1, owner.Reads);
    }

    [Fact]
    public void New_registered_instance_replaces_old_owner_without_mutating_prior_snapshot()
    {
        var runtime = new SupervisorRuntimeContext();
        runtime.RegisterProjector(new Source("Owner", typeof(string), false));
        var earlier = runtime.CaptureProjectionContractPlan();
        runtime.RegisterProjector(new Source("Owner", typeof(int), true));
        var latest = runtime.CaptureProjectionContractPlan();
        Assert.False(Assert.Single(earlier.Contracts).UseDurableReplay);
        Assert.Equal(typeof(string), earlier.Contracts[0].SourceEventType);
        Assert.True(Assert.Single(latest.Contracts).UseDurableReplay);
        Assert.Equal(typeof(int), latest.Contracts[0].SourceEventType);
        Assert.Empty(latest.UnavailableProjectors);
    }

    sealed class Source(string key, Type eventType, bool durable) : ISupervisorProjectorMetricsSource,
        ISupervisorProjectionContractSource
    {
        public int Reads { get; private set; }
        public string SupervisorProjectorKey => key;
        public ImmutableArray<SupervisorProjectionContract> CaptureProjectionContracts()
        {
            Reads++;
            return [new("Actor", key, eventType, durable,
                EventProjectionIdempotencyStrategy.NaturalKeyMutation, true)];
        }
        public SupervisorProjectorSnapshot CaptureSupervisorSnapshot()
            => throw new InvalidOperationException("Contract collection must not collect operational metrics.");
    }
}
