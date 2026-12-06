using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using CommandAudit = TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.TestSupport.ResidentActors;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class RecordedNoTradeFactAttribute : FactAttribute
{
    public RecordedNoTradeFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_RECORDED_NOTRADE_DIRECTORY")))
            Skip = "Requires a hash-pinned exported recorded workflow; never reads development stores itself.";
    }
}

/// <summary>Finite recorded checkpoint continuation, not a full native/API session replay or a live-feed proof.</summary>
[Collection(WorkflowDecisionQualificationCollection.Name)]
public sealed class RecordedNoTradePreparationReplayTests
{
    [RecordedNoTradeFact]
    public async Task Recorded_checkpoint_completes_NoTrade_and_durable_preparation_handoff_outside_market_hours()
    {
        var root = Environment.GetEnvironmentVariable("IFM_RECORDED_NOTRADE_DIRECTORY")!;
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "source-manifest.json")));
        foreach (var row in manifest.RootElement.EnumerateArray())
        {
            Assert.Equal(row.GetProperty("eventSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(
                await File.ReadAllBytesAsync(Path.Combine(root, $"event-{row.GetProperty("eventId").GetInt64()}.msgpack")))));
            Assert.Equal(row.GetProperty("commandSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(
                await File.ReadAllBytesAsync(Path.Combine(root, $"command-{row.GetProperty("commandName").GetString()}.msgpack")))));
        }
        var source = (WorkflowStrategyStateUpdatedEvent)EventLogMessagePackCodec.Shared.Deserialize(
            typeof(WorkflowStrategyStateUpdatedEvent).AssemblyQualifiedName!, 0,
            await File.ReadAllBytesAsync(Path.Combine(root, "event-14978826.msgpack")));
        var original = (AcceptOrderCompositionPreparationCommand)new CommandAudit.CommandAuditMessagePackCodec().Deserialize(
            typeof(AcceptOrderCompositionPreparationCommand), await File.ReadAllBytesAsync(Path.Combine(root,
                "command-AcceptOrderCompositionPreparationCommand.msgpack")), 1, 1);
        var recorded = MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(original.PreparedMarketPayload!.Value.ToArray())!;
        CompositionPreparationService.Validate(recorded);
        var clock = new ReplayClock(recorded.PreparedAtUtc);
        var definition = Assert.Single(recorded.Request.Futures);
        var quote = Assert.Single(recorded.Snapshot.Instruments).Instrument.Quote!;
        Assert.True(quote.ReceivedAtUtc <= clock.GetUtcNow());
        await using var db = new ResidentPilotDatabase();
        await db.InitializeAsync(); await db.InitializeTradeAsync();
        var settings = new DbConnectionSettings()
            .Add(MarketDataServiceDbContext.MarketDataServiceDbConnection, db.TestConnectionString, "System.Data.Postgres")
            .Add("EventSourceActorDbConnection", db.TestConnectionString, "System.Data.Postgres");
        await new MarketDataServiceSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
        var routes = new MarketDataServiceDbContext(settings, NullLogger<DbProvider>.Instance);
        var market = Substitute.For<IMarketDataApi>(); // Recorded input adapter only; never a live-health assertion.
        var fact = new FuturesContractV3ReadModel { ContractId = definition.ContractId, Symbol = definition.Root,
            LocalSymbol = definition.ContractId, Exchange = definition.Exchange, Currency = definition.Currency,
            Dataset = definition.Dataset, SchemaVersion = 1, LastTradeDate = DateOnly.FromDateTime(definition.LastTradingUtc.UtcDateTime),
            LastTradingUtc = definition.LastTradingUtc, MultiplierValue = definition.Multiplier,
            TickSize = definition.TickSize, DefinitionDigest = definition.DefinitionDigest };
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(c => { c[1] = fact; return true; });
        market.PrepareSessionAsync(Arg.Any<DateOnly>(), default).Returns([fact]);
        var admissions = new DatasetWorkerAdmissionRegistry();
        var generation = new DatasetWorkerAdmission(recorded.Dataset, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),
            Guid.NewGuid(), quote.GenerationId, 1); admissions.Admit(generation);
        var replayQuote = new FuturesMarketQuoteSnapshot(quote.Bid, checked((uint)quote.BidSize), quote.Ask, checked((uint)quote.AskSize),
            0, 0, quote.Sequence, quote.EventAtUtc, quote.ReceivedAtUtc) { LocalReceivedAtUtc = quote.ReceivedAtUtc };
        var price = new FuturesMarketPriceSnapshot(definition.ContractId, 1, 1,
            Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures, generation.ValueDate, replayQuote, null);
        market.TryGetLastTickPrice(definition.ContractId, out Arg.Any<FuturesMarketPriceSnapshot>()).Returns(c => { c[1] = price; return true; });
        market.GetFuturesMarketHealth(definition.ContractId).Returns(new FuturesMarketHealthSnapshot(true, true,
            $"{generation.Dataset}|{generation.WorkerInstanceId:N}|{generation.GenerationId:N}|1", generation.ValueDate,
            quote.ReceivedAtUtc, quote.Sequence));
        var inputs = new WorkflowCompositionInputCache(market, routes, admissions, clock);
        await inputs.PrepareAsync(source.State.SelectionBinding!, default);
        await using var executor = new WorkflowDecisionExecutor(timeProvider: clock);
        var warmup = new WorkflowRuntimePreparation(new Domain.Portfolio.OrderComposition.Model.PortfolioEntryDecisionCalculator());
        await warmup.PrepareAsync();
        var runtime = new WorkflowCalculationRuntime(executor, clock, new Domain.Portfolio.OrderComposition.Model.PortfolioEntryDecisionCalculator(),
            compositionConfiguration: inputs, preparation: warmup);
        source = source with { State = source.State with { DecisionRuntimeSessionId = runtime.SessionId } };
        var state = new IntrinsicTimeStrategyWorkflowCommandState(); Assert.True(state.Apply(source, addEvent: true));
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.TimeProvider.Returns(clock); context.CompositionInputs.Returns(inputs); context.DecisionRuntime.Returns(runtime);
        context.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowRealtimeActor>.Instance);
        var dates = Substitute.For<Domain.MarketData.Shared.IValueDateProvider>(); dates.ValueDate.Returns(generation.ValueDate);
        context.ValueDateProvider.Returns(dates);
        var book = JsonSerializer.Deserialize<FinancialBookConfiguration>(await File.ReadAllTextAsync(Path.Combine(root, "financial-book.json")),
            new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
        Assert.All(book.Funds, fund => Assert.False(fund.CanSpend));
        var financial = new PortfolioDecisionFinancialState(book, 1, [], clock.GetUtcNow().UtcDateTime,
            clock.GetUtcNow().UtcDateTime.AddSeconds(10), 1);
        var funds = Substitute.For<IPortfolioDecisionStateReader>();
        funds.TryAcquire(101, 701, Arg.Any<DateTime>(), out Arg.Any<PortfolioDecisionFinancialState?>()).Returns(c => { c[3] = financial; return true; });
        context.FinancialDecisionState.Returns(funds);
        var owner = Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>(); owner.TimeProvider.Returns(clock);
        owner.DecisionRuntime.Returns(runtime); owner.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
        using var dispatcher = new WorkflowLocalDispatcher(() => context, new(), runtime, NullLogger<WorkflowLocalDispatcher>.Instance, clock);
        var repository = new IntrinsicTimeStrategyWorkflowStateRepository(db.States, db.Events, Substitute.For<IActorService>(),
            Substitute.For<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>(), NullLogger<IntrinsicTimeStrategyWorkflowStateRepository>.Instance,
            db.Databases, db.Transactions, localDispatcher: dispatcher);
        var seed = (CompleteTradeSelectionCommand)new CommandAudit.CommandAuditMessagePackCodec().Deserialize(typeof(CompleteTradeSelectionCommand),
            await File.ReadAllBytesAsync(Path.Combine(root, "command-CompleteTradeSelectionCommand.msgpack")), 1, 1);
        await repository.SaveStateAsync(owner, state, seed);
        var evidence = await new WorkflowDecisionBatchRunner(() => context).RunAsync(owner, state);
        Assert.Equal(WorkflowStrategyMachineStatus.Completed, state.CurrentView!.Status);
        Assert.Equal(StrategyWorkflowOutcome.NoTrade, state.CurrentView.Outcome);
        Assert.Equal("RM.PORTFOLIO.NO_TRADE_ORDERS", state.CurrentView.StopReasonCode);
        var save = typeof(IntrinsicTimeStrategyWorkflowStateRepository).GetMethod("SaveCoreAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (ValueTask)save.Invoke(repository, [owner, state, evidence.Command, CancellationToken.None, evidence.Commands, null])!;
        var acceptance = Assert.Single(evidence.Commands.OfType<AcceptOrderCompositionPreparationCommand>());
        var key = new CompositionPreparationKey(source.WorkflowId.Value, acceptance.Evidence.PreparationRevision, acceptance.Evidence.InputSha256);
        var prepared = await db.Market.ReadAsync(key, default); Assert.NotNull(prepared);
        Assert.Equal(quote, Assert.Single(prepared.Snapshot.Instruments).Instrument.Quote);
        var journal = new PostgresCommittedBusinessEventJournal(settings);
        var intent = new DurableSubscriptionIntentStore(routes);
        // Realize only replay-local durable intent whose contracts are covered by the recorded capture.
        market.ReconcileCommittedSubscriptionsAsync(default).Returns(async _ =>
        {
            var snapshot = await intent.ReadAsync("IFM", recorded.Dataset);
            var ready = snapshot.Authorities.SelectMany(a => a.Leases).All(l => l.Ticker.ContractId == definition.ContractId);
            return new DurableRealization(snapshot.Revision, quote.GenerationId, ready);
        });
        using var projector = new CommittedCompositionSubscriptionProjector(journal,
            new CommittedCompositionSubscriptionSource(db.Events, journal, intent, routes), intent,
            NullLogger<CommittedCompositionSubscriptionProjector>.Instance, new CompositionDiscoveryHandoff(journal, intent, db.Market, market));
        var committed = await journal.ReadPendingAsync(CommittedCompositionSubscriptionSource.EventNames, default);
        foreach (var row in committed.OrderBy(row => row.EventVersion))
            await projector.ProjectCommittedAsync(row.ToDomainEvent(), new(nameof(CommittedCompositionSubscriptionProjector), row.EventVersion, row.EventStreamId,
                new(nameof(CommittedCompositionSubscriptionProjector), row.EventVersion, EventProjectorEffectKind.TargetProjection), Guid.NewGuid(),
                EventProjectionIdempotencyStrategy.NaturalKeyMutation, default, row.StreamVersion));
        await using var pg = await db.OpenAsync();
        async Task<long> Count(string sql) { await using var cmd = new NpgsqlCommand(sql, pg); return (long)(await cmd.ExecuteScalarAsync())!; }
        Assert.Equal(0, await Count("SELECT count(*) FROM business_subscription_projection_issue"));
        var complete = await Count("SELECT count(*) FROM business_subscription_projection_receipt WHERE handoff_completed");
        Assert.Equal(committed.Count, complete);
        Assert.Equal(0, await Count("SELECT count(*) FROM business_subscription_projection_receipt WHERE NOT handoff_completed"));
        var finalIntent = await intent.ReadAsync("IFM", recorded.Dataset);
        var terminalOwner = Assert.Single(finalIntent.Authorities, a => a.SourceId == "IntrinsicTimeWorkflow:" + source.WorkflowId);
        Assert.Equal(DurableAuthorityStatus.Terminal, terminalOwner.Status);
        Assert.Empty(terminalOwner.Leases);
        Assert.Equal(WorkflowEntryCommitPhase.Rejected, state.CurrentView.EntryCommit!.Phase);
        Assert.All(state.CurrentView.EntryCommit.Approval.Funds, fund => Assert.False(fund.Accepted));
        Assert.Null(state.CurrentView.FinancialHandoff); Assert.Null(state.CurrentView.PortfolioRiskDecision);
        await File.WriteAllTextAsync(Path.Combine(root, "recorded-checkpoint-replay.json"), JsonSerializer.Serialize(new {
            Passed = true, Scope = "Recorded pre-composition checkpoint continuation; not full API/native session replay",
            source.WorkflowId, BusinessUtc = clock.GetUtcNow(), PhysicalUtc = DateTimeOffset.UtcNow,
            RecordedQuotePreserved = true, PreparedDigest = prepared.Digest, HandoffsCompleted = complete, Quarantines = 0,
            Outcome = state.CurrentView.Outcome.ToString(), state.CurrentView.StopReasonCode,
            FinancialCommit = false, LiveOrders = false, DevelopmentStoresWritten = false,
            SubscriptionRealization = "Replay-local recorded-contract coverage, not live-provider readiness"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    sealed class ReplayClock(DateTimeOffset at) : TimeProvider { public override DateTimeOffset GetUtcNow() => at; }
}
