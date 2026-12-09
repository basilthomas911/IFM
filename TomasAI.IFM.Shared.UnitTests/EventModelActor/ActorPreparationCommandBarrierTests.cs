using Moq;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class ActorPreparationCommandBarrierTests
{
    [Fact]
    public async Task MixedActorAcceptsOnlyDeclaredPreparationAfterBootstrapAndBusinessRemainsBlocked()
    {
        var bootstrap = ActorSystemBootstrap.For(new Mock<IActorSupervisor>().Object);
        bootstrap.RequireCoordinatedStartup();
        string[] allowed = ["ImportHistory"];
        bootstrap.ConfigurePreparationCommands(new Dictionary<string, IReadOnlyCollection<string>> { ["MixedSession"] = allowed });
        allowed[0] = "ObserveTrade";
        Assert.Throws<InvalidOperationException>(() => bootstrap.DemandPreparationCommand("MixedSession", "ImportHistory"));
        bootstrap.Complete();
        Assert.Throws<InvalidOperationException>(() => bootstrap.DemandPreparationCommand("MixedSession", "ImportHistory"));
        await bootstrap.ActivateStartupAsync(default);
        bootstrap.DemandPreparationCommand("MixedSession", "ImportHistory");
        Assert.False(bootstrap.BusinessIsActive);
        Assert.Throws<InvalidOperationException>(() => bootstrap.DemandPreparationCommand("MixedSession", "ObserveTrade"));
        Assert.Throws<InvalidOperationException>(() => bootstrap.ConfigurePreparationCommands(new Dictionary<string, IReadOnlyCollection<string>> { ["MixedSession"] = ["ObserveTrade"] }));
        await bootstrap.ActivateAsync(default);
        bootstrap.DemandPreparationCommand("MixedSession", "ObserveTrade");
    }
    [Fact]
    public async Task UnconfiguredHostsKeepTheirExistingStartupBehavior()
    {
        var bootstrap = ActorSystemBootstrap.For(new Mock<IActorSupervisor>().Object);
        bootstrap.DemandPreparationCommand("LegacySession", "ObserveTrade");
        bootstrap.RequireCoordinatedStartup(); bootstrap.Complete();
        bootstrap.ConfigureStartupActors(["ExistingInitializer"]);
        await bootstrap.ActivateStartupAsync(default);
        bootstrap.DemandPreparationCommand("ExistingInitializer", "Seed");
        Assert.False(bootstrap.BusinessIsActive);
    }
}
