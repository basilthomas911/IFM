using System.Buffers.Binary;
using Cassandra;
using Cassandra.Serialization;

namespace TomasAI.IFM.Storage.Migrations.RawTrades;

/// <summary>Offline, restartable copy to canonical table names. Original tables and every source byte are retained.</summary>
public static class RawTradeSchemaMigration
{
    public sealed record Result(long Manifests, long Chunks);

    /// <summary>Copies immutable rows only after writers have been stopped; verifies every column and final row counts.</summary>
    public static async Task<Result> CopyAsync(ISession session, bool writersStopped, CancellationToken token = default)
    {
        if (!writersStopped) throw new InvalidOperationException("Stop and fence raw-trade writers before migrating their history.");
        var manifests = await CopyTableAsync(session, "tick_trade_batch_manifest", ["asset_type_id", "contract_id", "value_date", "batch_id"], token);
        var chunks = await CopyTableAsync(session, "tick_trade_batch_data", ["asset_type_id", "contract_id", "value_date", "utc_hour", "event_second", "chunk_id"], token);
        return new(manifests, chunks);
    }

    static async Task<long> CopyTableAsync(ISession session, string table, string[] keys, CancellationToken token)
    {
        var legacy = table + "_v1";
        using var exists = await session.ExecuteAsync(new SimpleStatement(
            "SELECT table_name FROM system_schema.tables WHERE keyspace_name=? AND table_name=?;", session.Keyspace, legacy));
        if (!exists.Any()) return 0;
        string[] columns = table.EndsWith("manifest", StringComparison.Ordinal)
            ? ["asset_type_id", "contract_id", "value_date", "batch_id", "content_hash", "chunk_count", "dataset", "definition_date", "publisher_id", "instrument_id", "source_epoch"]
            : ["asset_type_id", "contract_id", "value_date", "utc_hour", "event_second", "chunk_id", "batch_id", "chunk_index", "content_hash", "record_count", "min_event_ns", "max_event_ns", "dataset", "definition_date", "publisher_id", "instrument_id", "source_epoch", "trade_data"];
        using var source = await session.ExecuteAsync(new SimpleStatement($"SELECT {string.Join(',', columns)} FROM {legacy};").SetPageSize(128));
        using var targetShape = await session.ExecuteAsync(new SimpleStatement($"SELECT {string.Join(',', columns)} FROM {table} LIMIT 1;"));
        // Result metadata avoids the driver's legacy table-options parser, which cannot decode nullable Scylla options.
        foreach (var column in source.Columns)
        {
            var targetColumn = targetShape.Columns.SingleOrDefault(candidate => candidate.Name == column.Name);
            if (targetColumn is null || targetColumn.TypeCode != column.TypeCode)
                throw new InvalidDataException("Canonical raw history has a different column contract: " + column.Name);
            if (column.Name == "trade_data")
            {
                var oldItem = ((ListColumnInfo)column.TypeInfo).ValueTypeInfo as UdtColumnInfo;
                var newItem = ((ListColumnInfo)targetColumn.TypeInfo).ValueTypeInfo as UdtColumnInfo;
                if (oldItem is null || newItem is null || oldItem.Fields.Count != newItem.Fields.Count
                    || oldItem.Fields.Zip(newItem.Fields).Any(pair => pair.First.Name != pair.Second.Name || pair.First.TypeCode != pair.Second.TypeCode))
                    throw new InvalidDataException("Canonical raw trade item fields differ from the original byte contract.");
            }
        }
        var insert = await session.PrepareAsync($"INSERT INTO {table} ({string.Join(',', columns)}) VALUES ({string.Join(',', columns.Select(_ => "?"))}) IF NOT EXISTS;");
        var select = await session.PrepareAsync($"SELECT {string.Join(',', columns)} FROM {table} WHERE {string.Join(" AND ", keys.Select(key => key + "=?"))};");
        long copied = 0;
        foreach (var row in source)
        {
            token.ThrowIfCancellationRequested();
            var values = columns.Select(column => Value(row, column)).ToArray();
            var bindings = values.Select((value, index) => columns[index] == "trade_data" ? EncodeList((byte[][])value!) : value).ToArray();
            using (await session.ExecuteAsync(insert.Bind(bindings))) { }
            using var saved = await session.ExecuteAsync(select.Bind(keys.Select(key => Value(row, key)).ToArray()));
            var stored = saved.Single();
            for (var index = 0; index < columns.Length; index++)
                if (!Equivalent(values[index], Value(stored, columns[index])))
                    throw new InvalidDataException($"Canonical raw history conflicts with {legacy}, column {columns[index]}; both histories are retained.");
            copied++;
        }
        using var oldCount = await session.ExecuteAsync(new SimpleStatement($"SELECT count(*) FROM {legacy};"));
        using var newCount = await session.ExecuteAsync(new SimpleStatement($"SELECT count(*) FROM {table};"));
        if (oldCount.Single().GetValue<long>(0) != copied || newCount.Single().GetValue<long>(0) != copied)
            throw new InvalidDataException("Raw history counts changed or the target has extra rows; keep writers stopped and reconcile before promotion.");
        return copied;
    }

    static object? Value(Row row, string name) => name == "trade_data"
        ? row.GetValue<IEnumerable<byte[]>>(name).Select(item => item.ToArray()).ToArray()
        : row.GetValue<object>(name);

    static bool Equivalent(object? left, object? right) => (left, right) switch
    {
        (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
        (byte[][] a, byte[][] b) => a.Length == b.Length && a.Zip(b).All(pair => pair.First.AsSpan().SequenceEqual(pair.Second)),
        _ => Equals(left, right)
    };

    static byte[] EncodeList(byte[][] items)
    {
        var bytes = new byte[checked(4 + items.Sum(item => checked(4 + item.Length)))];
        BinaryPrimitives.WriteInt32BigEndian(bytes, items.Length);
        var offset = 4;
        foreach (var item in items)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), item.Length);
            item.CopyTo(bytes, offset + 4);
            offset += 4 + item.Length;
        }
        return bytes;
    }
}

/// <summary>Migration-only decoding of both physical UDT names; the production reader accepts only the canonical name.</summary>
public sealed class MigrationTradeUdtSerializer : UdtSerializer
{
    public override object Deserialize(ushort protocolVersion, byte[] buffer, int offset, int length, IColumnInfo typeInfo)
        => typeInfo is UdtColumnInfo udt && (udt.Name.EndsWith(".tick_trade_item", StringComparison.Ordinal)
            || udt.Name.EndsWith(".tick_trade_item_v1", StringComparison.Ordinal))
            ? buffer.AsSpan(offset, length).ToArray()
            : base.Deserialize(protocolVersion, buffer, offset, length, typeInfo);
}
