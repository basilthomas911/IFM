using Npgsql;
using TomasAI.IFM.Application.EventSourcing.Projections.MarketData;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.IntegrationTests.Conventions;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

/// <summary>Real PostgreSQL journal, fence, transaction and restart checks in an isolated fixture.</summary>
[Collection("Resident actor pilots")]
public sealed class FuturesItiResidentPersistenceTests(ResidentActorPilotFixture fixture)
{
    public static IEnumerable<object[]> ConventionRules => StorageConventionAudit.Rules.Select(rule => new object[] { rule });

    [Theory]
    [MemberData(nameof(ConventionRules))]
    public void Event_source_context_follows_conventions(string rule)
    {
        var context = StorageConventionAudit.Contexts.Single(context => context.Name == "EventSourceDb");
        var findings = StorageConventionAudit.Inspect(context, rule);
        Assert.True(findings.Count == 0, string.Join(Environment.NewLine, findings));
    }

    [Fact]
    public void Storage_has_no_resident_actor_worker_or_legacy_store()
    {
        var assembly = typeof(TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext).Assembly;
        Assert.DoesNotContain(assembly.GetTypes(), type => type.Name == "FuturesItiResidentStore");
        Assert.NotEqual(assembly, typeof(FuturesItiResidentCoordinator).Assembly);
        var source = File.ReadAllText(Path.Combine(DbContextConventionSource.RepositoryRoot,
            "TomasAI.IFM.Application.Storage", "EventSourceDb", "EventSourceActorDbContextExtensions.cs"));
        Assert.DoesNotContain("PeriodicTimer", source);
    }

    [Fact]
    public async Task Journal_replay_preserves_source_order_and_rejects_conflicting_duplicate_payloads()
    {
        var database = fixture.Database.Events;
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(database);
        var input = Input();
        var earlier = input with { CommandId = Guid.NewGuid(), Ordinal = 1, Payload = [1] };
        var ids = await owner.AppendInputsAsync([input, earlier]);
        Assert.Equal(ids, await owner.AppendInputsAsync([input, earlier]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.AppendInputsAsync([input with { Payload = [99] }]));
        Assert.True(owner.IsOwned); // Confirmed rollback leaves the connection usable.
        var pending = await Pending(owner, input.Stream);
        Assert.Equal(new[] { ids[1], ids[0] }, pending.Select(row => row.Id));
        Assert.Equal(input.Payload, (await owner.ReadOriginalSourceAsync(input.Stream, input.Epoch, input.Ordinal)).Single().Payload);
    }

    [Fact]
    public async Task Original_tail_pages_are_keyed_ordered_bounded_and_survive_writer_restart()
    {
        var database = fixture.Database.Events;
        var seed = Input();
        var originals = Enumerable.Range(1, 90).Select(i => seed with
            { CommandId = Guid.NewGuid(), Ordinal = i, Payload = BitConverter.GetBytes(i) }).ToArray();
        await using (var owner = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            await owner.AppendInputsAsync(originals.Reverse().ToArray());
            await owner.AppendInputsAsync([seed with { CommandId = Guid.NewGuid(), Epoch = Guid.NewGuid(), Ordinal = 11, Payload = [99] }]);
            var first = await owner.ExecuteAsync((tx, token) => database.ReadOriginalFuturesItiRangeAsync(tx, seed.Stream, seed.Epoch, 10, 90, 64, token));
            Assert.Equal(Enumerable.Range(11, 64), first.Select(row => BitConverter.ToInt32(row.Payload)));
        }
        await using var restarted = await FuturesItiResidentCoordinator.OpenAsync(database);
        var final = await restarted.ExecuteAsync((tx, token) => database.ReadOriginalFuturesItiRangeAsync(tx, seed.Stream, seed.Epoch, 74, 90, 64, token));
        Assert.Equal(Enumerable.Range(75, 16), final.Select(row => BitConverter.ToInt32(row.Payload)));
        Assert.Equal(originals[10].Payload, (await restarted.ReadOriginalSourceAsync(seed.Stream, seed.Epoch, 11)).Single().Payload);
    }

    [Fact]
    public async Task Exclusive_writer_fences_ordinary_transactions_and_releases_on_disposal()
    {
        var database = fixture.Database.Events;
        await using (var owner = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => FuturesItiResidentCoordinator.OpenAsync(database));
            await using var independent = await database.OpenResidentSessionAsync(FuturesItiResidentCoordinator.Fence + 1, default);
            Assert.False(await independent.ExecuteAsync((transaction, token) =>
                database.TryAcquireResidentTransactionFenceAsync(transaction, FuturesItiResidentCoordinator.Fence, token), default));
        }
        await using var successor = await FuturesItiResidentCoordinator.OpenAsync(database);
        Assert.True(successor.IsOwned);
    }

    [Fact]
    public async Task Checkpoint_rollback_retains_pending_input_and_restart_does_not_replay_committed_input()
    {
        var database = fixture.Database.Events;
        var input = Input();
        await using (var owner = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            var id = (await owner.AppendInputsAsync([input])).Single();
            await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync<bool>(async (transaction, token) =>
            {
                await database.CheckpointFuturesItiInputAsync(transaction, input.Stream, id, 1, token);
                throw new InvalidOperationException("Injected before commit");
            }));
            Assert.Single(await Pending(owner, input.Stream));
        }
        await using (var restarted = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            var pending = Assert.Single(await Pending(restarted, input.Stream));
            await restarted.ExecuteAsync(async (transaction, token) =>
            {
                await database.CheckpointFuturesItiInputAsync(transaction, input.Stream, pending.Id, 1, token);
                return true;
            });
        }
        await using var final = await FuturesItiResidentCoordinator.OpenAsync(database);
        Assert.Empty(await Pending(final, input.Stream));
        Assert.Contains(await final.ReadCheckpointInputsAsync(), row => row.Stream == input.Stream);
    }

    [Fact]
    public async Task Deferred_commit_failure_rolls_back_event_projection_and_checkpoint_then_recovers_atomically()
    {
        var database = fixture.Database.Events;
        var at = new DateTime(2026, 11, 6, 15, 0, 0, DateTimeKind.Utc);
        var contract = "ES" + new DateOnly(2026, 12, 1).AddDays(fixture.NextKey()).ToString("yyyyMMdd");
        var command = new GenerateFuturesItiSignalCommand(contract, DateOnly.FromDateTime(at), TimeFrameType.Daily, at, 5000, 20)
            { CommandId = Guid.NewGuid() };
        var state = new FuturesItiSignalCommandState();
        Assert.True(command.Execute(state).Success);
        var source = Assert.IsType<FuturesItiSignalGeneratedEvent>(Assert.Single(state.Events));
        var input = Input() with { Stream = command.StreamId, CommandId = command.CommandId };
        long id = 0;
        async Task<bool> Commit(EnlistedEventTransaction transaction, CancellationToken token)
        {
            await transaction.AppendAsync(new EnlistedEventAppend(command.StreamId, command.CommandId, source, 0), token);
            Assert.True(await AcceptedMarketSignalProjection.TryProjectAsync(transaction, source, token));
            await database.CheckpointFuturesItiInputAsync(transaction, input.Stream, id, 1, token);
            return true;
        }
        await using (var owner = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            id = (await owner.AppendInputsAsync([input])).Single();
            await ExecuteSql("""
                CREATE FUNCTION reject_resident_refactor_commit() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'injected deferred resident commit failure'; END $$;
                CREATE CONSTRAINT TRIGGER reject_resident_refactor_commit
                AFTER INSERT OR UPDATE ON futures_iti_input_checkpoint
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION reject_resident_refactor_commit();
                """);
            try
            {
                await Assert.ThrowsAsync<PostgresException>(() => owner.ExecuteAsync(Commit));
                Assert.False(owner.IsOwned);
                await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync(Commit));
                Assert.Equal(0, await fixture.Database.EventCountAsync(command.StreamId));
                Assert.Equal(0L, await ProjectionCount());
            }
            finally
            {
                await ExecuteSql("DROP TRIGGER reject_resident_refactor_commit ON futures_iti_input_checkpoint; DROP FUNCTION reject_resident_refactor_commit();");
            }
        }
        await using (var recovered = await FuturesItiResidentCoordinator.OpenAsync(database))
        {
            Assert.Single(await Pending(recovered, input.Stream));
            Assert.DoesNotContain(await recovered.ReadCheckpointInputsAsync(), row => row.Stream == input.Stream);
            await recovered.ExecuteAsync(Commit);
            Assert.Empty(await Pending(recovered, input.Stream));
        }
        await using var restarted = await FuturesItiResidentCoordinator.OpenAsync(database);
        Assert.Empty(await Pending(restarted, input.Stream));
        Assert.Equal(1, await fixture.Database.EventCountAsync(command.StreamId));
        Assert.Equal(1L, await ProjectionCount());

        async Task ExecuteSql(string sql)
        {
            await using var connection = await fixture.Database.OpenAsync();
            await using var query = new NpgsqlCommand(sql, connection);
            await query.ExecuteNonQueryAsync();
        }
        async Task<long> ProjectionCount()
        {
            await using var connection = await fixture.Database.OpenAsync();
            await using var query = new NpgsqlCommand("SELECT count(*) FROM market_data.futures_iti_signal WHERE contractid = $1", connection);
            query.Parameters.AddWithValue(contract);
            return (long)(await query.ExecuteScalarAsync())!;
        }
    }

    [Fact]
    public async Task Epoch_handoff_requires_sealed_predecessor_and_rejects_conflicting_successor()
    {
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events);
        var input = Input();
        var id = (await owner.AppendInputsAsync([input])).Single();
        var next = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.BridgeEpochAsync(input.Stream, input.Epoch, input.Ordinal, id, next, default));
        await owner.SealAsync(input.Stream, input.Epoch, input.Ordinal, id, 1, default);
        Assert.True(await owner.BridgeEpochAsync(input.Stream, input.Epoch, input.Ordinal, id, next, default));
        Assert.True(await owner.BridgeEpochAsync(input.Stream, input.Epoch, input.Ordinal, id, next, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.BridgeEpochAsync(input.Stream, input.Epoch, input.Ordinal, id, Guid.NewGuid(), default));
        Assert.Contains(await owner.ReadRetiredEpochsAsync(default), row => row.Stream == input.Stream && row.Epoch == input.Epoch);
    }

    [Fact]
    public async Task Cancellation_after_checkpoint_write_rolls_back_without_acknowledging_the_input()
    {
        var database = fixture.Database.Events;
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(database);
        var input = Input();
        var id = (await owner.AppendInputsAsync([input])).Single();
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner.ExecuteAsync(async (transaction, token) =>
        {
            await database.CheckpointFuturesItiInputAsync(transaction, input.Stream, id, 1, token);
            cancellation.Cancel();
            return true;
        }, cancellation.Token));
        Assert.True(owner.IsOwned);
        Assert.Single(await Pending(owner, input.Stream));
        Assert.DoesNotContain(await owner.ReadCheckpointInputsAsync(), row => row.Stream == input.Stream);
    }

    [Fact]
    public async Task Fresh_admission_invalidates_old_seal_but_duplicate_admission_preserves_it()
    {
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events);
        var input = Input();
        var id = (await owner.AppendInputsAsync([input])).Single();
        await owner.SealAsync(input.Stream, input.Epoch, input.Ordinal, id, 1, default);
        await owner.AppendInputsAsync([input]);
        Assert.True(await owner.BridgeEpochAsync(input.Stream, input.Epoch, input.Ordinal, id, Guid.NewGuid(), default));
        var second = Input();
        var secondId = (await owner.AppendInputsAsync([second])).Single();
        await owner.SealAsync(second.Stream, second.Epoch, second.Ordinal, secondId, 1, default);
        await owner.AppendInputsAsync([second with { CommandId = Guid.NewGuid(), Ordinal = second.Ordinal + 1 }]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.BridgeEpochAsync(second.Stream, second.Epoch, second.Ordinal, secondId, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Journal_root_cannot_be_replaced_by_an_unrelated_local_wal()
    {
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events);
        var root = Guid.NewGuid();
        Assert.True(await owner.BindJournalRootAsync(root));
        Assert.True(await owner.BindJournalRootAsync(root));
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.BindJournalRootAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Complete_receipt_queries_execute_without_sql_fragment_composition()
    {
        var settings = new TomasAI.IFM.Shared.Storage.DbConnectionSettings()
            .Add(EventSourceActorDbContext.EventSourceActorDbConnection, fixture.Database.TestConnectionString, "System.Data.Postgres");
        var business = new PostgresCommittedBusinessEventJournal(settings);
        var businessRows = await business.ReadPendingAsync([nameof(FuturesItiSignalGeneratedEvent)], default);
        Assert.True(businessRows.Count <= 32);
        var risk = new RiskHistoryJournal(fixture.Database.Transactions);
        Assert.Empty(await risk.PageAsync(0));
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events);
        var namedRows = await owner.ExecuteAsync((transaction, token) => risk.ReadPendingPageAsync(transaction,
            nameof(FuturesItiSignalGeneratedEvent), "resident-refactor-query-check", token));
        Assert.True(namedRows.Count <= 32);
    }

    [Fact]
    public async Task Lost_database_connection_stops_admission_and_successor_recovers_the_original_input()
    {
        var input = Input();
        await using (var owner = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events))
        {
            await owner.AppendInputsAsync([input]);
            await using var connection = await fixture.Database.OpenAsync();
            await using var terminate = new NpgsqlCommand("SELECT pg_terminate_backend($1)", connection);
            terminate.Parameters.AddWithValue(owner.BackendProcessId);
            Assert.True((bool)(await terminate.ExecuteScalarAsync())!);
            await Assert.ThrowsAnyAsync<Exception>(() => owner.AppendInputsAsync([input with { CommandId = Guid.NewGuid(), Ordinal = 3 }]));
            Assert.False(owner.IsOwned);
            await Assert.ThrowsAsync<InvalidOperationException>(() => owner.AppendInputsAsync([input]));
        }
        await using var successor = await FuturesItiResidentCoordinator.OpenAsync(fixture.Database.Events);
        var recovered = Assert.Single(await Pending(successor, input.Stream));
        Assert.Equal(input.Payload, recovered.Payload);
    }

    static FuturesItiJournalInput Input() => new(Guid.NewGuid(), "resident-refactor/" + Guid.NewGuid(), "GLBX.MDP3",
        1, 100, Guid.NewGuid(), 2, 1234, [2]);

    static async Task<List<FuturesItiStoredInput>> Pending(FuturesItiResidentCoordinator owner, string stream)
    {
        var result = new List<FuturesItiStoredInput>();
        await foreach (var input in owner.ReadPendingAsync()) if (input.Stream == stream) result.Add(input);
        return result;
    }
}
