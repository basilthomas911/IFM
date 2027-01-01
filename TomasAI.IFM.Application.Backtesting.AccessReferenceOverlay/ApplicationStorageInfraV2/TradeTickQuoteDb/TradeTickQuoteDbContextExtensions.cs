using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Storage.Postgres;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Cassandra;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

using System.Runtime.CompilerServices;
using Cassandra;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;

using Cassandra;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage.ScyllaDb;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;


using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;

using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb;

/// <summary>Scylla ingestion bindings, partition-safe batching and provider buffer ownership.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S2325", Justification = "C# 14 context extension API keeps the context receiver.")]
internal static class TradeTickQuoteDbContextExtensions
{
    extension(TradeTickQuoteDbContext context)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserve the established storage context contract, including public named arguments and default values used by callers.")]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserve the established storage context contract, including public named arguments and default values used by callers.")]
        internal Task InsertTickTradeDataAsyncCore(FuturesTickTradeDataInsertedEvent e)
        {
            var id = e.TickDataId;
            var data = e.TradeData;
        var preparedParameters1 = new InsertTickTradeData([(sbyte)e.AssetTypeId, id.ContractId, id.ValueDate, TimeOnly.FromDateTime(id.TimestampUtc), id.SequenceId, id.TimestampUtc, id.TimestampUtc.Ticks, (short)e.SchemaVersion, e.Dataset, e.DefinitionDate, (int)e.PublisherId, (long)e.InstrumentId, e.Id, e.EventId, e.CommandId, e.AggregateId, e.EventSource, e.ReceivedOn, (long)data.SourceSequence, data.EventTimestampNanoseconds, data.ReceiveTimestampNanoseconds, (short)data.HeaderFlags, data.PriceRaw, data.Price, (long)data.Size, (short)data.Action, (short)data.Side, (short)data.DbnFlags]);
            return context.Use($"{nameof(TradeTickQuoteDbSql)}.{nameof(TradeTickQuoteDbSql.InsertTickTradeData)}", TradeTickQuoteDbSql.InsertTickTradeData)
            .SetParameters(preparedParameters1)
            .ExecuteCommandAsync();
        }

        /// <summary>Writes a bounded quote segment as one native CQL nested-UDT-list value.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "InsertTickQuoteData transfers the encoded value through IScyllaOwnedBindValues.BindLifetime; the Scylla executor disposes it after binding/execution, including failure.")]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserve the established storage context contract, including public named arguments and default values used by callers.")]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserve the established storage context contract, including public named arguments and default values used by callers.")]
        internal Task InsertTickQuoteDataAsyncCore(FuturesTickQuoteDataInsertedEvent e)
        {
            var preparedParameters = e.CreateQuoteParameters();
            return context.Use($"{nameof(TradeTickQuoteDbSql)}.{nameof(TradeTickQuoteDbSql.InsertTickQuoteData)}", TradeTickQuoteDbSql.InsertTickQuoteData)
            .SetParameters(preparedParameters)
            .ExecuteCommandAsync();
        }

        internal Task InsertFuturesTickDataAsyncCore(FuturesTickDataV2ReadModel value)
        {
            return context.InsertFuturesTickDataAsync(new[] { value });
        }

        internal async Task InsertFuturesTickDataAsyncCore(ICollection<FuturesTickDataV2ReadModel> values)
        {
            foreach (var partition in values.GroupBy(row => (row.ContractId, row.ValueDate)))
            {
                foreach (var batch in partition.Chunk(24))
                {
                    List<object> commands = [context.Use(nameof(TradeTickQuoteDbSql.InsertFuturesTickData), TradeTickQuoteDbSql.InsertFuturesTickData)
            .SetParameters(batch.Select(row => new InsertFuturesTickData(row.ContractId, row.ValueDate, row.TickId, row.TickTime, row.Price, row.Size)))
            .QueueCommand(),
                context.Use(nameof(TradeTickQuoteDbSql.InsertFuturesTickDataByTime), TradeTickQuoteDbSql.InsertFuturesTickDataByTime)
            .SetParameters(batch.Select(row => new InsertFuturesTickDataByTime(row.ContractId, row.ValueDate, row.TickTime, row.TickId, row.Price, row.Size)))
            .QueueCommand()];
                    await context.ExecuteQueuedCommandsAsync(commands, useTransaction: true)
            .ConfigureAwait(false);
                }
            }
        }

        internal Task InsertFuturesOptionTickDataAsyncCore(FuturesOptionTickDataV2ReadModel value)
        {
            return context.InsertFuturesOptionTickDataAsync(new[] { value });
        }

        internal Task InsertFuturesOptionTickDataAsyncCore(ICollection<FuturesOptionTickDataV2ReadModel> values)
        {
            return context.Use(nameof(TradeTickQuoteDbSql.InsertFuturesOptionTickData), TradeTickQuoteDbSql.InsertFuturesOptionTickData)
            .SetParameters(values.Select(row => new InsertFuturesOptionTickData(row.ContractId, row.ValueDate, row.TickId, row.TickTime, row.OptionPrice, row.BidPrice, row.AskPrice, row.BidSize, row.AskSize, row.ImpliedVolatility, row.UnderlyingPrice, row.Delta, row.Gamma, row.Vega, row.Theta, row.Rho)))
            .ExecuteCommandAsync();
        }


    }
}

internal sealed class TickQuoteScyllaBindValue(FuturesTickQuoteDataSegment segment)
    : ScyllaTickQuoteBindValue(() =>
    {
        var owner = TickQuoteBufferEncoder.EncodePooled(segment);
        return (owner.Buffer, owner);
    });



/// <summary>Retries only idempotent raw-tick upserts after a server write timeout; identities and evidence are never regenerated.</summary>
internal static class ScyllaTickWriteRetry
{
    /// <summary>Recreates each attempt's provider bindings and preserves the final failure after three attempts.</summary>
    internal static async Task ExecuteAsync(Func<Task> write, Func<TimeSpan, Task>? delay = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { await write()
            .ConfigureAwait(false); return; }
            catch (Exception error) when (attempt < 2 && IsServerWriteTimeout(error))
            {
                await (delay ?? Task.Delay)(TimeSpan.FromMilliseconds(attempt == 0 ? 100 : 400))
            .ConfigureAwait(false);
            }
        }
    }

    static bool IsServerWriteTimeout(Exception error)
    {
        while (error.InnerException is { } inner) error = inner;
        return error is WriteTimeoutException;
    }

    extension(FuturesTickQuoteDataInsertedEvent quote)
    {
        /// <summary>Prepares the raw Scylla quote insert in CQL column order and transfers UDT buffer ownership.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "The binding owns the encoded quote until execution or explicit disposal.")]
        internal InsertTickQuoteData CreateQuoteParameters()
        {
            var id = quote.TickDataId;
            var encoded = new TickQuoteScyllaBindValue(quote.QuoteData);
            return new(
                [(sbyte)quote.AssetTypeId, id.ContractId, id.ValueDate, TimeOnly.FromDateTime(id.TimestampUtc),
                    id.SequenceId, id.TimestampUtc, id.TimestampUtc.Ticks, (short)quote.SchemaVersion, quote.Dataset,
                    quote.DefinitionDate, (int)quote.PublisherId, (long)quote.InstrumentId, quote.Id, quote.EventId,
                    quote.CommandId, quote.AggregateId, quote.EventSource, quote.ReceivedOn, (short)quote.EmissionReason,
                    (short)quote.QuoteCount, encoded],
                encoded);
        }
    }

}

/// <summary>Bounded same-partition unlogged row batches. All keys and causation come from the durable original payload.</summary>
public sealed class RawFuturesRowBatchStore
{
    static readonly ConditionalWeakTable<ISession, Task<RawFuturesRowBatchStore>> Stores = new();
    readonly ISession session;
    readonly PreparedStatement trade, quote;
    RawFuturesRowBatchStore(ISession session, PreparedStatement trade, PreparedStatement quote)
    { this.session = session; this.trade = trade; this.quote = quote; }
    public static async Task<RawFuturesRowBatchStore> GetAsync(ISession session)
    {
        try { return await Stores.GetValue(session, PrepareAsync)
            .ConfigureAwait(false); }
        catch { Stores.Remove(session); throw; }
    }
    public static async Task<RawFuturesRowBatchStore> PrepareAsync(ISession session) => new(session,
        await NormalEffectAccess.RunAsync("unsupported-cql","postgres://forbidden-cql","write",()=>session.PrepareAsync(TradeTickQuoteDbSql.InsertTickTradeData))
            .ConfigureAwait(false),
        await NormalEffectAccess.RunAsync("unsupported-cql","postgres://forbidden-cql","write",()=>session.PrepareAsync(TradeTickQuoteDbSql.InsertTickQuoteData))
            .ConfigureAwait(false));
    static LocalDate Date(DateOnly date) => new(date.Year, date.Month, date.Day);
    // Match the existing TimeOnly provider's millisecond clustering key. Original
    // 100 ns observation ticks and exchange nanoseconds remain in their own columns.
    static LocalTime Time(DateTime at) => new(at.TimeOfDay.Ticks / TimeSpan.TicksPerMillisecond * 1_000_000);
    static object[] Common(FuturesTickTradeDataChangedEvent e)
    {
        var id = e.TickDataId; var d = e.TradeData;
        return [(sbyte)e.AssetTypeId, id.ContractId, Date(id.ValueDate), Time(id.TimestampUtc), id.SequenceId,
            id.TimestampUtc, id.TimestampUtc.Ticks, (short)e.SchemaVersion, e.Dataset, Date(e.DefinitionDate), (int)e.PublisherId,
            (long)e.InstrumentId, e.Id, e.EventId, e.CommandId, e.AggregateId, e.EventSource, e.ReceivedOn,
            (long)d.SourceSequence, d.EventTimestampNanoseconds, d.ReceiveTimestampNanoseconds, (short)d.HeaderFlags,
            d.PriceRaw, d.Price, (long)d.Size, (short)d.Action, (short)d.Side, (short)d.DbnFlags];
    }
    public Task WriteAsync(RawFuturesStorageBatch batch, CancellationToken token = default) => WriteCoreAsync(batch, true, token);
    internal Task WriteIndividuallyAsync(RawFuturesStorageBatch batch, CancellationToken token = default) => WriteCoreAsync(batch, false, token);
    async Task WriteCoreAsync(RawFuturesStorageBatch batch, bool grouped, CancellationToken token)
    {
        if (batch.SourceEpoch == Guid.Empty || batch.Records.Length is < 1 or > RawFuturesStorageBatch.MaximumCount)
            throw new InvalidDataException("Invalid durable raw storage batch.");
        var groups = new Dictionary<(string Table, AssetTypeId Asset, string Contract), BatchStatement>();
        var owners = new List<IDisposable>();
        var ordered = new List<BoundStatement>(batch.Records.Length);
        try
        {
            long previous = batch.Records[0].Ordinal - 1;
            foreach (var record in batch.Records)
            {
                token.ThrowIfCancellationRequested();
                if (record.Ordinal != previous + 1 || record.Payload.Length > 16_384) throw new InvalidDataException("Raw storage ordinal gap or oversized payload.");
                previous = record.Ordinal;
                BoundStatement command; (string, AssetTypeId, string) key;
                if (record.Kind == 1)
                {
                    var e = MessagePackSerializer.Deserialize<FuturesTickTradeDataChangedEvent>(record.Payload, cancellationToken: token);
                    if (e.AssetTypeId != AssetTypeId.Futures || e.OptionMarketPriceObservation is not null) throw new InvalidDataException("Raw source is not a futures execution.");
                    command = trade.Bind(Common(e)); key = ("trade", e.AssetTypeId, e.TickDataId.ContractId);
                }
                else if (record.Kind == 2)
                {
                    var e = MessagePackSerializer.Deserialize<FuturesTickQuoteDataChangedEvent>(record.Payload, cancellationToken: token);
                    owners.Add(e.QuoteData);
                    if (e.AssetTypeId != AssetTypeId.Futures || e.QuoteCount == 0) throw new InvalidDataException("Invalid raw futures quote.");
                    var encoded = new TickQuoteScyllaBindValue(e.QuoteData); owners.Add(encoded);
                    var value = encoded.Resolve(session, quote); var id = e.TickDataId;
                    command = quote.Bind((sbyte)e.AssetTypeId, id.ContractId, Date(id.ValueDate), Time(id.TimestampUtc),
                        id.SequenceId, id.TimestampUtc, id.TimestampUtc.Ticks, (short)e.SchemaVersion, e.Dataset, Date(e.DefinitionDate),
                        (int)e.PublisherId, (long)e.InstrumentId, e.Id, e.EventId, e.CommandId, e.AggregateId, e.EventSource, e.ReceivedOn,
                        (short)e.EmissionReason, (short)e.QuoteCount, value);
                    key = ("quote", e.AssetTypeId, id.ContractId);
                }
                else throw new InvalidDataException("Unknown raw source record kind.");
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new BatchStatement().SetBatchType(BatchType.Unlogged));
                group.Add(command);
                ordered.Add(command);
            }
            var commands = grouped ? groups.Values.Cast<IStatement>() : ordered.Cast<IStatement>();
            foreach (var group in commands)
            {
                token.ThrowIfCancellationRequested();
                // Join actual driver completion before returning pooled quote buffers, even if cancelled.
                using var result = await session.ExecuteAsync(group)
            .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
        }
        finally { foreach (var owner in owners) owner.Dispose(); }
    }
}

/// <summary>Prepared immutable chunk writes and exact source-time reads. Does not own its shared session.</summary>
public sealed class TradeBatchScyllaStore
{
    readonly ISession session;
    readonly PreparedStatement manifest, getManifest, insert, getChunk, range;
    TradeBatchScyllaStore(ISession session, PreparedStatement[] statements)
    { this.session = session; manifest = statements[0]; getManifest = statements[1]; insert = statements[2]; getChunk = statements[3]; range = statements[4]; }
    public static async Task<TradeBatchScyllaStore> PrepareAsync(ISession session)
    {
        var statements = new List<PreparedStatement>();
        foreach (var sql in new[] { TradeTickQuoteDbSql.TradeBatchInsertManifest, TradeTickQuoteDbSql.TradeBatchReadManifest,
                     TradeTickQuoteDbSql.TradeBatchInsertChunk, TradeTickQuoteDbSql.TradeBatchReadChunk, TradeTickQuoteDbSql.TradeBatchReadRange })
            statements.Add(await NormalEffectAccess.RunAsync("unsupported-cql","postgres://forbidden-cql","write",()=>session.PrepareAsync(sql))
            .ConfigureAwait(false));
        ValidateMarker(session, statements[2]);
        return new(session, statements.ToArray());
    }
    static void ValidateMarker(ISession session, PreparedStatement statement)
    {
        var columns = statement.Variables.Columns;
        if (session.BinaryProtocolVersion < 3 || columns.Length != 18 || columns[17].Name != "trade_data"
            || columns[17].TypeCode != ColumnTypeCode.List || columns[17].TypeInfo is not ListColumnInfo list
            || list.ValueTypeCode != ColumnTypeCode.Udt || list.ValueTypeInfo is not UdtColumnInfo udt
            || udt.Name != session.Keyspace + ".tick_trade_item")
            throw new InvalidDataException("Prepared raw trade list does not match its binary codec.");
        (string Name, ColumnTypeCode Type)[] expected =
        [
            ("source_sequence", ColumnTypeCode.Bigint), ("event_ns", ColumnTypeCode.Bigint), ("receive_ns", ColumnTypeCode.Bigint),
            ("header_flags", ColumnTypeCode.SmallInt), ("price_raw", ColumnTypeCode.Bigint), ("price", ColumnTypeCode.Decimal),
            ("size", ColumnTypeCode.Bigint), ("action", ColumnTypeCode.SmallInt), ("side", ColumnTypeCode.SmallInt),
            ("dbn_flags", ColumnTypeCode.SmallInt), ("sequence_id", ColumnTypeCode.Bigint), ("aggregation_ticks", ColumnTypeCode.Bigint),
            ("event_id", ColumnTypeCode.Uuid), ("command_id", ColumnTypeCode.Uuid), ("event_log_id", ColumnTypeCode.Bigint),
            ("aggregate_id", ColumnTypeCode.Varchar), ("event_source", ColumnTypeCode.Varchar), ("received_ticks", ColumnTypeCode.Bigint),
            ("acceptance_ordinal", ColumnTypeCode.Bigint)
        ];
        if (udt.Fields.Count != expected.Length) throw new InvalidDataException("Unexpected raw trade UDT field count.");
        for (var index = 0; index < expected.Length; index++)
            if (udt.Fields[index].Name != expected[index].Name || udt.Fields[index].TypeCode != expected[index].Type)
                throw new InvalidDataException($"Raw trade UDT field {index} does not match its binary codec.");
    }
    static LocalDate Date(DateOnly date) => new(date.Year, date.Month, date.Day);
    static long Second(in TradeStorageRecord record) => record.Trade.EventTimestampNanoseconds / 1_000_000_000;
    static int End(TradeStorageSegment records, int start)
    {
        var end = start + 1; var second = Second(records.Items[start]);
        while (end < records.Count && Second(records.Items[end]) == second) end++;
        return end;
    }
    public async Task WriteAsync(TradeStorageBatch batch, CancellationToken token = default)
    {
        if (batch.Version != TradeStorageBatch.CurrentVersion || batch.BatchId == Guid.Empty || batch.SourceEpoch == Guid.Empty
            || string.IsNullOrWhiteSpace(batch.ContractId) || string.IsNullOrWhiteSpace(batch.Dataset)
            || batch.Records.Count is < 1 or > TradeStorageSegment.MaximumCount)
            throw new InvalidDataException("Invalid raw-trade batch identity.");
        using var binary = new TradeBatchBinaryBuffer();
        MessagePackSerializer.Serialize(binary, batch, cancellationToken: token);
        var hash = SHA256.HashData(binary.WrittenSpan);
        var chunks = 0;
        for (var start = 0; start < batch.Records.Count; start = End(batch.Records, start)) chunks++;
        using (var result = await ExecuteAsync(manifest.Bind((sbyte)batch.AssetType, batch.ContractId, Date(batch.ValueDate),
                   batch.BatchId, hash, chunks, batch.Dataset, Date(batch.DefinitionDate), (int)batch.PublisherId,
                   (long)batch.InstrumentId, batch.SourceEpoch), token)
            .ConfigureAwait(false))
        {
            if (!result.Single().GetValue<bool>("[applied]"))
            {
                using var existing = await ExecuteAsync(getManifest.Bind((sbyte)batch.AssetType, batch.ContractId, Date(batch.ValueDate), batch.BatchId), token)
            .ConfigureAwait(false);
                var row = existing.Single();
                if (!hash.AsSpan().SequenceEqual(row.GetValue<byte[]>("content_hash")) || row.GetValue<int>("chunk_count") != chunks)
                    throw new InvalidDataException("Trade batch identity conflicts with its persisted manifest.");
            }
        }
        var chunkIndex = 0;
        for (var start = 0; start < batch.Records.Count;)
        {
            var end = End(batch.Records, start);
            // Borrow the segment while its transport owner remains alive for the whole write.
            var records = batch.Records.Slice(start, end - start);
            using var encoded = TickTradeBufferEncoder.EncodePooled(records);
            var second = Second(records.Items[0]);
            var hour = checked((int)(second / 3600));
            var chunkId = ChunkId(batch.BatchId, chunkIndex);
            var firstNs = records.Items[0].Trade.EventTimestampNanoseconds;
            var lastNs = records.Items[^1].Trade.EventTimestampNanoseconds;
            foreach (var record in records.Items)
            {
                firstNs = Math.Min(firstNs, record.Trade.EventTimestampNanoseconds);
                lastNs = Math.Max(lastNs, record.Trade.EventTimestampNanoseconds);
            }
            var command = insert.Bind((sbyte)batch.AssetType, batch.ContractId, Date(batch.ValueDate), hour, second, chunkId,
                batch.BatchId, chunkIndex, hash, records.Count, firstNs, lastNs, batch.Dataset, Date(batch.DefinitionDate),
                (int)batch.PublisherId, (long)batch.InstrumentId, batch.SourceEpoch, encoded.Buffer);
            using var applied = await ExecuteAsync(command, token)
            .ConfigureAwait(false);
            if (!applied.Single().GetValue<bool>("[applied]"))
            {
                using var existing = await ExecuteAsync(getChunk.Bind((sbyte)batch.AssetType, batch.ContractId, Date(batch.ValueDate), hour, second, chunkId), token)
            .ConfigureAwait(false);
                if (!hash.AsSpan().SequenceEqual(existing.Single().GetValue<byte[]>("content_hash")))
                    throw new InvalidDataException("Trade chunk conflicts with its persisted manifest.");
            }
            start = end; chunkIndex++;
        }
    }

    // Cancellation cannot release encoded buffers while the driver can still reference them.
    async Task<RowSet> ExecuteAsync(IStatement command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = await session.ExecuteAsync(command)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result;
    }
    static Guid ChunkId(Guid batchId, int index)
    {
        Span<byte> identity = stackalloc byte[20]; batchId.TryWriteBytes(identity);
        BinaryPrimitives.WriteInt32BigEndian(identity[16..], index);
        Span<byte> digest = stackalloc byte[32]; SHA256.HashData(identity, digest);
        return new Guid(digest[..16]);
    }

    /// <summary>Returns original records in an absolute half-open nanosecond range, preserving acceptance order within each epoch.</summary>
    public async Task<IReadOnlyList<TradeStorageRecord>> ReadAsync(AssetTypeId asset, string contract, DateOnly valueDate,
        long fromNanoseconds, long untilNanoseconds, CancellationToken token = default)
    {
        if (untilNanoseconds <= fromNanoseconds) return [];
        var values = new List<TradeStorageRecord>();
        var firstHour = checked((int)(fromNanoseconds / 3_600_000_000_000));
        var lastHour = checked((int)((untilNanoseconds - 1) / 3_600_000_000_000));
        if (lastHour - firstHour > 24) throw new ArgumentOutOfRangeException(nameof(untilNanoseconds));
        for (var hour = firstHour; hour <= lastHour; hour++)
        {
            var command = range.Bind((sbyte)asset, contract, Date(valueDate), hour,
                fromNanoseconds / 1_000_000_000, (untilNanoseconds - 1) / 1_000_000_000).SetPageSize(1);
            using var rows = await ExecuteAsync(command, token)
            .ConfigureAwait(false);
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var items = row.GetValue<IEnumerable<byte[]>>("trade_data");
                var count = row.GetValue<int>("record_count");
                var decodedCount = 0;
                foreach (var item in items)
                {
                    var value = TickTradeBufferEncoder.DecodeItem(item);
                    decodedCount++;
                    if (value.Trade.EventTimestampNanoseconds >= fromNanoseconds && value.Trade.EventTimestampNanoseconds < untilNanoseconds)
                        values.Add(value);
                }
                if (decodedCount != count) throw new InvalidDataException("Trade chunk count mismatch.");
            }
        }
        values.Sort(static (left, right) =>
        {
            var time = left.Trade.EventTimestampNanoseconds.CompareTo(right.Trade.EventTimestampNanoseconds);
            return time != 0 ? time : left.AcceptanceOrdinal.CompareTo(right.AcceptanceOrdinal);
        });
        return values;
    }
}
