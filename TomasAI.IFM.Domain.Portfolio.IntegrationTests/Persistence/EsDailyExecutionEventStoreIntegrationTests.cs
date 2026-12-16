using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Real PostgreSQL private-source tests; supplied grants do not qualify financial authorization.</summary>
[Trait("Infrastructure", "SelfContained")]
[Collection("PortfolioFinancialDatabase")]
public sealed class EsDailyExecutionEventStoreIntegrationTests(PortfolioEventStoreFixture fixture) : IClassFixture<PortfolioEventStoreFixture>
{
    [Fact]
    public void DefaultActorDiscoveryExcludesBothExplicitExecutionOwnersAndTheirContexts()
    {
        var types = new[]
        {
            typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailyTradeExecutionCommandActor),
            typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailyTradeExecutionCommandContext),
            typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor.EsDailyStandingGrantCommandActor),
            typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor.EsDailyStandingGrantCommandContext)
        };
        Assert.All(types, type => Assert.True(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyExecutionProfileBoundary.RequiresExplicitProfile(type)));
        Assert.False(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyExecutionProfileBoundary.RequiresExplicitProfile(
            typeof(TomasAI.IFM.Domain.Portfolio.Fund.Command.Actor.PortfolioFundCommandActor)));
        var root = new TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPortfolioParameterSet();
        TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyExecutionProfileBoundary.DemandLegacySubmissionRoute(root);
        Assert.Throws<InvalidOperationException>(() =>
            TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyExecutionProfileBoundary.DemandLegacySubmissionRoute(root with
            { SingleActorExecution = new() { Enabled = true } }));
    }

    [Fact]
    public async Task LostCommitReplyRetriesFactsWithoutAppendingOrPublishingBeforeCommit()
    {
        var lane = $"Emulator/source-{Guid.NewGuid():N}/ES/Daily";
        var transactions = new LostCommitReply(Transactions());
        var store = new EsDailyExecutionEventStore(fixture.EventSourceDb, transactions);
        var source = Arm(lane);
        var published = 0;
        Task Publish(IReadOnlyList<EsDailyTradeExecutionChangedEvent> events, CancellationToken token)
        {
            Assert.All(events, x => Assert.True(x.EventId > 0));
            published++;
            return Task.CompletedTask;
        }
        await Assert.ThrowsAsync<IOException>(() => store.CommitAsync(lane, [source], Publish));
        Assert.Equal(0, published);
        Assert.Equal(1, (await store.LoadAsync(lane)).Revision);
        await store.CommitAsync(lane, [source], Publish);
        Assert.Equal(1, published);
        Assert.Equal(1, transactions.Commits);
        var rows = await fixture.EventSourceDb.FindAggregateEventsAsync(source.AggregateId, source.CommandId, default);
        Assert.Single(rows);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CommitAsync(lane, [source with { Category = "conflict" }], Publish));
        Assert.Equal(1, published);
    }

    [Fact]
    public async Task CommittedCheckpointPlusTailRestoresOwnerWithoutScanningOtherStreams()
    {
        var lane = $"Emulator/checkpoint-{Guid.NewGuid():N}/ES/Daily";
        var store = new EsDailyExecutionEventStore(fixture.EventSourceDb, Transactions());
        var arm = Arm(lane);
        await store.CommitAsync(lane, [arm], static (_, _) => Task.CompletedTask);
        for (var revision = 2; revision <= 34; revision++)
        {
            var next = arm with { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), Grant = null, Revision = revision,
                Transition = EsDailyExecutionTransition.Disarmed, Category = "controlled source test" };
            await store.CommitAsync(lane, [next], static (_, _) => Task.CompletedTask);
        }
        var stream = EsDailyTradeExecutionCommandState.SourceStream(lane);
        var window = await fixture.EventSourceDb.ReadAggregateCheckpointWindowAsync(stream, stream + ".Snapshot", default);
        Assert.Contains(window.Rows, x => x.Kind == TomasAI.IFM.Shared.EventSourcing.ViewModels.AggregateCheckpointRowKind.IndexedCheckpoint);
        var state = await store.LoadAsync(lane);
        Assert.Equal(34, state.Revision);
        Assert.False(state.Armed);
        Assert.Equal(arm.OwnerGeneration, state.OwnerGeneration);
        Assert.Empty(state.Events);
        // Creation-only lookup and checkpoint restoration are not the original history.
        Assert.Single(await fixture.EventSourceDb.FindAggregateEventsAsync(stream,null,default));
        var sources=await store.ReadSourcesAsync(lane,34);
        Assert.Equal(34,sources.Length);
        Assert.Equal(Enumerable.Range(1,34).Select(x => (long)x),sources.Select(x => x.Revision));
        Assert.All(sources,x => Assert.True(x.EventId > 0));
        Assert.Equal(34,sources.Select(x => x.EventId).Distinct().Count());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadSourcesAsync(lane,33));
    }

    static EsDailyTradeExecutionChangedEvent Arm(string lane)
    {
        var generation = Guid.NewGuid();
        var subject = new ActorSubject(ActorType.Command, ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, lane);
        return new()
        {
            Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), Subject = subject, AggregateId = subject.StreamId,
            ReceivedOn = DateTime.UtcNow, Revision = 1, OwnerGeneration = generation,
            Transition = EsDailyExecutionTransition.Armed, BrokerOwnerEpoch = 1,
            Grant = new() { GrantId = Guid.NewGuid(), OwnerGeneration = generation, Lane = lane, MaximumConsumedIntents = 100 }
        };
    }

    sealed class LostCommitReply(IPostgresEventTransaction inner) : IPostgresEventTransaction
    {
        internal int Commits;
        public async Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction, CancellationToken, Task<T>> operation, CancellationToken token = default)
        {
            var result = await inner.ExecuteOnceAsync(operation, token);
            if (++Commits == 1) throw new IOException("Injected lost SQL commit reply after the transaction committed.");
            return result;
        }
        public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction, CancellationToken, Task<T>> operation, CancellationToken token = default)
            => throw new InvalidOperationException("Source writer must not replay an effect delegate.");
    }
}
