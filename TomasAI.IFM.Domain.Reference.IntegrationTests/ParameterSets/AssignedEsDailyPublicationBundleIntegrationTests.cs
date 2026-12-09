using MessagePack;
using Npgsql;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage.Postgres;

namespace TomasAI.IFM.Domain.Reference.IntegrationTests.ParameterSets;

/// <summary>Query/serialization proof only. All services are owned by the existing
/// disposable Reference PG/NATS/API fixture; no real Development or replay target
/// is used. Projection fixture writes do not claim publication/strategy acceptance.</summary>
[Collection(ReferenceIntegrationInfrastructureCollection.Name)]
public sealed class AssignedEsDailyPublicationBundleIntegrationTests(ReferenceIntegrationInfrastructureFixture infrastructure)
{
    static readonly DateTime At = new(2026, 11, 4, 14, 0, 0, DateTimeKind.Utc);
    sealed record Graph(ParameterAssignmentScope Scope, ParameterSetVersion Root, ParameterSetVersion[] Children);

    [Fact]
    public async Task Real_NATS_query_roundtrips_exact_graph_and_observes_rename_retire_reassignment_and_disable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90)); var token = timeout.Token;
        var store = infrastructure.ConfigurationDb;
        var first = NewGraph(); await SeedAsync(store, first); await AssignAsync(store, first, 1);
        var api = new ParameterSetsApi(infrastructure.ActorProducer);
        var read = await ReadAsync(api, first.Scope, token);
        Assert.Equal(AssignedEsDailyBundleFailure.None, read.Failure);
        Assert.Equal(MessagePackSerializer.Serialize(first.Root), MessagePackSerializer.Serialize(read.Root));
        Assert.Equal(MessagePackSerializer.Serialize(first.Children), MessagePackSerializer.Serialize(read.Children));
        Assert.Equal(6, EsDailyPublishedBundle.Validate(read.Root!, read.Children, new(2026, 11, 4), At).Length);

        var renamed = first.Children[0] with { Name = "Fresh owning rename", Description = "Not a retained cache", CatalogRevision = 3 };
        await store.ProjectParameterSetAsync(new ParameterSetRenamedEvent { CommandId = Guid.NewGuid(), EntityId = new(renamed.Reference.SetId),
            Revision = 3, RequestHash = new('c', 64), Version = renamed });
        read = await ReadAsync(api, first.Scope, token);
        Assert.Equal(MessagePackSerializer.Serialize(renamed), MessagePackSerializer.Serialize(read.Children[0]));
        var retired = renamed with { Status = ParameterVersionStatus.Retired, RetiredAtUtc = At, CatalogRevision = 4 };
        await store.ProjectParameterSetAsync(new ParameterSetVersionRetiredEvent { CommandId = Guid.NewGuid(), EntityId = new(retired.Reference.SetId),
            Revision = 4, RequestHash = new('d', 64), Version = retired });
        read = await ReadAsync(api, first.Scope, token);
        Assert.Equal(AssignedEsDailyBundleFailure.None, read.Failure); // Owning read returns current status; business validator rejects it.
        Assert.Equal(ParameterVersionStatus.Retired, read.Children[0].Status);
        Assert.Throws<InvalidOperationException>(() => EsDailyPublishedBundle.Validate(read.Root!, read.Children, new(2026, 11, 4), At));

        var next = NewGraph(first.Scope.ConsumerId); await SeedAsync(store, next); await AssignAsync(store, next, 2);
        read = await ReadAsync(api, first.Scope, token);
        Assert.Equal(next.Root.Reference, read.Root!.Reference); Assert.Equal(2, read.Assignment!.Revision);
        Assert.Equal(next.Children.Select(value => value.Reference), read.Children.Select(value => value.Reference));
        await AssignAsync(store, next, 3, enabled: false);
        read = await ReadAsync(api, first.Scope, token);
        Assert.False(read.Assignment!.Enabled); Assert.Null(read.Root); Assert.Empty(read.Children);
        var absent = await ReadAsync(api, NewGraph().Scope, token);
        Assert.Null(absent.Assignment); Assert.Null(absent.Root); Assert.Empty(absent.Children);
    }

    [Fact]
    public async Task Real_NATS_query_rejects_assigned_foreign_ownership_and_wrong_exact_root_reference()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)); var token = timeout.Token;
        var graph = NewGraph(); await SeedAsync(infrastructure.ConfigurationDb, graph);
        var foreign = graph with { Scope = EsDailyParameterScopeModel.Create("Foreign-" + Guid.NewGuid().ToString("N"), 101, 7) };
        await AssignAsync(infrastructure.ConfigurationDb, foreign, 1);
        var api = new ParameterSetsApi(infrastructure.ActorProducer);
        Assert.Equal(AssignedEsDailyBundleFailure.AssignedOwnershipMismatch, (await ReadAsync(api, foreign.Scope, token)).Failure);
        await AssignAsync(infrastructure.ConfigurationDb, graph, 1, reference: graph.Root.Reference with { PayloadSha256 = new('f', 64) });
        Assert.Equal(AssignedEsDailyBundleFailure.ExactPublicationMissing, (await ReadAsync(api, graph.Scope, token)).Failure);
        var malformed = NewGraph(); var portfolio = ((EsDailyPortfolioParameterValue)malformed.Root.Parameters!).Value;
        malformed = malformed with { Root = Published(ParameterSetValue.From(portfolio with { Strategies = portfolio.Strategies.Append(portfolio.Strategies[0]).ToArray() })) };
        await SeedAsync(infrastructure.ConfigurationDb, malformed); await AssignAsync(infrastructure.ConfigurationDb, malformed, 1);
        Assert.Equal(AssignedEsDailyBundleFailure.ParameterOwnerUnavailable, (await ReadAsync(api, malformed.Scope, token)).Failure);
    }

    [Fact]
    public async Task Real_NATS_query_returns_retired_root_for_validation_and_disabled_root_without_children()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)); var token = timeout.Token;
        var graph = NewGraph(); await SeedAsync(infrastructure.ConfigurationDb, graph); await AssignAsync(infrastructure.ConfigurationDb, graph, 1);
        var retired = graph.Root with { Status = ParameterVersionStatus.Retired, RetiredAtUtc = At, CatalogRevision = 3 };
        await infrastructure.ConfigurationDb.ProjectParameterSetAsync(new ParameterSetVersionRetiredEvent { EntityId = new(retired.Reference.SetId), CommandId = Guid.NewGuid(),
            Revision = 3, RequestHash = new('c', 64), Version = retired });
        var api = new ParameterSetsApi(infrastructure.ActorProducer);
        var current = await ReadAsync(api, graph.Scope, token);
        Assert.Equal(AssignedEsDailyBundleFailure.None, current.Failure); Assert.Equal(ParameterVersionStatus.Retired, current.Root!.Status); Assert.Equal(5, current.Children.Length);
        Assert.Throws<InvalidOperationException>(() => EsDailyPublishedBundle.Validate(current.Root, current.Children, new(2026, 11, 4), At));
        var disabled = NewGraph(); var value = ParameterSetValue.From(((EsDailyPortfolioParameterValue)disabled.Root.Parameters!).Value with { Enabled = false });
        disabled = disabled with { Root = Published(value) }; await SeedAsync(infrastructure.ConfigurationDb, disabled); await AssignAsync(infrastructure.ConfigurationDb, disabled, 1);
        current = await ReadAsync(api, disabled.Scope, token);
        Assert.NotNull(current.Root); Assert.Empty(current.Children); Assert.True(current.Assignment!.Enabled);
        var invalid = await api.AssignedEsDailyBundleAsync(graph.Scope with { ScopeSha256 = new('f', 64) }, token);
        Assert.False(invalid.Success);
    }

    [Fact]
    public async Task Real_Postgres_batch_matches_single_reads_and_preserves_reverse_duplicate_and_missing_order()
    {
        await using var database = await DatabaseAsync(); var graph = NewGraph(); await SeedAsync(database.Store, graph); await AssignAsync(database.Store, graph, 1);
        var head = await database.Store.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(graph.Scope)), graph.Scope);
        Assert.Equal(MessagePackSerializer.Serialize(graph.Root), MessagePackSerializer.Serialize(head.Root));
        var references = new[] { graph.Children[4].Reference, graph.Children[0].Reference, graph.Children[4].Reference };
        var values = await database.Store.GetExactParameterVersionsAsync(references);
        Assert.Equal(3, values.Length);
        for (var i = 0; i < values.Length; i++)
            Assert.Equal(MessagePackSerializer.Serialize(await database.Store.GetParameterSetVersionAsync(references[i].SetId, references[i].Version)), MessagePackSerializer.Serialize(values[i]));
        var missing = graph.Children[1].Reference with { SetId = Guid.NewGuid() };
        var partial = await database.Store.GetExactParameterVersionsAsync([references[0], missing, references[1]]);
        Assert.NotNull(partial[0]); Assert.Null(partial[1]); Assert.Null(partial[2]); // Existing ordered first-missing precedence.
        Assert.Empty(await database.Store.GetExactParameterVersionsAsync([]));
        // Storage consumes caller-validated batches. The real owning-query test
        // above exercises the six-reference guard, without unsupported direct calls.
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task Every_child_retirement_is_fresh_and_remains_visible_to_existing_bundle_validator(int index)
    {
        await using var database = await DatabaseAsync(); var graph = NewGraph(); await SeedAsync(database.Store, graph);
        var refs = graph.Children.Select(value => value.Reference).ToArray();
        Assert.All(await database.Store.GetExactParameterVersionsAsync(refs), value => Assert.Equal(ParameterVersionStatus.Published, value!.Status));
        var retired = graph.Children[index] with { Status = ParameterVersionStatus.Retired, RetiredAtUtc = At, CatalogRevision = 3 };
        await database.Store.ProjectParameterSetAsync(new ParameterSetVersionRetiredEvent { EntityId = new(retired.Reference.SetId), CommandId = Guid.NewGuid(),
            Revision = 3, RequestHash = new('c', 64), Version = retired });
        var current = await database.Store.GetExactParameterVersionsAsync(refs);
        Assert.Equal(MessagePackSerializer.Serialize(retired), MessagePackSerializer.Serialize(current[index]));
        Assert.Throws<InvalidOperationException>(() => EsDailyPublishedBundle.Validate(graph.Root, current.Select(value => value!).ToArray(), new(2026, 11, 4), At));
    }

    [Theory]
    [InlineData("root-metadata-hash")]
    [InlineData("root-typed-hash")]
    [InlineData("child-metadata-hash")]
    [InlineData("child-typed-hash")]
    [InlineData("missing-child-metadata")]
    [InlineData("missing-child-typed")]
    public async Task Corrupt_or_missing_authoritative_projection_never_becomes_an_exact_cached_version(string fault)
    {
        await using var database = await DatabaseAsync(); var graph = NewGraph(); await SeedAsync(database.Store, graph); await AssignAsync(database.Store, graph, 1);
        var refs = graph.Children.Select(value => value.Reference).ToArray();
        Assert.All(await database.Store.GetExactParameterVersionsAsync(refs), value => Assert.NotNull(value));
        var root = fault.StartsWith("root-", StringComparison.Ordinal); var id = root ? graph.Root.Reference.SetId : graph.Children[0].Reference.SetId;
        using var connection = Connection(database.Connection); await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        if (fault.StartsWith("missing-", StringComparison.Ordinal))
        {
            await using var disable = new NpgsqlCommand("SET LOCAL session_replication_role=replica", connection, transaction);
            await disable.ExecuteNonQueryAsync(); // Only this disposable fixture; retains index to expose missing authority.
        }
        await using (var change = new NpgsqlCommand(fault switch
        {
            "missing-child-metadata" => "DELETE FROM reference_configuration.parameter_projection_record WHERE owner_id=$1 AND kind='parameter_catalog_version'",
            "missing-child-typed" => "DELETE FROM reference_configuration.parameter_value_version WHERE set_id=$1 AND version=1",
            _ when fault.Contains("metadata", StringComparison.Ordinal) => "UPDATE reference_configuration.parameter_projection_record SET content_sha256=repeat('0',64) WHERE owner_id=$1 AND kind='parameter_catalog_version'",
            _ => "UPDATE reference_configuration.parameter_value_version SET content_sha256=repeat('0',64) WHERE set_id=$1 AND version=1"
        }, connection, transaction))
        {
            change.Parameters.AddWithValue(id); Assert.True(await change.ExecuteNonQueryAsync() > 0);
        }
        await transaction.CommitAsync();
        if (root)
        {
            var failed = await database.Store.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(graph.Scope)), graph.Scope);
            Assert.True(failed.RootUnavailable); Assert.NotNull(failed.Assignment); Assert.Null(failed.Root);
        }
        else await Assert.ThrowsAnyAsync<Exception>(() => database.Store.GetExactParameterVersionsAsync(refs));
    }

    [Fact]
    public async Task Identical_ids_in_two_owned_database_scopes_do_not_share_renamed_metadata_or_assignment_state()
    {
        await using var first = await DatabaseAsync(); await using var second = await DatabaseAsync();
        var graph = NewGraph(); await SeedAsync(first.Store, graph); await SeedAsync(second.Store, graph); await AssignAsync(first.Store, graph, 1);
        var renamed = graph.Children[0] with { Name = "Only second target", CatalogRevision = 3 };
        await second.Store.ProjectParameterSetAsync(new ParameterSetRenamedEvent { CommandId = Guid.NewGuid(), EntityId = new(renamed.Reference.SetId),
            Revision = 3, RequestHash = new('c', 64), Version = renamed });
        var reference = graph.Children[0].Reference;
        Assert.Equal(graph.Children[0].Name, (await first.Store.GetExactParameterVersionsAsync([reference]))[0]!.Name);
        Assert.Equal(renamed.Name, (await second.Store.GetExactParameterVersionsAsync([reference]))[0]!.Name);
        Assert.Null((await second.Store.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(graph.Scope)), graph.Scope)).Assignment);
        Assert.NotNull((await first.Store.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(graph.Scope)), graph.Scope)).Assignment);
    }

    Task<ExactParameterSetVersionIntegrationTests.Database> DatabaseAsync()
        => ExactParameterSetVersionIntegrationTests.Database.CreateAsync(infrastructure.PostgresConnectionString, "ifm_backtest_bundle_");
    static NpgsqlConnection Connection(string settings) => new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(settings);
    static async Task<AssignedEsDailyPublicationBundle> ReadAsync(ParameterSetsApi api, ParameterAssignmentScope scope, CancellationToken token)
    {
        var response = await api.AssignedEsDailyBundleAsync(scope, token); Assert.True(response.Success, response.ErrorMessage);
        return Assert.IsType<AssignedEsDailyPublicationBundle>(response.Value);
    }
    static async Task AssignAsync(IConfigurationDbContext store, Graph graph, long revision, bool enabled = true, ParameterVersionRef? reference = null)
    {
        var id = EsDailyParameterScopeModel.AssignmentId(graph.Scope);
        await store.ProjectParameterAssignmentAsync(new ParameterAssignmentChangedEvent { EntityId = new(id), CommandId = Guid.NewGuid(), Revision = revision,
            RequestHash = new('a', 64), Assignment = new(id, graph.Scope, revision, reference ?? graph.Root.Reference, enabled, ParameterApplicationPolicy.NextStartup, At.AddDays(-1), "Isolated query fixture") });
    }
    static async Task SeedAsync(IConfigurationDbContext store, Graph graph)
    {
        foreach (var published in graph.Children.Append(graph.Root))
        {
            await store.ProjectParameterSetAsync(new ParameterSetCreatedEvent { EntityId = new(published.Reference.SetId), CommandId = Guid.NewGuid(), Revision = 1,
                RequestHash = new('a', 64), Version = published with { Status = ParameterVersionStatus.Draft, PublishedAtUtc = null, CatalogRevision = 1 } });
            await store.ProjectParameterSetAsync(new ParameterSetVersionPublishedEvent { EntityId = new(published.Reference.SetId), CommandId = Guid.NewGuid(), Revision = 2,
                RequestHash = new('b', 64), Version = published });
        }
    }
    static ParameterSetVersion Published(ParameterSetValue value) => new(new(value.SetId, value.Version, value.ComponentCode, ParameterValueCodec.Hash(value)),
        "Bundle query fixture", "Not strategy publication acceptance", value.SchemaVersion, ParameterVersionStatus.Published, "", At.AddDays(-2), "fixture", At.AddDays(-1), CatalogRevision: 2) { Parameters = value };
    static Graph NewGraph(string? account = null)
    {
        account ??= "Bundle-" + Guid.NewGuid().ToString("N");
        var strategies = Enum.GetValues<EsDailyStrategyKind>().Select(kind => Published(ParameterSetValue.From(new EsDailyStrategyParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1, Kind = kind,
            EntryWindows = kind switch { EsDailyStrategyKind.MorningBull => [new(570, 660)], EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)], _ => [new(810, 900), new(900, 945)] } }))).ToArray();
        var filter = Published(ParameterSetValue.From(new EsDailyFailureFilterParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1 }));
        var guard = Published(ParameterSetValue.From(new EsDailyMorningGuardParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1, ForecastMonth = new(2026, 11, 1), HistoryStart = new(2026, 5, 1),
            HistoryEndExclusive = new(2026, 11, 1), HistoryFenceHash = new('a', 64), CalculationEventId = Guid.NewGuid(), HistoryWaves = 20, Signal15Samples = 19,
            MaximumEvidenceNs = 1793404800000000000, AtrQ40 = .6, EfficiencyQ40 = .1, VwapQ80 = .5, RthReturnQ80 = 1, DownsideQ60 = .15 }));
        var root = Published(ParameterSetValue.From(new EsDailyPortfolioParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1, Enabled = true, AccountAlias = account, FundId = 101, PortfolioId = 7,
            Strategies = strategies.Select(value => value.Reference).ToArray(), Filter = filter.Reference, Guard = guard.Reference }));
        return new(EsDailyParameterScopeModel.Create(account, 101, 7), root, strategies.Concat([filter, guard]).ToArray());
    }
}
