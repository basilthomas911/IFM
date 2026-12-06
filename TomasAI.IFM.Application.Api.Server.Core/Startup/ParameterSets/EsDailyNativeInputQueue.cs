using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Infrastructure-only outbox of original frozen inputs. Business authority remains in actor event streams.</summary>
public sealed class EsDailyNativeInputQueue(string directory) : IAsyncDisposable
{
    public sealed record Lease(FuturesItiInputWal.Position Position, GenerateFuturesItiSignalCommand[] Sources);
    public sealed record Capture(long Ordinal, Guid Identity, string PayloadHash);
    readonly SemaphoreSlim serial = new(1, 1);
    readonly Dictionary<string, Capture> captured = new(StringComparer.Ordinal);
    FuturesItiInputWal? wal;
    FuturesItiInputWal.Position acknowledged;
    bool disposed;
    Lease? pendingLease;

    async Task OpenAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (wal is not null) return;
        var opening = new FuturesItiInputWal(directory, 1024 * 1024, 1024L * 1024 * 1024);
        try
        {
            var restored = new Dictionary<string, Capture>(StringComparer.Ordinal);
            var checkpoint = Path.Combine(directory, "consumer-checkpoint.json");
            var restoredAcknowledged = File.Exists(checkpoint)
                ? JsonSerializer.Deserialize<FuturesItiInputWal.Position>(File.ReadAllText(checkpoint)) : default;
            var capture = Path.Combine(directory, "capture-checkpoint.json");
            if (File.Exists(capture))
                foreach (var row in JsonSerializer.Deserialize<Dictionary<string, Capture>>(File.ReadAllText(capture))!) restored.Add(row.Key, row.Value);
            // An append can commit immediately before a crash interrupts the capture
            // checkpoint. Reconstruct that infrastructure cursor from authentic WAL.
            await foreach (var row in opening.ReplayAsync(token).ConfigureAwait(false))
                foreach (var payload in MessagePackSerializer.Deserialize<byte[][]>(row.Payload))
                {
                    var command = FuturesItiJournalEnvelope.Decode(payload, 0); var owner = Owner(command);
                    if (!restored.TryGetValue(owner, out var prior) || command.SourceCursor!.Ordinal > prior.Ordinal)
                        restored[owner] = new(command.SourceCursor!.Ordinal, command.CommandId, Hash(payload));
                }
            Save("capture-checkpoint.json", restored);
            captured.Clear();
            foreach (var row in restored) captured.Add(row.Key, row.Value);
            acknowledged = restoredAcknowledged;
            wal = opening;
        }
        catch { await opening.DisposeAsync().ConfigureAwait(false); throw; }
    }
    static string Owner(GenerateFuturesItiSignalCommand source)
        => $"{source.ContractId}|{source.ValueDate:yyyyMMdd}|{source.SourceCursor!.Dataset}|{source.SourceCursor.PublisherId}|{source.SourceCursor.InstrumentId}|{source.SourceCursor.Epoch:N}";
    static bool After(FuturesItiInputWal.Position value, FuturesItiInputWal.Position prior)
        => value.Segment > prior.Segment || value.Segment == prior.Segment && value.EndOffset > prior.EndOffset;

    public async ValueTask AppendAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token)
    {
        if (sources.Count is < 1 or > 64) throw new ArgumentException("ES_DAILY.NATIVE_BATCH_INVALID", nameof(sources));
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await OpenAsync(token).ConfigureAwait(false);
            var fresh = new List<GenerateFuturesItiSignalCommand>();
            foreach (var source in sources)
            {
                if (!source.InputsFrozen || source.SourceCursor is not { Ordinal: > 0 } cursor
                    || source.CommandId != EsDailyNativeCommandFactory.SourceIdentity(source.ContractId, source.ValueDate, cursor))
                    throw new InvalidDataException("ES_DAILY.AUTHENTIC_FROZEN_SOURCE_REQUIRED");
                var owner = Owner(source);
                if (captured.TryGetValue(owner, out var last))
                {
                    if (cursor.Ordinal < last.Ordinal) continue;
                    if (cursor.Ordinal == last.Ordinal)
                    {
                        if (source.CommandId != last.Identity || Hash(FuturesItiJournalEnvelope.Encode(source)) != last.PayloadHash)
                            throw new InvalidDataException("ES_DAILY.NATIVE_CAPTURE_CONFLICT");
                        continue;
                    }
                    if (cursor.Ordinal != last.Ordinal + 1) throw new InvalidDataException("ES_DAILY.NATIVE_CAPTURE_GAP");
                }
                fresh.Add(source);
                captured[owner] = new(cursor.Ordinal, source.CommandId, Hash(FuturesItiJournalEnvelope.Encode(source)));
            }
            if (fresh.Count == 0) return;
            // The original batch boundary survives consumer/process restart; a
            // lost actor reply cannot cause different retry command identities.
            await wal!.AppendAsync(MessagePackSerializer.Serialize(fresh.Select(FuturesItiJournalEnvelope.Encode).ToArray()), token).ConfigureAwait(false);
            Save("capture-checkpoint.json", captured);
        }
        catch
        {
            // The append may already be durable when checkpoint publication
            // fails. Reopen and replay before accepting a retry in this process.
            if (wal is not null) await wal.DisposeAsync().ConfigureAwait(false);
            wal = null;
            captured.Clear();
            throw;
        }
        finally { serial.Release(); }
    }

    public async Task<Lease?> PeekAsync(CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await OpenAsync(token).ConfigureAwait(false);
            await foreach (var row in wal!.ReplayAsync(token).ConfigureAwait(false))
                if (After(row.Position, acknowledged))
                    return pendingLease = new(row.Position, MessagePackSerializer.Deserialize<byte[][]>(row.Payload)
                        .Select(payload => FuturesItiJournalEnvelope.Decode(payload, 0)).ToArray());
            return null;
        }
        finally { serial.Release(); }
    }

    public async Task AcknowledgeAsync(Lease lease, CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await OpenAsync(token).ConfigureAwait(false);
            if (!After(lease.Position, acknowledged)) return;
            if (!ReferenceEquals(lease, pendingLease)) throw new InvalidOperationException("ES_DAILY.QUEUE_LEASE_NOT_OWNED");
            Save("consumer-checkpoint.json", lease.Position);
            acknowledged = lease.Position;
            await wal!.AcknowledgeAsync(lease.Position).ConfigureAwait(false);
            pendingLease = null;
        }
        finally { serial.Release(); }
    }

    static string Hash(byte[] value) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(value));

    void Save<T>(string name, T value)
    {
        var path = Path.Combine(directory, name); var temporary = path + ".pending";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(file, value); file.Flush(true); }
        File.Move(temporary, path, true);
    }

    public async ValueTask DisposeAsync()
    {
        await serial.WaitAsync().ConfigureAwait(false);
        try { if (disposed) return; disposed = true; if (wal is not null) await wal.DisposeAsync().ConfigureAwait(false); }
        finally { serial.Release(); }
    }
}
