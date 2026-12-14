using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

// Actual source DTOs, production sequential appender and real private PostgreSQL.
// Apply callbacks are explicit engine boundaries, not ES business-effect qualification.
public sealed partial class MarkerProjectorPipelineTests
{
    const string EsOwner = "EsDailyStrategySessionCommandActor";
    const string EsProjector = "EsDailySessionEventProjector";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Es_source_commit_retains_both_required_markers_before_any_queue_handoff(bool failFirstApply)
    {
        var (stream, sources, request) = await EsRequest();
        await using var writer = EsWriter();
        var committed = await writer.AppendAsync(request);
        Assert.Equal(2, committed.Assignments.Count);
        Assert.Equal(2L, Convert.ToInt64(await fixture.Sql(
            "SELECT count(*) FROM event_projector_state WHERE eventstreamid=$1 AND actorname=$2 AND projectorname=$3 AND outcome='Processing' AND stage='ApplyProjection' AND executiontoken IS NULL", stream, EsOwner, EsProjector)));
        var applies = 0;
        var injected = new IOException("Injected target fault after atomic source commit, before successful delivery.");
        foreach (var source in sources)
        {
            var first = true;
            var descriptor = EsDescriptor(source.GetType(), () =>
            {
                if (failFirstApply && first) { first = false; return Task.FromException<EventProjectionApplyResult>(injected); }
                applies++;
                return Task.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied));
            });
            if (failFirstApply)
            {
                Assert.Same(injected, await Assert.ThrowsAsync<IOException>(() => EsEngine().ExecuteAsync(source, descriptor)));
                var retry = await fixture.Storage.ActorEventDb.GetEventProjectorExecutionStateAsync(new(source.EventId, EsProjector));
                Assert.Equal(EventProjectorOutcomeType.Retrying, retry!.Outcome);
                Assert.Null(retry.ExecutionToken);
                await Task.Delay(20);
            }
            // A recreated engine consumes the committed marker; a duplicate cannot reapply.
            await EsEngine().ExecuteAsync(source, descriptor);
            await EsEngine().ExecuteAsync(source, descriptor);
        }
        Assert.Equal(2, applies);
        Assert.Equal(2L, Convert.ToInt64(await fixture.Sql(
            "SELECT count(*) FROM event_projector_state WHERE eventstreamid=$1 AND outcome='Completed' AND stage='Completed' AND executiontoken IS NULL", stream)));
        Assert.Equal(2, (await fixture.Storage.ActorEventDb.GetEventProjectorStreamCheckpointAsync(EsProjector, stream))!.LastAppliedStreamVersion);
    }

    [Fact]
    public async Task Es_second_source_insert_failure_rolls_back_first_source_and_its_marker()
    {
        var (stream, _, request) = await EsRequest();
        var broken = request with { Events = [request.Events[0], new(int.MaxValue, request.Events[1].DomainEvent)] };
        await using var writer = EsWriter();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.AppendAsync(broken).AsTask());
        Assert.Equal("The required durable projection marker was not persisted.", failure.Message);
        Assert.Equal(0L, Convert.ToInt64(await fixture.Sql("SELECT count(*) FROM event_log WHERE eventstreamid=$1", stream)));
        Assert.Equal(0L, Convert.ToInt64(await fixture.Sql("SELECT count(*) FROM event_projector_state WHERE eventstreamid=$1", stream)));
    }

    [Fact]
    public async Task Es_legacy_source_without_atomic_marker_still_uses_existing_admission_initialization()
    {
        var (stream, sources, request) = await EsRequest();
        await using var writer = EsWriter();
        await writer.AppendAsync(request);
        await fixture.Sql("DELETE FROM event_projector_state WHERE eventstreamid=$1", stream);
        foreach (var source in sources)
        {
            var descriptor = EsDescriptor(source.GetType(), () => Task.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.AlreadyApplied)));
            await EsEngine().InitializeAsync(source, descriptor, false);
            await EsEngine().ExecuteAsync(source, descriptor);
        }
        Assert.Equal(2L, Convert.ToInt64(await fixture.Sql("SELECT count(*) FROM event_projector_state WHERE eventstreamid=$1 AND outcome='Completed'", stream)));
    }

    [Fact]
    public async Task Es_cancelled_append_cannot_leave_a_source_or_required_marker()
    {
        var (stream, _, request) = await EsRequest();
        await using var writer = EsWriter();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.AppendAsync(request, cancelled.Token).AsTask());
        Assert.Equal(0L, Convert.ToInt64(await fixture.Sql("SELECT count(*) FROM event_log WHERE eventstreamid=$1", stream)));
        Assert.Equal(0L, Convert.ToInt64(await fixture.Sql("SELECT count(*) FROM event_projector_state WHERE eventstreamid=$1", stream)));
    }

    SequentialEventLogAppender EsWriter() => new(fixture.Provider, true,
        new EventLogPersistenceOptions(), EventLogSqlLayout.ForBenchmark(fixture.Provider, false));
    EventProjectorExecutionEngine EsEngine() => new(fixture.Storage.ActorEventDb,
        new() { FencedExecutionEnabled = true, InitialReplayDelay = TimeSpan.FromMilliseconds(1) },
        EsOwner, EsProjector, (_, _) => ValueTask.CompletedTask, () => { }, NullLogger.Instance);
    static EventProjectionDescriptor EsDescriptor(Type type, Func<Task<EventProjectionApplyResult>> apply) =>
        new(type, EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            (_, _) => new ValueTask<EventProjectionApplyResult>(apply()), _ => null, (_, _) => null,
            publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false);
    async Task<(long Stream, IEvent[] Sources, EventLogAppendRequest Request)> EsRequest()
    {
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 4), "ES20261218", "RawWithInitialBarCalibration.v1");
        var command = Guid.NewGuid();
        IEvent[] sources = [
            new EsDailySessionStateSnapshottedEvent { Id = Guid.NewGuid(), EntityId = id, CommandId = command,
                Definition = new() { Id = id, Revision = 1, Activation = new() }, AggregateId = id.CommandStream },
            new EsDailyFramesObservedEvent { Id = Guid.NewGuid(), EntityId = id, CommandId = command,
                SessionRevision = 1, AggregateId = id.CommandStream }];
        var stream = await fixture.Storage.ActorEventDb.GetEventStreamIdAsync(id.CommandStream);
        var entries = new List<EventLogAppendEntry>();
        foreach (var source in sources)
        {
            MessageOrigins.Capture(source, fixture.Storage.ActorEventDb.BusinessClock);
            entries.Add(new(await fixture.Storage.ActorEventDb.GetEventNameIdFromDomainEventAsync(source), source));
        }
        return (stream, sources, new(id.CommandStream, stream, command, entries, 0, DateTime.UtcNow));
    }
}
