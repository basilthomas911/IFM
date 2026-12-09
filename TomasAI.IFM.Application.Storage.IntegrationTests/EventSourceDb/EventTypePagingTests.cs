using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

public sealed class EventTypePagingTests(EventSourceActorSnapshotRangeFixture fixture) : IClassFixture<EventSourceActorSnapshotRangeFixture>
{
    [Fact]
    public async Task Owning_source_paging_preserves_original_checkpoints_across_streams_compression_and_exclusive_cursor()
    {
        var ids = new[] { new EsDailyDeploymentId(Guid.NewGuid()), new EsDailyDeploymentId(Guid.NewGuid()) };
        var expected = new List<EsDailyDeploymentStateSnapshottedEvent>();
        for (var i = 0; i < ids.Length; i++)
        {
            await using var context = fixture.CreateActorEventDb(new EventLogPersistenceOptions { UseLz4Compression = i == 1 });
            var fact = new EsDailyDeploymentStateSnapshottedEvent { Id = Guid.NewGuid(), EntityId = ids[i],
                Subject = new(ActorType.Event, EsDailyDeploymentStateSnapshottedEvent.Actor, EsDailyDeploymentStateSnapshottedEvent.Verb, ids[i].Format()),
                Definition = new(ids[i], 1, new(), new() { Phase = EsDailyDeploymentPhase.Activated,
                    Portfolio = new(Guid.NewGuid(), 1, "fixture", new('a', 64)) }, [new(Guid.NewGuid(), "controlled-fixture-operation")]) };
            expected.Add(fact);
            var owner = new ActorSubject(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, ids[i].Format());
            await context.SaveEventsAsync(owner.StreamId, Guid.NewGuid(), new DomainEventCollection([fact]), 0, default);
        }
        await using var reader = fixture.CreateActorEventDb();
        var first = await reader.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), 0, 1, default);
        var second = await reader.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), first.Single().EventVersion, 1, default);
        Assert.True(first.Single().EventVersion < second.Single().EventVersion);
        var actual = first.Concat(second).Select(row => Assert.IsType<EsDailyDeploymentStateSnapshottedEvent>(row.ToDomainEvent())).ToArray();
        Assert.Equal(expected.Select(x => x.Id), actual.Select(x => x.Id));
        Assert.Equal(expected.Select(x => x.Definition.Receipt.Portfolio), actual.Select(x => x.Definition.Receipt.Portfolio));
        Assert.Empty(await reader.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), second.Single().EventVersion, 1, default));
        Assert.Empty(await reader.ReadEventTypePageAsync("NotARegisteredSyntheticEvent", 0, 1, default));
        var store = new EsDailyDeploymentStore(reader);
        var found = await store.FindByPortfolioAsync(expected[0].Definition.Receipt.Portfolio!, default);
        Assert.Equal(ids[0], found!.Id);
        Assert.Equal(0, found.Receipt.MarketPermissionVersion);
        Assert.Null(await store.FindByPortfolioAsync(expected[0].Definition.Receipt.Portfolio! with { Version = 2 }, default));
        Assert.Equal(2, (await reader.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), 0, 256, default)).Count);

        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), 0, 1, canceled.Token));
    }
}
