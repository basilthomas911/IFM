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
public sealed class PreservedPositionOutboxRevalidationTests
{
    sealed class PreservedFactAttribute : FactAttribute
    {
        public PreservedFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_PRESERVED_POSITION_INVOCATION") is not { Length: > 0 })
                Skip = "Requires explicit joined preserved Backtesting run, never Development.";
        }
    }

    [PreservedFact, Trait("Category", "SelfContained")]
    public async Task Fixed_serializer_preserves_original_position_and_exact_committed_proof_without_any_writes()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        using var invocation = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("IFM_PRESERVED_POSITION_INVOCATION")!));
        var mutable = invocation.RootElement.GetProperty("MutableDirectory").GetString()!;
        var ledgerPath = Path.Combine(mutable, "emulator-ledger.json");
        var executionPath = Path.Combine(mutable, "worker-execution.json");
        var executionBefore = await File.ReadAllBytesAsync(executionPath);
        using var terminal = JsonDocument.Parse(executionBefore);
        Assert.Equal("Failed", terminal.RootElement.GetProperty("Status").GetString());
        Assert.True(terminal.RootElement.GetProperty("Shutdown").GetProperty("Complete").GetBoolean());
        var ledgerBefore = await File.ReadAllBytesAsync(ledgerPath);
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_PRESERVED_POSITION_CONNECTION")!);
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
                  'PositionSource',(SELECT encode(eventpayload,'base64') FROM event_log WHERE eventversion=4484),
                  'OrderMarker',(SELECT encode(eventpayload,'base64') FROM event_log WHERE eventversion=4491),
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
        var row = await sourceDb.GetEventLogByEventIdAsync(4484) ?? throw new InvalidDataException("Original source missing.");
        var source = EventLogMessagePackCodec.Shared.Deserialize<FuturesPositionChangedEvent>(4484, row.EventData);
        Assert.Equal(Guid.Parse("905d0c25-60e6-75eb-6d4f-7ac58bdad68a"), source.Id);
        Assert.Equal(1, row.StreamVersion); Assert.NotNull(row.Origin);
        MessageOrigins.Restore(source, row.Origin);
        var sourceBefore = EventLogMessagePackCodec.Shared.Serialize(source);
        var originBefore = MessageOrigins.Get(source);
        var markerRow = await sourceDb.GetEventLogByEventIdAsync(4491) ?? throw new InvalidDataException("Original marker missing.");
        var marker = EventLogMessagePackCodec.Shared.Deserialize<OrderSubscriptionOwnershipTransferredEvent>(4491, markerRow.EventData);
        Assert.Equal(4484, marker.Proof.CanonicalEventLogId); Assert.Equal(source.Id, marker.Proof.CanonicalEventId);
        var verifiedBefore = await verifier.VerifyAsync(marker.Proof, true);
        var identity = new EventProjectorEffectIdentity("FuturesPositionEventProjector", 4484, EventProjectorEffectKind.ProcessingPublication);
        var serializer = typeof(ConventionalEventProjector<>).Assembly.GetType("TomasAI.IFM.Application.EventProjector.EventProjectorOutboxSerializer", true)!;
        var serialize = serializer.GetMethod("Serialize", BindingFlags.Static | BindingFlags.Public)!;
        EventProjectorOutboxMessage Call() => (EventProjectorOutboxMessage)serialize.Invoke(null, [source, identity])!;
        var first = Call(); var second = Call();
        Assert.Equal(first.EventPayload, second.EventPayload); Assert.Equal(first.Origin, second.Origin);
        Assert.Equal(sourceBefore, EventLogMessagePackCodec.Shared.Serialize(source)); Assert.Equal(originBefore, MessageOrigins.Get(source));
        Assert.NotEqual(originBefore!.ReplayMessageId, first.Origin!.ReplayMessageId);
        Assert.Equal(originBefore.ReplayMessageId, first.Origin.CausationId); Assert.Equal(originBefore.ReplayFrameId, first.Origin.ReplayFrameId);
        var decode = serializer.GetMethod("Deserialize", BindingFlags.Static | BindingFlags.Public)!;
        var outbound = Assert.IsType<FuturesPositionChangedEvent>(decode.Invoke(null, [first.EventTypeName, first.EventPayload]));
        Assert.Equal(source.Id, outbound.Id); Assert.Equal(marker.Proof, marker.Proof with { CanonicalEventId = outbound.Id });
        Assert.Equal(verifiedBefore.Id, (await verifier.VerifyAsync(marker.Proof, true)).Id);
        var after = await Fingerprint();
        Assert.Equal(before, after); Assert.Equal(ledgerBefore, await File.ReadAllBytesAsync(ledgerPath));
        Assert.Equal(executionBefore, await File.ReadAllBytesAsync(executionPath));
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_PRESERVED_POSITION_REPORT")!, JsonSerializer.Serialize(new
        {
            Scope = "ReadOnlyRevalidation_OriginalPublicRunRemainsFailed_NotRetroactiveTradingPass", RunId = "7805a2b0-254a-699c-7024-379b5aa3f3b3",
            OriginalSourceEventLogId = 4484, OriginalSourceId = source.Id, OriginalSourceOrigin = originBefore,
            OutboundOrigin = first.Origin, StableTwoSerializations = true, ExactCommittedOwnershipProofValid = true,
            BeforeSourceSha256 = Convert.ToHexString(SHA256.HashData(sourceBefore)), AfterSourceSha256 = Convert.ToHexString(SHA256.HashData(EventLogMessagePackCodec.Shared.Serialize(source))),
            BeforeDatabaseSha256 = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before))), AfterDatabaseSha256 = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(after))),
            BeforeLedgerSha256 = Convert.ToHexString(SHA256.HashData(ledgerBefore)), AfterLedgerSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(ledgerPath))),
            ActorProcessing = false, DatabaseWrites = false, OriginalRunStatus = "Failed"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
