using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.ConfigurationDb;

public sealed class EsDailyDeploymentOwnershipTests(EventSourceActorSnapshotRangeFixture fixture) : IClassFixture<EventSourceActorSnapshotRangeFixture>
{
    async Task<(EsDailyDeploymentStore Store, ConfigurationDbContext Database)> CreateAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Username = "", Password = "" }.ConnectionString;
        var settings = new DbConnectionSettings().Add(ConfigurationDbContext.ConfigurationDbConnection, connection, "System.Data.Postgres");
        await ConfigurationSchemaDb.WithoutLookupDefaults(settings, NullLogger<DbProvider>.Instance)
            .CreateAsync(["reference_configuration", "es_daily_deployment_owner"]);
        var factory = Substitute.For<IDbContextFactory>();
        var database = new ConfigurationDbContext(settings, factory, NullLogger<DbProvider>.Instance);
        factory.ConfigurationDb.Returns(database);
        return (new(fixture.ActorEventDb, factory), database);
    }

    [Fact]
    public async Task Existing_snapshots_rebuild_keyed_ownership_and_restore_latest_revision_without_event_type_discovery()
    {
        var (store, _) = await CreateAsync();
        var id = new EsDailyDeploymentId(Guid.NewGuid()); var root = Root();
        await SaveAsync(id, 1, null);
        await SaveAsync(id, 2, root);
        var latest = await SaveAsync(id, 3, root);
        var sidecar = $"Command.{BeginEsDailyDeploymentCommand.Actor}.{id.Format()}.Snapshot";
        await fixture.ActorEventDb.SaveEventsAsync(sidecar, Guid.NewGuid(), new DomainEventCollection([
            new EsDailyDeploymentStateSnapshottedEvent { Id = Guid.NewGuid(), EntityId = id, Definition = latest }
        ]), 0, default);
        var empty = $"Command.{BeginEsDailyDeploymentCommand.Actor}.{Guid.NewGuid():N}";
        await fixture.ActorEventDb.GetEventStreamIdAsync(empty, default);
        var catalog = new List<string>(); var after = "";
        for (var page = 0; page < 32; page++)
        {
            var names = await fixture.ActorEventDb.ReadActorStreamNamesAsync(BeginEsDailyDeploymentCommand.Actor, after, 1);
            if (names.Length == 0) break;
            catalog.AddRange(names); after = names[^1];
        }
        Assert.Contains($"Command.{BeginEsDailyDeploymentCommand.Actor}.{id.Format()}", catalog);
        Assert.DoesNotContain(sidecar, catalog); Assert.DoesNotContain(empty, catalog);
        Assert.Equal(catalog.Order(StringComparer.Ordinal), catalog);
        Assert.Null(await store.FindByPortfolioAsync(root, default)); // No global fallback on an unbuilt projection.
        await store.RebuildOwnershipAsync(default);
        await store.RebuildOwnershipAsync(default);
        var owner = await store.FindByPortfolioAsync(root, default);
        Assert.Equal(id, owner!.Id); Assert.Equal(3, owner.Revision); Assert.Equal(3, owner.Operations.Length);
        Assert.Null(await store.FindByPortfolioAsync(root with { Version = 2 }, default));
        Assert.Null(await store.FindByPortfolioAsync(root with { ComponentCode = "other" }, default));
        Assert.Null(await store.FindByPortfolioAsync(root with { PayloadSha256 = new('b', 64) }, default));
        var direct = await store.ReadAsync(id, default);
        Assert.Equal(owner.Revision, direct!.Revision);
        await using var connection = new NpgsqlConnection(fixture.ConnectionString); await connection.OpenAsync();
        await using var count = new NpgsqlCommand("SELECT count(*) FROM event_log el JOIN event_stream_id s USING(eventstreamid) WHERE s.eventstream=$1", connection);
        count.Parameters.AddWithValue($"Command.{BeginEsDailyDeploymentCommand.Actor}.{id.Format()}");
        Assert.Equal(3L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Projection_retries_older_revisions_and_conflicts_preserve_the_latest_exact_owner()
    {
        var (_, database) = await CreateAsync();
        var id = Guid.NewGuid(); var first = Root(); var second = first with { Version = 2 };
        await database.ProjectEsDailyDeploymentOwnerAsync(id, 1, null);
        await database.ProjectEsDailyDeploymentOwnerAsync(id, 2, first);
        await database.ProjectEsDailyDeploymentOwnerAsync(id, 3, second);
        await database.ProjectEsDailyDeploymentOwnerAsync(id, 2, first);
        await database.ProjectEsDailyDeploymentOwnerAsync(id, 3, second);
        Assert.Empty(await database.GetEsDailyDeploymentOwnersAsync(first));
        Assert.Equal(id, Assert.Single(await database.GetEsDailyDeploymentOwnersAsync(second)));
        await Assert.ThrowsAsync<InvalidDataException>(() => database.ProjectEsDailyDeploymentOwnerAsync(id, 3, first));
        Assert.Equal(id, Assert.Single(await database.GetEsDailyDeploymentOwnersAsync(second)));
    }

    [Fact]
    public async Task Ambiguous_and_stale_ownership_fail_closed_without_selecting_an_arbitrary_stream()
    {
        var (store, database) = await CreateAsync(); var root = Root();
        var first = new EsDailyDeploymentId(Guid.NewGuid()); var second = new EsDailyDeploymentId(Guid.NewGuid());
        var a = await SaveAsync(first, 1, root); var b = await SaveAsync(second, 1, root);
        await store.ProjectOwnershipAsync(a, default); await store.ProjectOwnershipAsync(b, default);
        var ambiguity = await Assert.ThrowsAsync<InvalidOperationException>(() => store.FindByPortfolioAsync(root, default));
        Assert.Equal("ES_DAILY.ASSIGNED_DEPLOYMENT_AMBIGUOUS", ambiguity.Message);
        var staleRoot = Root(); var stale = new EsDailyDeploymentId(Guid.NewGuid());
        await SaveAsync(stale, 1, staleRoot);
        await SaveAsync(stale, 2, staleRoot with { Version = 2 });
        await database.ProjectEsDailyDeploymentOwnerAsync(stale.Value, 1, staleRoot);
        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() => store.FindByPortfolioAsync(staleRoot, default));
        Assert.Equal("ES_DAILY.OWNERSHIP_PROJECTION_STALE", mismatch.Message);
    }

    static ParameterVersionRef Root() => new(Guid.NewGuid(), 1, "strategy-workflow.es-daily-portfolio", new('a', 64));
    async Task<EsDailyDeploymentDefinition> SaveAsync(EsDailyDeploymentId id, int revision, ParameterVersionRef? root)
    {
        var operations = Enumerable.Range(1, revision).Select(index => new EsDailyDeploymentOperation(new Guid(index, 0, 0, new byte[8]), "fixture-operation")).ToArray();
        var definition = new EsDailyDeploymentDefinition(id, revision, new(), new() { Portfolio = root }, operations);
        var fact = new EsDailyDeploymentStateSnapshottedEvent { Id = Guid.NewGuid(), EntityId = id, Definition = definition,
            Subject = new(ActorType.Event, EsDailyDeploymentStateSnapshottedEvent.Actor, EsDailyDeploymentStateSnapshottedEvent.Verb, id.Format()) };
        await fixture.ActorEventDb.SaveEventsAsync($"Command.{BeginEsDailyDeploymentCommand.Actor}.{id.Format()}", Guid.NewGuid(), new DomainEventCollection([fact]), revision - 1, default);
        return definition;
    }
}
