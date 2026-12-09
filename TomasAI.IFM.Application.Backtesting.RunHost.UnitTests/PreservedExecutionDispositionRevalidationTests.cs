using System.Data;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Original failed public run remains unchanged. Revalidates only the corrected serializer and exact committed ownership proof.</summary>
public sealed class PreservedExecutionDispositionRevalidationTests
{
    sealed class PreservedFactAttribute : FactAttribute
    {
        public PreservedFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_PRESERVED_DISPOSITION_INVOCATION") is not { Length: > 0 })
                Skip = "Requires explicit joined preserved Backtesting run, never Development.";
        }
    }

    [PreservedFact, Trait("Category", "SelfContained")]
    public async Task Actual_execution_dispositions_authenticate_without_writes_and_filled_opening_does_not_require_position_creation()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        using var invocation = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("IFM_PRESERVED_DISPOSITION_INVOCATION")!));
        var mutable = invocation.RootElement.GetProperty("MutableDirectory").GetString()!;
        var ledgerPath = Path.Combine(mutable, "emulator-ledger.json");
        var executionPath = Path.Combine(mutable, "worker-execution.json");
        var executionBefore = await File.ReadAllBytesAsync(executionPath);
        using var terminal = JsonDocument.Parse(executionBefore);
        Assert.Equal("Failed", terminal.RootElement.GetProperty("Status").GetString());
        Assert.True(terminal.RootElement.GetProperty("Shutdown").GetProperty("Complete").GetBoolean());
        var ledgerBefore = await File.ReadAllBytesAsync(ledgerPath);
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_PRESERVED_DISPOSITION_CONNECTION")!);
        Assert.Equal("127.0.0.1", connection.Host); Assert.Equal(15432, connection.Port);
        Assert.Equal("ifm_backtest_" + Path.GetFileName(mutable), connection.Database);
        connection.Options = "-c default_transaction_read_only=on -c statement_timeout=1500 -c lock_timeout=1500";
        var raw = connection.ConnectionString;
        await using var database = new NpgsqlConnection(TomasAI.IFM.Framework.Storage.Postgres.PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(raw));
        await database.OpenAsync();
        async Task<string> Fingerprint()
        {
            await using var transaction = await database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await using var query = new NpgsqlCommand("""
                SELECT json_build_object(
                  'Sources',(SELECT json_agg(json_build_object('id',eventversion,'data',encode(eventpayload,'base64')) ORDER BY eventversion) FROM event_log WHERE eventversion IN(4467,4471,4485,5007,5013,5017,5019,5020)),
                  'Receipts',(SELECT json_agg(row_to_json(r) ORDER BY event_id) FROM business_subscription_projection_receipt r),
                  'Outbox',(SELECT json_agg(row_to_json(o) ORDER BY o.eventid,o.effectkind) FROM event_projector_outbox o WHERE eventid=4484),
                  'Journals',(SELECT json_agg(row_to_json(j) ORDER BY j.journal_id) FROM portfolio_financial.ledger_journal j),
                  'Cash',(SELECT json_agg(row_to_json(c) ORDER BY c.book_id,c.account_id,c.fund_id) FROM portfolio_financial.ledger_account_balance c),
                  'Intent',(SELECT snapshot FROM market_data_service.stage4_intent_current WHERE scope='IFM' AND dataset='GLBX.MDP3'))::text;
                """, database, transaction);
            var value = (string)(await query.ExecuteScalarAsync())!;
            await transaction.CommitAsync(); return value;
        }
        var before = await Fingerprint();
        var settings = new DbConnectionSettings();
        foreach (var key in new[] { TradeDbContext.TradeDbConnection, EventSourceActorDbContext.EventSourceActorDbConnection,
            MarketDataServiceDbContext.MarketDataServiceDbConnection }) settings.Add(key, raw, "System.Data.Postgres");
        var factory = Substitute.For<IDbContextFactory>();
        var logger = NullLogger<DbProvider>.Instance;
        var sourceDb = new EventSourceActorDbContext(settings, factory, logger);
        await using var sourceDisposal = (IAsyncDisposable)sourceDb;
        var tradeDb = new TradeDbContext(settings, factory, Substitute.For<ISequenceIdGenerator>(), logger);
        factory.ActorEventSourceDb.Returns(sourceDb); factory.TradeDb.Returns(tradeDb);
        var marketDb = new MarketDataServiceDbContext(settings, logger);
        var subscriptions = new DurableSubscriptionIntentStore(marketDb);
        var transactions = new PostgresEventTransaction(settings, defaultQueryTimeout: new(TimeSpan.FromMilliseconds(1500)));
        var handoffs = new StrategyExecutionHandoffReadStore(transactions);
        var verifier = new CanonicalSubscriptionOwnershipVerifier(sourceDb, factory, handoffs, subscriptions);
        var filledRow = await sourceDb.GetEventLogByEventIdAsync(4467) ?? throw new InvalidDataException("Original filled source missing.");
        var filled = Assert.IsType<OrderExecutionChangedEvent>(filledRow.ToDomainEvent());
        var unavailablePosition = Substitute.For<ITradeDbContext>();
        unavailablePosition.GetStrategyPositionAsync(Arg.Any<StrategyPositionId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<StrategyPositionSnapshot?>(new IOException("Position creation intentionally unavailable in this authentication boundary test.")));
        factory.TradeDb.Returns(unavailablePosition);
        Assert.True(await verifier.VerifyExecutionDispositionAsync(filled, filledRow.EventVersion, default));
        Assert.True(await verifier.VerifyExecutionDispositionAsync(filled, filledRow.EventVersion, default));
        Assert.DoesNotContain(unavailablePosition.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(ITradeDbContext.GetStrategyPositionAsync));
        await Assert.ThrowsAsync<InvalidDataException>(() => verifier.VerifyExecutionDispositionAsync(filled with {
            OrderExecutionDefinition = filled.OrderExecutionDefinition with { Order = filled.OrderExecutionDefinition.Order with { MaximumLoss = 1 } }
        }, filledRow.EventVersion, default));
        factory.TradeDb.Returns(tradeDb);
        foreach (var id in new long[] { 5007, 5013, 5017, 5019, 5020 })
        {
            var row = await sourceDb.GetEventLogByEventIdAsync(id) ?? throw new InvalidDataException("Original closing source missing.");
            var source = Assert.IsType<OrderExecutionChangedEvent>(row.ToDomainEvent());
            Assert.True(await verifier.VerifyExecutionDispositionAsync(source, id, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => verifier.VerifyExecutionDispositionAsync(source with {
                OrderExecutionDefinition = source.OrderExecutionDefinition with { TargetPositionId = null }
            }, id, default));
        }
        var after = await Fingerprint();
        Assert.Equal(before, after); Assert.Equal(ledgerBefore, await File.ReadAllBytesAsync(ledgerPath));
        Assert.Equal(executionBefore, await File.ReadAllBytesAsync(executionPath));
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_PRESERVED_DISPOSITION_REPORT")!, JsonSerializer.Serialize(new
        {
            Scope = "ReadOnlyDispositionAuthentication_OriginalPublicRunRemainsFailed_NoReceiptWrites",
            RunId = "2130f014-e11c-5021-6616-08e73b6cdf0d", ActualFilledOpening = 4467,
            PositionCreationDeliberatelyUnavailable = true, AuthenticatedClosingSources = new long[] { 5007, 5013, 5017, 5019, 5020 },
            ChangedAcceptedOrderRejected = true, ChangedClosingTargetsRejected = true,
            DatabaseSha256 = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before))),
            BeforeAfterDatabaseEqual = true, BeforeAfterLedgerEqual = true, BeforeAfterOriginalFailedStatusEqual = true,
            ActorProcessing = false, DatabaseWrites = false, OriginalRunStatus = "Failed"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
