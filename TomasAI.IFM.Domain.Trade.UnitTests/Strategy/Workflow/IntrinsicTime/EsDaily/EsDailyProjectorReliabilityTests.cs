using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyProjectorReliabilityTests
{
    [Fact]
    public void New_actor_effects_are_durable_without_mutating_legacy_rollout_settings()
    {
        var legacy = new EventProjectorReliabilityOptions { DurableProjectorAllowlist = [] };
        var session = EsDailyProjectorReliability.For("EsDailySessionEventProjector", legacy);
        Assert.True(session.FencedExecutionEnabled); Assert.True(session.TransactionalOutboxEnabled); Assert.True(session.BoundedRecoveryEnabled);
        Assert.Equal(["EsDailySessionEventProjector"], session.DurableProjectorAllowlist);
        Assert.False(legacy.FencedExecutionEnabled); Assert.False(legacy.TransactionalOutboxEnabled); Assert.Empty(legacy.DurableProjectorAllowlist!);
    }
}
