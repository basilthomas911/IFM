using System.Diagnostics;
using System.Text.Json;
using MessagePack;
using Npgsql;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesRsiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

/// <summary>Fresh real-PostgreSQL parity for the named session-head read; never uses Application run stores.</summary>
public sealed class NamedCreationCheckpointReadTests(EventSourceActorSnapshotRangeFixture fixture, ITestOutputHelper output)
    : IClassFixture<EventSourceActorSnapshotRangeFixture>
{
    [Fact]
    public async Task Creation_latest_checkpoint_and_tail_match_original_bytes_and_ids()
    {
        var (name, _) = await Seed(Started(), Started(), Started(), Stopped(), Stopped());
        var old = await Read(name, false); var fresh = await Read(name, true);
        EqualRows(old, fresh);
        Assert.All(fresh, row => Assert.NotNull(row.Origin));
        Assert.Equal(new long[] { 1, 3, 4, 5 }, fresh.Select(row => row.StreamVersion));
    }

    [Fact]
    public async Task Registered_alias_added_after_first_read_is_discovered_without_a_cache()
    {
        var (name, stream) = await Seed(Started(), Stopped());
        Assert.Equal(new long[] { 1, 2 }, (await Read(name, true)).Select(row => row.StreamVersion));
        var later = Started();
        await fixture.ActorEventDb.SaveEventsAsync(name, later.CommandId, new DomainEventCollection([later]), 2, CancellationToken.None);
        var alias = $"named-checkpoint.{Guid.NewGuid():N}/v1";
        EventTypeRegistry.Default.RegisterHistoricalIdentity(typeof(FuturesRsiSignalStartedEvent), alias);
        await ReplaceIdentity(stream, 3, alias);
        var fresh = await Read(name, true);
        EqualRows(await Read(name, false), fresh);
        Assert.Equal(new long[] { 1, 3 }, fresh.Select(row => row.StreamVersion));
        Assert.Equal(later.Id, fresh[^1].ToDomainEvent().Id);
    }

    [Fact]
    public async Task Nonenumerated_case_compatible_CLR_alias_retains_registry_fallback_semantics()
    {
        var (name, stream) = await Seed(Started(), Stopped(), Started(), Stopped());
        var type = typeof(FuturesRsiSignalStartedEvent);
        var alias = type.AssemblyQualifiedName!.Replace(type.Name, type.Name.ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Equal(type, EventTypeRegistry.Default.Resolve(alias));
        Assert.DoesNotContain(alias, EventTypeRegistry.Default.GetReadIdentities(type));
        await ReplaceIdentity(stream, 3, alias);
        var fresh = await Read(name, true);
        EqualRows(await Read(name, false), fresh);
        Assert.Equal(new long[] { 1, 3, 4 }, fresh.Select(row => row.StreamVersion));
    }

    [Fact]
    public async Task Foreign_type_with_same_short_name_cannot_be_selected_as_checkpoint()
    {
        var (name, stream) = await Seed(Started(), Started(), Stopped(), Stopped());
        await ReplaceIdentity(stream, 3, typeof(FuturesRsiSignalStoppedEvent).AssemblyQualifiedName!);
        var fresh = await Read(name, true);
        EqualRows(await Read(name, false), fresh);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, fresh.Select(row => row.StreamVersion));
        Assert.IsType<FuturesRsiSignalStoppedEvent>(fresh[2].ToDomainEvent());
    }

    [Fact]
    public async Task Frozen_legacy_write_name_different_from_current_type_retains_latest_checkpoint()
    {
        const string legacy = "Original.Contracts.Observation, Removed.Original.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";
        EventWriteIdentityRegistry.Default.RegisterLegacyIdentity(typeof(EventSourceActorSnapshotRangeTests.FrozenWriteEvent), "OriginalObservation", legacy);
        var facts = Enumerable.Range(1, 3).Select(value => (IEvent)new EventSourceActorSnapshotRangeTests.FrozenWriteEvent
            { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), Value = value }).ToArray();
        var (name, stream) = await Seed(facts);
        var old = new List<EventStreamReadModel>(); var fresh = new List<EventStreamReadModel>();
        await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, EventSourceActorSnapshotRangeTests.FrozenWriteEvent>(stream, rows => old.AddRange(rows));
        await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, EventSourceActorSnapshotRangeTests.FrozenWriteEvent>(name, rows => fresh.AddRange(rows));
        EqualRows(old, fresh);
        Assert.Equal(new long[] { 1, 3 }, fresh.Select(row => row.StreamVersion));
        Assert.All(fresh, row => Assert.Equal(legacy, row.EventTypeName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_and_empty_streams_are_empty_without_creating_metadata(bool createEmpty)
    {
        var name = $"NamedRead.Empty.{Guid.NewGuid():N}";
        if (createEmpty) _ = await fixture.ActorEventDb.GetEventStreamIdAsync(name, CancellationToken.None);
        var before = await MetadataCounts();
        Assert.Empty(await Read(name, true));
        Assert.Equal(before, await MetadataCounts());
        if (!createEmpty) Assert.Null(await fixture.ActorEventDb.GetEventStreamIdFromDbAsync(name));
        var created = Started();
        await fixture.ActorEventDb.SaveEventsAsync(name, created.CommandId, new DomainEventCollection([created]), 0, CancellationToken.None);
        var fresh = Assert.Single(await Read(name, true));
        Assert.Equal(1, fresh.StreamVersion);
        Assert.Equal(created.Id, fresh.ToDomainEvent().Id);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Missing_creation_or_tail_gap_fails_even_when_reducer_does_not_enumerate(int removed)
    {
        var (name, stream) = await Seed(Started(), Started(), Started(), Stopped(), Stopped());
        await Execute("DELETE FROM event_log WHERE eventstreamid=$1 AND streamversion=$2", stream, (long)removed);
        foreach (var named in new[] { false, true })
        {
            var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                if (named)
                    await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(name, _ => { });
                else
                    await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(stream, _ => { });
            });
            Assert.Contains("Creation snapshot", error.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Append_during_reduction_cannot_cross_statement_head_and_next_read_is_fresh()
    {
        var (name, _) = await Seed(Started(), Started(), Stopped());
        var rows = new List<EventStreamReadModel>();
        await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(name, source =>
        {
            using var reader = source.GetEnumerator();
            Assert.True(reader.MoveNext()); rows.Add(reader.Current);
            var next = Stopped();
            Task.Run(async () => await fixture.ActorEventDb.SaveEventsAsync(name, next.CommandId,
                new DomainEventCollection([next]), 3, CancellationToken.None)).GetAwaiter().GetResult();
            while (reader.MoveNext()) rows.Add(reader.Current);
        });
        Assert.Equal(new long[] { 1, 2, 3 }, rows.Select(row => row.StreamVersion));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, (await Read(name, true)).Select(row => row.StreamVersion));
    }

    [Fact]
    public async Task Cancellation_before_read_or_during_reduction_is_preserved()
    {
        var (name, _) = await Seed(Started(), Started(), Stopped());
        using var before = new CancellationTokenSource(); before.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(name,
                _ => throw new InvalidOperationException("Cancelled read must not reduce"), before.Token));
        using var during = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(name, rows =>
            {
                using var reader = rows.GetEnumerator(); Assert.True(reader.MoveNext()); during.Cancel();
                while (reader.MoveNext()) { }
            }, during.Token));
    }

    [Fact]
    public async Task Actual_EsDaily_source_store_restores_identical_definition_bytes()
    {
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 4), "ES20261218", "RawWithInitialBarCalibration.v1");
        var command = new ActivateEsDailySessionCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id,
            Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, id.Format()),
            Activation = new()
            {
                SourceEpoch = Guid.NewGuid(), Portfolio = new(Guid.NewGuid(), 1, "strategy-workflow.es-daily-portfolio", new('a', 64)),
                Guard = new() { ForecastMonth = new(2026, 11, 1), CalculationEventId = Guid.NewGuid(), AtrQ40 = .5,
                    EfficiencyQ40 = .1, VwapQ80 = 100, RthReturnQ80 = 100, DownsideQ60 = .5 },
                History = new(id.HistoryId, 0, [], []), RthOpenUtc = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc),
                FlattenUtc = new(2026, 11, 4, 20, 55, 0, DateTimeKind.Utc), CalendarVersion = "Isolated-FreshRead",
                AccountAlias = "IsolatedES", FundId = 101, PortfolioId = 7
            }
        };
        var state = new EsDailySessionCommandState(); Assert.True(command.Execute(state).Success);
        await fixture.ActorEventDb.SaveEventsAsync(id.CommandStream, command.CommandId, state.Events, 0, CancellationToken.None);
        var prior = state.Events.Count;
        var eventNs = (command.Activation.RthOpenUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var observe = new ObserveEsDailyFramesCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id, SourceEpoch = command.Activation.SourceEpoch,
            ExpectedRevision = state.Definition!.Revision,
            Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
            Frames = [new(1, eventNs, 6000, 10, new()
            {
                EmaEventId = Guid.NewGuid(), AtrEventId = Guid.NewGuid(), BarEndNs = eventNs - 300_000_000_000,
                PublishedNs = eventNs - 300_000_000_000, Ema20 = 6002, Ema50 = 6000, Ema200 = 5998, Atr14 = 10
            })]
        };
        Assert.True(observe.Execute(state, new EsDailyOriginalAsymmetricDetector()).Success);
        await fixture.ActorEventDb.SaveEventsAsync(id.CommandStream, observe.CommandId,
            new DomainEventCollection(state.Events.Skip(prior)), prior, CancellationToken.None);
        var original = new EsDailySessionCommandState();
        var stream = await fixture.ActorEventDb.GetEventStreamIdFromDbAsync(id.CommandStream);
        Assert.NotNull(stream);
        await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailySessionCommandState, EsDailySessionStateSnapshottedEvent>(stream.EventStreamId, original.ReplayEvents);
        var actual = await new EsDailySourceReadStore(fixture.ActorEventDb).SessionAsync(id);
        Assert.NotNull(actual);
        Assert.Equal(1, actual.LastOrdinal);
        Assert.Equal(MessagePackSerializer.Serialize(original.Definition), MessagePackSerializer.Serialize(actual));
        Assert.Equal(MessagePackSerializer.Serialize(state.Definition), MessagePackSerializer.Serialize(actual));
    }

    [Fact]
    public async Task Alternating_fixture_only_latency_probe_compares_identical_rows()
    {
        var (name, _) = await Seed(Enumerable.Range(0, 128).Select(_ => (IEvent)Started()).Append(Stopped()).ToArray());
        var expected = await Read(name, false); EqualRows(expected, await Read(name, true));
        var old = new List<double>(); var fresh = new List<double>();
        for (var i = 0; i < 32; i++)
            foreach (var named in i % 2 == 0 ? new[] { false, true } : new[] { true, false })
            {
                var watch = Stopwatch.StartNew(); var result = await Read(name, named); watch.Stop();
                EqualRows(expected, result);
                (named ? fresh : old).Add(watch.Elapsed.TotalMilliseconds);
            }
        output.WriteLine(JsonSerializer.Serialize(new { Scope = "IsolatedPostgresFreshReadComponent_NotPublicReplay", Iterations = 32,
            OldMilliseconds = old, NamedMilliseconds = fresh, Rows = expected.Count,
            CanonicalNamedReadCommands = 1, OldWarmReadCommands = 3, CompatibilityFallbackMayUseTwoCommands = true }));
    }

    async Task<(string Name, long Stream)> Seed(params IEvent[] events)
    {
        var name = $"NamedRead.{Guid.NewGuid():N}";
        var run = Guid.NewGuid(); var generation = Guid.NewGuid();
        for (var i = 0; i < events.Length; i++)
            MessageOrigins.Restore(events[i], new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero).AddMilliseconds(i),
                "qualification-named-read", run, generation, replayFrameId: Guid.NewGuid(), replayMessageId: Guid.NewGuid()));
        await fixture.ActorEventDb.SaveEventsAsync(name, Guid.NewGuid(), new DomainEventCollection(events), 0, CancellationToken.None);
        return (name, await fixture.ActorEventDb.GetEventStreamIdAsync(name, CancellationToken.None));
    }
    async Task<List<EventStreamReadModel>> Read(string name, bool named)
    {
        var rows = new List<EventStreamReadModel>();
        if (named)
            await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(name, batch => rows.AddRange(batch));
        else if (await fixture.ActorEventDb.GetEventStreamIdFromDbAsync(name) is { } stream)
            await fixture.ActorEventDb.MapReduceActorEventStreamFromCreationWithCheckpointAsync<FuturesRsiSignalCommandState, FuturesRsiSignalStartedEvent>(stream.EventStreamId, batch => rows.AddRange(batch));
        return rows;
    }
    static void EqualRows(IReadOnlyList<EventStreamReadModel> expected, IReadOnlyList<EventStreamReadModel> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].EventTypeName, actual[i].EventTypeName);
            Assert.Equal(expected[i].EventVersion, actual[i].EventVersion);
            Assert.Equal(expected[i].StreamVersion, actual[i].StreamVersion);
            Assert.Equal(expected[i].EventData, actual[i].EventData);
            Assert.Equal(expected[i].Origin, actual[i].Origin);
        }
    }
    async Task ReplaceIdentity(long stream, long revision, string type)
        => await Execute("""
            WITH identity AS (
                INSERT INTO event_name_id(eventname,eventtypename) VALUES($1,$2)
                ON CONFLICT(eventname,eventtypename) DO UPDATE SET eventname=EXCLUDED.eventname RETURNING eventnameid)
            UPDATE event_log SET eventnameid=identity.eventnameid FROM identity
            WHERE eventstreamid=$3 AND streamversion=$4;
            """, nameof(FuturesRsiSignalStartedEvent), type, stream, revision);
    async Task Execute(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString); await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync();
    }
    async Task<string> MetadataCounts()
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString); await connection.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT (SELECT count(*) FROM event_stream_id)::text||':'||(SELECT count(*) FROM event_name_id)::text", connection);
        return (string)(await query.ExecuteScalarAsync())!;
    }
    static FuturesRsiSignalStartedEvent Started() => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(),
        EntityId = new("ESZ6", new(2026, 11, 3), TimeFrameType.Daily, 14),
        Subject = new(ActorType.Event, "FuturesRsiSignalEvent", "Started", "ESZ6"),
        StartedOn = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc), StartedBy = "isolated-named-read"
    };
    static FuturesRsiSignalStoppedEvent Stopped() => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = new("ESZ6", new(2026, 11, 3), TimeFrameType.Daily, 14)
    };
}
