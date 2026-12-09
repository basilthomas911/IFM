using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Domain.Reference.IntegrationTests.ParameterSets;

[Collection(ReferenceIntegrationInfrastructureCollection.Name)]
public sealed class ExactParameterSetVersionIntegrationTests(ReferenceIntegrationInfrastructureFixture infrastructure)
{
    [Fact]
    public async Task Real_api_and_query_actor_observe_publish_rename_and_retire_without_cached_lifecycle()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90)); var token = deadline.Token;
        var api = new ParameterSetsApi(infrastructure.ActorProducer); var id = Guid.NewGuid();
        var preview = await api.PreviewValuesAsync(id, ParameterSchemaRegistry.RegimeComponent, token: token);
        Assert.True(preview.Success, preview.ErrorMessage);
        var created = await api.CreateAsync(new() { CommandId = Guid.NewGuid(), EntityId = new(id), Name = "Exact read lifecycle",
            ComponentCode = preview.Value!.ComponentCode, SchemaVersion = preview.Value.SchemaVersion, Parameters = preview.Value }, token);
        Assert.True(created.Success, created.ErrorMessage);
        var draft = await SameVersionAsync(api, id, ParameterVersionStatus.Draft, token);
        var publish = await api.PublishAsync(new() { CommandId = Guid.NewGuid(), EntityId = new(id), Version = 1,
            ExpectedRevision = draft.CatalogRevision }, token);
        Assert.True(publish.Success, publish.ErrorMessage);
        var published = await SameVersionAsync(api, id, ParameterVersionStatus.Published, token);
        var rename = await api.RenameAsync(new() { CommandId = Guid.NewGuid(), EntityId = new(id), Version = 1,
            ExpectedRevision = published.CatalogRevision, Name = "Renamed after exact read", Description = "fresh metadata" }, token);
        Assert.True(rename.Success, rename.ErrorMessage);
        var renamed = await SameVersionAsync(api, id, ParameterVersionStatus.Published, token);
        Assert.Equal("Renamed after exact read", renamed.Name);
        var retire = await api.RetireAsync(new() { CommandId = Guid.NewGuid(), EntityId = new(id), Version = 1,
            ExpectedRevision = renamed.CatalogRevision }, token);
        Assert.True(retire.Success, retire.ErrorMessage);
        var retired = await SameVersionAsync(api, id, ParameterVersionStatus.Retired, token);
        Assert.Equal(published.Reference, retired.Reference);
        Assert.Equal(published.PublishedAtUtc, retired.PublishedAtUtc);
        Assert.NotNull(retired.RetiredAtUtc);
        foreach (var reference in new[] { retired.Reference with { PayloadSha256 = new('f', 64) },
            retired.Reference with { ComponentCode = "foreign" }, retired.Reference with { Version = 999 } })
        {
            var missing = await api.VersionAsync(reference, token);
            Assert.True(missing.Success, missing.ErrorMessage); Assert.Null(missing.Value);
        }
    }

    [Fact]
    public async Task PostgreSQL_exact_reads_match_full_snapshot_bytes_for_all_six_ES_daily_values_and_versions()
    {
        await using var fixture = await Database.CreateAsync(infrastructure.PostgresConnectionString);
        var values = new ParameterSetValue[]
        {
            ParameterSetValue.From(new EsDailyPortfolioParameterSet { ParameterSetId = Guid.NewGuid() }),
            ParameterSetValue.From(new EsDailyStrategyParameterSet { ParameterSetId = Guid.NewGuid(), Kind = EsDailyStrategyKind.MorningBull }),
            ParameterSetValue.From(new EsDailyStrategyParameterSet { ParameterSetId = Guid.NewGuid(), Kind = EsDailyStrategyKind.AfternoonBullFade }),
            ParameterSetValue.From(new EsDailyStrategyParameterSet { ParameterSetId = Guid.NewGuid(), Kind = EsDailyStrategyKind.AfternoonBearExtension }),
            ParameterSetValue.From(new EsDailyFailureFilterParameterSet { ParameterSetId = Guid.NewGuid() }),
            ParameterSetValue.From(new EsDailyMorningGuardParameterSet { ParameterSetId = Guid.NewGuid() })
        };
        foreach (var value in values)
        {
            var initial = Version(value); var id = value.SetId;
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetCreatedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 1, RequestHash = new('a', 64), Version = initial });
            await StorageParityAsync(fixture.Store, id);
            var published = initial with { Status = ParameterVersionStatus.Published, PublishedAtUtc = initial.CreatedAtUtc.AddDays(1), CatalogRevision = 2 };
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetVersionPublishedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 2, RequestHash = new('b', 64), Version = published });
            await StorageParityAsync(fixture.Store, id);
            var nextValue = value.WithIdentity(id, 2);
            var next = initial with { Reference = initial.Reference with { Version = 2, PayloadSha256 = ParameterValueCodec.Hash(nextValue) },
                Parameters = nextValue, CatalogRevision = 3 };
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetDraftSavedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 3, RequestHash = new('c', 64), Version = next });
            await StorageParityAsync(fixture.Store, id);
            var renamed = published with { Name = "Fresh set name", Description = "Current set description", CatalogRevision = 4 };
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetRenamedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 4, RequestHash = new('d', 64), Version = renamed });
            await StorageParityAsync(fixture.Store, id);
            var retired = renamed with { Status = ParameterVersionStatus.Retired, RetiredAtUtc = initial.CreatedAtUtc.AddDays(2), CatalogRevision = 5 };
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetVersionRetiredEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 5, RequestHash = new('e', 64), Version = retired });
            await StorageParityAsync(fixture.Store, id);
            var exact = await fixture.Store.GetParameterSetVersionAsync(id, 1);
            Assert.Equal(ParameterVersionStatus.Retired, exact!.Status); Assert.Equal(5, exact.CatalogRevision);
            Assert.Null(await fixture.Store.GetParameterSetVersionAsync(id, 999));
        }
        Assert.Null(await fixture.Store.GetParameterSetVersionAsync(Guid.NewGuid(), 1));
    }

    [Theory]
    [InlineData("metadata-hash")]
    [InlineData("typed-hash")]
    [InlineData("missing-metadata")]
    [InlineData("missing-typed")]
    public async Task Requested_corrupt_or_missing_projection_fails_both_read_paths(string fault)
    {
        await using var fixture = await Database.CreateAsync(infrastructure.PostgresConnectionString);
        var value = new FuturesItiSignalParameterModel().CreateTypedDraft(Guid.NewGuid()); var id = value.SetId;
        await fixture.Store.ProjectParameterSetAsync(new ParameterSetCreatedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
            Revision = 1, RequestHash = new('a', 64), Version = Version(value) });
        await StorageParityAsync(fixture.Store, id);
        await using var db = Connection(fixture.Connection); await db.OpenAsync();
        await using var corruption = await db.BeginTransactionAsync();
        // Deliberately damage only this newly created, test-owned database. Its normal
        // foreign keys prevent missing parent records; retain the materialized index
        // so both readers must detect missing authoritative payloads, not just absence.
        await using (var disable = new NpgsqlCommand("SET LOCAL session_replication_role = replica", db, corruption))
            await disable.ExecuteNonQueryAsync();
        await using var mutate = db.CreateCommand();
        mutate.Transaction = corruption;
        mutate.CommandText = fault switch
        {
            "missing-metadata" => "DELETE FROM reference_configuration.parameter_projection_record WHERE owner_id=$1 AND kind='parameter_catalog_version'",
            "missing-typed" => "DELETE FROM reference_configuration.parameter_value_version WHERE set_id=$1 AND version=1",
            "metadata-hash" => "UPDATE reference_configuration.parameter_projection_record SET content_sha256=repeat('0',64) WHERE owner_id=$1 AND kind='parameter_catalog_version'",
            _ => "UPDATE reference_configuration.parameter_value_version SET content_sha256=repeat('0',64) WHERE set_id=$1 AND version=1"
        };
        mutate.Parameters.AddWithValue(id); Assert.True(await mutate.ExecuteNonQueryAsync() > 0);
        await corruption.CommitAsync();
        if (fault == "typed-hash")
        {
            var exact = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Store.GetParameterSetVersionAsync(id, 1));
            var old = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Store.GetParameterSetSnapshotAsync(id));
            Assert.Equal("PARAM.PROJECTION_CONTENT_MISMATCH", exact.Message); Assert.Equal(old.Message, exact.Message);
        }
        else
        {
            var exact = await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Store.GetParameterSetVersionAsync(id, 1));
            var old = await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Store.GetParameterSetSnapshotAsync(id));
            Assert.Equal(old.Message, exact.Message);
        }
    }

    [Fact]
    public async Task Same_set_and_version_in_two_owned_databases_never_share_a_result()
    {
        await using var first = await Database.CreateAsync(infrastructure.PostgresConnectionString);
        await using var second = await Database.CreateAsync(infrastructure.PostgresConnectionString);
        var id = Guid.NewGuid();
        var value = new FuturesItiSignalParameterModel().CreateTypedDraft(id);
        var initial = Version(value);
        foreach (var pair in new[] { (Database: first, Name: "first run target"), (Database: second, Name: "second run target") })
            await pair.Database.Store.ProjectParameterSetAsync(new ParameterSetCreatedEvent { EntityId = new(id), CommandId = Guid.NewGuid(),
                Revision = 1, RequestHash = new('a', 64), Version = initial with { Name = pair.Name } });
        Assert.Equal("first run target", (await first.Store.GetParameterSetVersionAsync(id, 1))!.Name);
        Assert.Equal("second run target", (await second.Store.GetParameterSetVersionAsync(id, 1))!.Name);
        Assert.Equal("first run target", (await first.Store.GetParameterSetVersionAsync(id, 1))!.Name);
        await StorageParityAsync(first.Store, id);
        await StorageParityAsync(second.Store, id);
    }

    static async Task StorageParityAsync(ConfigurationDbContext store, Guid id)
    {
        var old = await store.GetParameterSetSnapshotAsync(id);
        foreach (var version in old.Versions)
        {
            var exact = await store.GetParameterSetVersionAsync(id, version.Reference.Version);
            Assert.NotNull(exact);
            Assert.Equal(MessagePackSerializer.Serialize(version), MessagePackSerializer.Serialize(exact));
        }
    }

    static async Task<ParameterSetVersion> SameVersionAsync(ParameterSetsApi api, Guid id, ParameterVersionStatus expected, CancellationToken token)
    {
        while (true)
        {
            var state = await api.StateAsync(id, token); Assert.True(state.Success, state.ErrorMessage);
            if (state.Value?.Versions.SingleOrDefault() is not { } value || value.Status != expected)
            { await Task.Delay(25, token); continue; }
            var exact = await api.VersionAsync(value.Reference, token); Assert.True(exact.Success, exact.ErrorMessage);
            Assert.NotNull(exact.Value);
            Assert.Equal(MessagePackSerializer.Serialize(value), MessagePackSerializer.Serialize(exact.Value));
            return exact.Value;
        }
    }

    static ParameterSetVersion Version(ParameterSetValue value)
    {
        value = value.WithIdentity(value.SetId, 1);
        return new(new(value.SetId, value.Version, value.ComponentCode, ParameterValueCodec.Hash(value)),
            "Exact-read fixture", "Projection parity only", value.SchemaVersion, ParameterVersionStatus.Draft, "",
            new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), "test", CatalogRevision: 1) { Parameters = value };
    }

    static NpgsqlConnection Connection(string settings)
        => new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(settings);

    internal sealed class Database(string adminConnection, string name, string connection, ConfigurationDbContext store) : IAsyncDisposable
    {
        internal string Connection => connection;
        internal ConfigurationDbContext Store => store;
        internal static async Task<Database> CreateAsync(string adminConnection, string prefix = "exact_parameter_")
        {
            if (prefix is not ("exact_parameter_" or "ifm_backtest_bundle_")) throw new ArgumentException("Fixture namespace differs.", nameof(prefix));
            var name = prefix + Guid.NewGuid().ToString("N");
            await using var admin = Connection(adminConnection); await admin.OpenAsync();
            await using (var create = new NpgsqlCommand("CREATE DATABASE " + name, admin)) await create.ExecuteNonQueryAsync();
            var connection = new NpgsqlConnectionStringBuilder(adminConnection) { Database = name }.ConnectionString;
            var settings = new DbConnectionSettings().Add(ConfigurationDbContext.ConfigurationDbConnection, connection, "System.Data.Postgres");
            var factory = Substitute.For<IDbContextFactory>();
            var store = new ConfigurationDbContext(settings, factory, NullLogger<DbProvider>.Instance); factory.ConfigurationDb.Returns(store);
            var result = new Database(adminConnection, name, connection, store);
            try { await new ConfigurationSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync(); return result; }
            catch { await result.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            using (var pool = Connection(connection)) NpgsqlConnection.ClearPool(pool);
            await using var admin = Connection(adminConnection); await admin.OpenAsync();
            await using var drop = new NpgsqlCommand("DROP DATABASE " + name + " WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
    }
}
