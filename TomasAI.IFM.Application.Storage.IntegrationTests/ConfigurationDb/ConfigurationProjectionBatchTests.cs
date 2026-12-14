using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.IntegrationTesting;
using Xunit;
using Xunit.Abstractions;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.ConfigurationDb;

public sealed class ConfigurationBatchFixture : IAsyncLifetime
{
    readonly IsolatedIntegrationInfrastructure infrastructure = new("configuration-batch-v9", includeCql: false);
    public ConfigurationDbContext Store { get; private set; } = null!;
    public string Connection => infrastructure.PostgresConnectionString;
    public async Task InitializeAsync()
    {
        await infrastructure.StartAsync();
        var settings = new DbConnectionSettings().Add(ConfigurationDbContext.ConfigurationDbConnection, Connection, "System.Data.Postgres");
        await new ConfigurationSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
        Store = new(settings, Substitute.For<IDbContextFactory>(), NullLogger<DbProvider>.Instance);
    }
    public Task DisposeAsync() => infrastructure.DisposeAsync().AsTask();
}

/// <summary>Private-PG byte parity, fresh lifecycle and protocol lifetime proof; never uses public run stores.</summary>
public sealed class ConfigurationProjectionBatchTests(ConfigurationBatchFixture fixture, ITestOutputHelper output)
    : IClassFixture<ConfigurationBatchFixture>
{
    static readonly DateTime At = new(2026, 11, 4, 14, 0, 0, DateTimeKind.Utc);
    async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(fixture.Connection);
        await connection.OpenAsync(); return connection;
    }
    async Task<ParameterSetVersion?[]> ReadAsync(ParameterVersionRef[] references, bool batch)
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        return await fixture.Store.ReadExactParameterVersionsCoreAsync(new ConfigurationDbSession(connection, transaction, batch), references, default);
    }
    static byte[] Bytes<T>(T value) => MessagePackSerializer.Serialize(value);

    [Fact]
    public async Task Ordered_result_sets_empty_sets_and_bound_values_match_the_original_commands()
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var session = new ConfigurationDbSession(connection, transaction, true);
        var queries = new[] {
            new ConfigurationBatchQuery<long>("SELECT $1::bigint;", [123L], reader => reader.GetInt64(0)),
            new ConfigurationBatchQuery<long>("SELECT 0::bigint WHERE FALSE;", [], reader => reader.GetInt64(0)),
            new ConfigurationBatchQuery<long>("SELECT unnest($1::bigint[]) ORDER BY 1;", [new long[] {9,3}], reader => reader.GetInt64(0)) };
        var actual = await session.QueryBatchAsync(queries, default);
        Assert.Equal(3, actual.Count); Assert.Equal(new long[] { 123 }, actual[0]); Assert.Empty(actual[1]); Assert.Equal(new long[] { 3, 9 }, actual[2]);
        for (var index = 0; index < queries.Length; index++)
            Assert.Equal(await session.QueryAsync(queries[index].Sql, queries[index].Parameters, queries[index].Map, default), actual[index]);
        Assert.Equal(1, await session.ScalarAsync("SELECT 1;", [], default));
        await transaction.RollbackAsync(); Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task Every_typed_family_has_identical_values_and_original_single_query_fallback()
    {
        foreach (var variant in typeof(ParameterSetValue).GetCustomAttributes(typeof(UnionAttribute), false).Cast<UnionAttribute>())
        {
            var definition = Activator.CreateInstance(variant.SubType.GetProperty("Value")!.PropertyType)!;
            var component = ((ParameterSetValue)Activator.CreateInstance(variant.SubType, definition)!).ComponentCode;
            var value = ParameterComponentModelRegistry.Get(component).CreateTypedDraft(Guid.NewGuid()).WithIdentity(Guid.NewGuid(), 1);
            await using var connection = await OpenAsync();
            await using (var write = await connection.BeginTransactionAsync())
            {
                var writer = new ConfigurationDbSession(connection, write);
                Assert.False(writer.BatchTypedReads);
                await fixture.Store.InsertTypedParameterValueAsync(writer, value);
                await write.CommitAsync();
            }
            await using var read = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            var old = await fixture.Store.GetTypedParameterValueAsync(new ConfigurationDbSession(connection, read), value.SetId, 1);
            var actual = await fixture.Store.GetTypedParameterValueAsync(new ConfigurationDbSession(connection, read, true), value.SetId, 1);
            Assert.Equal(ParameterValueCodec.Encode(value), ParameterValueCodec.Encode(old!));
            Assert.Equal(ParameterValueCodec.Encode(old!), ParameterValueCodec.Encode(actual!));
        }
    }

    [Fact]
    public async Task Five_exact_children_and_duplicates_restore_all_metadata_and_values_in_request_order()
    {
        var graph = await SeedAsync(); var references = graph.Select(row => row.Reference).ToArray();
        var requested = new[] { references[4], references[0], references[2], references[0], references[1] };
        Assert.Equal(Bytes(await ReadAsync(requested, false)), Bytes(await ReadAsync(requested, true)));
        Assert.Equal(requested, (await ReadAsync(requested, true)).Select(value => value!.Reference));
    }

    [Fact]
    public async Task Missing_earlier_reference_wins_over_corrupt_later_projection()
    {
        var graph = await SeedAsync(); var bad = graph[1].Reference;
        await CorruptAsync("UPDATE reference_configuration.parameter_value_version SET content_sha256=$1 WHERE set_id=$2 AND version=$3;", new string('0',64), bad.SetId, bad.Version);
        var missing = bad with { SetId = Guid.NewGuid() };
        var requested = new[] { graph[0].Reference, missing, bad };
        var old = await ReadAsync(requested, false); var actual = await ReadAsync(requested, true);
        Assert.Equal(Bytes(old), Bytes(actual)); Assert.NotNull(actual[0]); Assert.Null(actual[1]); Assert.Null(actual[2]);
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("metadata")]
    [InlineData("codec")]
    [InlineData("payload")]
    public async Task Corrupt_or_missing_requested_projection_retains_original_disposition(string kind)
    {
        var value = (await SeedAsync())[0]; var reference = value.Reference;
        if (kind == "hash") await CorruptAsync("UPDATE reference_configuration.parameter_value_version SET content_sha256=$1 WHERE set_id=$2 AND version=$3;", new string('0',64), reference.SetId, reference.Version);
        if (kind == "metadata")
        {
            var root=ParameterProjectionMapping.Roots[typeof(ParameterVersionMetadata)];
            foreach(var table in ParameterValueMapping.Descendants(root).Reverse())
                await CorruptAsync(table.DeleteParameterProjectionRows(), reference.SetId, (long)reference.Version);
            await CorruptAsync("DELETE FROM reference_configuration.parameter_projection_record WHERE kind=$1 AND owner_id=$2 AND owner_version=$3;", root.Name, reference.SetId, (long)reference.Version);
            var original=await ReadAsync([reference],false);
            var batched=await ReadAsync([reference],true);
            Assert.Null(Assert.Single(original));
            Assert.Equal(Bytes(original),Bytes(batched));
            return;
        }
        if (kind == "codec") await CorruptAsync("UPDATE reference_configuration.parameter_value_version SET codec=$1 WHERE set_id=$2 AND version=$3;", "unsupported", reference.SetId, reference.Version);
        if (kind == "payload")
        {
            foreach(var table in ParameterValueMapping.TablesFor(value.Reference.ComponentCode).Reverse())
                await CorruptAsync(table.DeleteParameterProjectionRows(), reference.SetId, (long)reference.Version);
        }
        var old = await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync([reference], false));
        var actual = await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync([reference], true));
        Assert.Equal(old.GetType(), actual.GetType()); Assert.Equal(old.Message, actual.Message);
    }

    [Fact]
    public async Task Borrowed_repeatable_read_visibility_and_rollback_are_unchanged()
    {
        var value = ParameterComponentModelRegistry.Get(ParameterSchemaRegistry.EsDailyFailureFilterComponent).CreateTypedDraft(Guid.NewGuid()).WithIdentity(Guid.NewGuid(),1);
        await using var connection = await OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead))
        {
            var session = new ConfigurationDbSession(connection, transaction, true);
            await fixture.Store.InsertTypedParameterValueAsync(session, value);
            Assert.Equal(ParameterValueCodec.Encode(value), ParameterValueCodec.Encode((await fixture.Store.GetTypedParameterValueAsync(session,value.SetId,1))!));
            await using(var otherConnection=await OpenAsync())
            await using(var otherTransaction=await otherConnection.BeginTransactionAsync(IsolationLevel.RepeatableRead))
                Assert.Null(await fixture.Store.GetTypedParameterValueAsync(new ConfigurationDbSession(otherConnection,otherTransaction,true), value.SetId,1));
            await transaction.RollbackAsync();
        }
        await using var after = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        Assert.Null(await fixture.Store.GetTypedParameterValueAsync(new ConfigurationDbSession(connection,after,true),value.SetId,1));

    }

    [Fact]
    public async Task Mapper_error_is_not_replaced_by_a_later_prefetched_SQL_error()
    {
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var sentinel = new InvalidOperationException("original mapper failure");
        var batch = new[] { new ConfigurationBatchQuery<int>("SELECT 1;", [], _ => throw sentinel),
            new ConfigurationBatchQuery<int>("SELECT 1/0;", [], row => row.GetInt32(0)) };
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => new ConfigurationDbSession(connection,tx,true).QueryBatchAsync(batch,default));
        Assert.Same(sentinel,failure); await tx.RollbackAsync(); Assert.Equal(ConnectionState.Open,connection.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Statement_timeout_applies_to_each_original_SELECT_not_the_whole_batch(bool batch)
    {
        await using var connection=await OpenAsync(); await using var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var session=new ConfigurationDbSession(connection,tx,true); var timeout=new PostgresQueryTimeout(TimeSpan.FromMilliseconds(150));
        var queries=new[] {new ConfigurationBatchQuery<int>("SELECT 1 FROM pg_sleep(0.09);",[],row=>row.GetInt32(0)),
            new ConfigurationBatchQuery<int>("SELECT 2 FROM pg_sleep(0.09);",[],row=>row.GetInt32(0))};
        if(batch) Assert.Equal(2,(await session.QueryBatchAsync(queries,default,timeout)).Count);
        else foreach(var q in queries)Assert.Single(await session.QueryAsync(q.Sql,q.Parameters,q.Map,default,timeout));
        Assert.Equal("2min",await session.ScalarAsync("SELECT current_setting('statement_timeout');",[],default));
    }

    [Fact]
    public async Task Server_timeout_and_caller_cancellation_do_not_return_partial_success_or_close_borrowed_connection()
    {
        var queries=new[] {new ConfigurationBatchQuery<int>("SELECT 1;",[],row=>row.GetInt32(0)),
            new ConfigurationBatchQuery<int>("SELECT 2 FROM pg_sleep(3);",[],row=>row.GetInt32(0))};
        await using var connection=await OpenAsync();
        await using(var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead))
        {
            var error=await Assert.ThrowsAsync<PostgresException>(()=>new ConfigurationDbSession(connection,tx,true)
                .QueryBatchAsync(queries,default,new(TimeSpan.FromMilliseconds(80))));
            Assert.Equal(PostgresErrorCodes.QueryCanceled,error.SqlState);await tx.RollbackAsync();
        }
        await using(var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead))
        {
            using var stop=new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new ConfigurationDbSession(connection,tx,true).QueryBatchAsync(queries,stop.Token));
            await tx.RollbackAsync();
        }
        Assert.Equal(ConnectionState.Open,connection.State);
    }

    [Fact]
    public async Task Cancelled_and_empty_batches_do_not_call_a_mapper()
    {
        await using var connection=await OpenAsync();await using var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var session=new ConfigurationDbSession(connection,tx,true);Assert.Empty(await session.QueryBatchAsync<int>([],default));
        using var stop=new CancellationTokenSource();stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>session.QueryBatchAsync([new ConfigurationBatchQuery<int>("SELECT 1;",[],_=>throw new InvalidOperationException())],stop.Token));
    }

    [Fact]
    public async Task Alternating_exact_bundle_hydration_probe_records_client_operations_and_identical_bytes()
    {
        var graph=await SeedAsync();var references=graph.Select(value=>value.Reference).ToArray();
        Assert.Equal(Bytes(await ReadAsync(references,false)),Bytes(await ReadAsync(references,true)));
        var observations=new List<object>();
        for(var i=0;i<8;i++)foreach(var mode in i%2==0?new[]{false,true}:new[]{true,false})
        {
            var activities=0;
            using var listener=new ActivityListener {ShouldListenTo=source=>source.Name=="Npgsql",
                Sample=(ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped=_=>Interlocked.Increment(ref activities)};
            ActivitySource.AddActivityListener(listener);
            var watch=Stopwatch.StartNew();var value=await ReadAsync(references,mode);watch.Stop();
            Assert.Equal(Bytes(graph),Bytes(value));
            observations.Add(new {Batched=mode,Milliseconds=watch.Elapsed.TotalMilliseconds,NpgsqlActivities=activities});
        }
        var metadataTables=ParameterValueMapping.Descendants(ParameterProjectionMapping.Roots[typeof(ParameterVersionMetadata)]).Count();
        var components=graph.GroupBy(row=>row.Reference.ComponentCode).ToDictionary(group=>group.Key,group=>ParameterValueMapping.TablesFor(group.Key).Count());
        output.WriteLine(JsonSerializer.Serialize(new {Scope="PrivatePostgresSameSelectComponent_NotPublicReplay",Observations=observations,
            MetadataTableSelects=metadataTables,ValueTableSelects=components,OldTableReaderAwaits=metadataTables+components.Values.Sum(),NewTableReaderAwaits=1,
            ClientActivitiesAreNotTcpPacketCounts=true,NoFullDayOrAggregatePerformanceClaim=true}));
    }

    [Fact]
    public async Task Legacy_ES_daily_schema_upgrades_in_place_without_changing_old_hashes_or_workflow_references()
    {
        await using var connection=await OpenAsync();
        var legacy=ParameterSetValue.From(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBull) with {
            ParameterSetId=Guid.NewGuid(),Version=1,Workflow=new(Guid.NewGuid(),1,new('a',64),
                new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment,Guid.NewGuid(),1)) });
        async Task Write(ParameterSetValue value)
        {
            await using var tx=await connection.BeginTransactionAsync();
            await fixture.Store.InsertTypedParameterValueAsync(new ConfigurationDbSession(connection,tx),value);
            await tx.CommitAsync();
        }
        async Task<ParameterSetValue?> Read(ParameterSetValue value)
        {
            await using var tx=await connection.BeginTransactionAsync();
            return await fixture.Store.GetTypedParameterValueAsync(new ConfigurationDbSession(connection,tx),value.SetId,1);
        }
        await Write(legacy);var original=ParameterValueCodec.Encode(legacy);
        // This fixture owns a unique PostgreSQL container; no Development table is touched.
        await using(var old=new NpgsqlCommand("ALTER TABLE reference_configuration.parameter_es_daily_strategy DROP COLUMN has_morning_bear;",connection))await old.ExecuteNonQueryAsync();
        var settings=new DbConnectionSettings().Add(ConfigurationDbContext.ConfigurationDbConnection,fixture.Connection,"System.Data.Postgres");
        var schema=new ConfigurationSchemaDb(settings,NullLogger<DbProvider>.Instance);
        await schema.CreateAllAsync();await schema.CreateAllAsync();
        var restored=Assert.IsType<EsDailyStrategyParameterValue>(await Read(legacy));
        Assert.Equal(original,ParameterValueCodec.Encode(restored));Assert.NotNull(restored.Value.Workflow);Assert.Null(restored.Value.MorningBear);
        var bear=ParameterSetValue.From(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBear) with {ParameterSetId=Guid.NewGuid(),Version=1});
        await Write(bear);Assert.Equal(ParameterValueCodec.Encode(bear),ParameterValueCodec.Encode((await Read(bear))!));
    }

    async Task<ParameterSetVersion[]> SeedAsync()
    {
        var values=EsDailyPolicyIds.LegacyKinds.Select(kind=>ParameterSetValue.From(new EsDailyStrategyParameterSet {
            ParameterSetId=Guid.NewGuid(),Version=1,Kind=kind,EntryWindows=[new(570,660)]})).Concat([
            ParameterSetValue.From(new EsDailyFailureFilterParameterSet {ParameterSetId=Guid.NewGuid(),Version=1}),
            ParameterSetValue.From(new EsDailyMorningGuardParameterSet {ParameterSetId=Guid.NewGuid(),Version=1})]).ToArray();
        var versions=values.Select(value=>new ParameterSetVersion(new(value.SetId,value.Version,value.ComponentCode,ParameterValueCodec.Hash(value)),
            "Batch fixture","Typed data parity only",value.SchemaVersion,ParameterVersionStatus.Published,"",At.AddDays(-2),"fixture",At.AddDays(-1),CatalogRevision:2){Parameters=value}).ToArray();
        foreach(var v in versions)
        {
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetCreatedEvent {EntityId=new(v.Reference.SetId),CommandId=Guid.NewGuid(),Revision=1,
                RequestHash=new('a',64),Version=v with{Status=ParameterVersionStatus.Draft,PublishedAtUtc=null,CatalogRevision=1}});
            await fixture.Store.ProjectParameterSetAsync(new ParameterSetVersionPublishedEvent {EntityId=new(v.Reference.SetId),CommandId=Guid.NewGuid(),Revision=2,
                RequestHash=new('b',64),Version=v});
        }
        return versions;
    }
    async Task CorruptAsync(string sql,params object[] values)
    {
        await using var connection=await OpenAsync();await using var command=new NpgsqlCommand(sql,connection);
        PostgresValueBinding.AddParameters(command,values);await command.ExecuteNonQueryAsync();
    }
}
