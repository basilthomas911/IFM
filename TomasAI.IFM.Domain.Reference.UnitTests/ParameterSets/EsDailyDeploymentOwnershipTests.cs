using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using Xunit;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyDeploymentOwnershipTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, -1)]
    public async Task Invalid_committed_identity_is_rejected_by_the_owner_before_storage(bool validId, long revision)
    {
        var source = Substitute.For<IEventSourceActorDbContext>();
        var database = Substitute.For<IConfigurationDbContext>();
        var factory = Substitute.For<IDbContextFactory>(); factory.ConfigurationDb.Returns(database);
        var store = new EsDailyDeploymentStore(source, factory);
        var definition = new EsDailyDeploymentDefinition(validId ? new(Guid.NewGuid()) : default,
            revision, null!, null!, []);
        await Assert.ThrowsAsync<ArgumentException>(async () => await store.ProjectOwnershipAsync(definition, default));
        Assert.Empty(database.ReceivedCalls());
        Assert.Empty(source.ReceivedCalls());
    }

    [Fact]
    public async Task Missing_key_never_falls_back_to_global_event_or_stream_discovery()
    {
        var source = Substitute.For<IEventSourceActorDbContext>();
        var database = Substitute.For<IConfigurationDbContext>();
        var factory = Substitute.For<IDbContextFactory>(); factory.ConfigurationDb.Returns(database);
        database.DbReader.Returns(database);
        var key = new ParameterVersionRef(Guid.NewGuid(), 1, "portfolio", new('a', 64));
        database.GetEsDailyDeploymentOwnersAsync(key, default).Returns(Array.Empty<Guid>());
        var store = new EsDailyDeploymentStore(source, factory);
        Assert.Null(await store.FindByPortfolioAsync(key, default));
        Assert.Empty(source.ReceivedCalls());
    }

    [Fact]
    public async Task Empty_rebuild_reads_only_the_bounded_actor_stream_catalog_and_publishes_nothing()
    {
        var source = Substitute.For<IEventSourceActorDbContext>();
        var factory = Substitute.For<IDbContextFactory>();
        source.ReadActorStreamNamesAsync(BeginEsDailyDeploymentCommand.Actor, "", 256, default).Returns(Array.Empty<string>());
        await new EsDailyDeploymentStore(source, factory).RebuildOwnershipAsync(default);
        Assert.Single(source.ReceivedCalls());
        await source.Received(1).ReadActorStreamNamesAsync(BeginEsDailyDeploymentCommand.Actor, "", 256, default);
        Assert.Empty(factory.ReceivedCalls());
    }
}
