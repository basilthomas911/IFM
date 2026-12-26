using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using System.Text.Json;
using System.Buffers;
using System.Threading.Channels;
using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Infrastructure-only outbox of original frozen inputs. Business authority remains in actor event streams.</summary>
public sealed class EsDailyNativeInputQueue(string directory, IReplayDurableEffectTracker? replayEffects = null,
    TimeProvider? businessClock = null, bool allowLiveRecovery = true) : IAsyncDisposable
{
    public sealed record Lease(FuturesItiInputWal.Position Position, GenerateFuturesItiSignalCommand[] Sources,
        IReplayStagedEffect? ReplayEffect = null);
    public sealed record Capture(long Ordinal, Guid Identity, string PayloadHash);
    sealed record ReplayWalEnvelope(string Format, byte[] Source, string Origin, string Effect, string Sha256);
    const string ReplayFormat = "IFM.EsDaily.NativeInput.Replay.v1";
    readonly TimeProvider? replayClock = ValidateReplay(directory, replayEffects, businessClock);
    readonly Channel<byte> available = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false });
    readonly SemaphoreSlim serial = new(1, 1);
    readonly Dictionary<string, Capture> captured = new(StringComparer.Ordinal);
    FuturesItiInputWal? wal;
    FuturesItiInputWal.Position acknowledged;
    bool disposed;
    Lease? pendingLease;

    internal bool IsReplay => replayEffects is not null;
    internal bool SupportsLiveRecovery => !IsReplay && allowLiveRecovery;
    internal string RecoveryDirectory => Path.Combine(directory, "indicator-recovery");

    internal EsDailyNativeInputQueue CreateHistoricalRecoveryQueue()
        => !IsReplay ? new(Path.Combine(directory, "historical-recovery"), allowLiveRecovery: allowLiveRecovery)
            : throw new InvalidOperationException("REPLAY.ES_DAILY_RECOVERY_ROUTING_FORBIDDEN");

    internal EsDailyNativeInputQueue CreateSessionQueue(DateOnly date)
        => !IsReplay ? new(Path.Combine(directory, "sessions", date.ToString("yyyy-MM-dd")), allowLiveRecovery: allowLiveRecovery)
            : throw new InvalidOperationException("REPLAY.ES_DAILY_RECOVERY_ROUTING_FORBIDDEN");
    internal DateOnly[] ExistingSessionDates()
        => Directory.Exists(Path.Combine(directory, "sessions"))
            ? Directory.GetDirectories(Path.Combine(directory, "sessions")).Select(Path.GetFileName)
                .Where(name => DateOnly.TryParseExact(name, "yyyy-MM-dd", out _))
                .Select(name => DateOnly.ParseExact(name!, "yyyy-MM-dd")).Order().ToArray() : [];

    internal async Task CopySessionAsync(DateOnly date, EsDailyNativeInputQueue destination, CancellationToken token)
    {
        if (IsReplay) throw new InvalidOperationException("REPLAY.ES_DAILY_RECOVERY_ROUTING_FORBIDDEN");
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await OpenAsync(token).ConfigureAwait(false);
            await foreach (var row in wal!.ReplayAsync(token).ConfigureAwait(false))
            {
                if (!After(row.Position, acknowledged)) continue;
                var sources = DecodeWal(row.Payload, false).Sources.Select(payload => FuturesItiJournalEnvelope.Decode(payload, 0)).ToArray();
                if (sources.Any(source => source.ValueDate != sources[0].ValueDate || source.ContractId != sources[0].ContractId))
                    throw new InvalidDataException("ES_DAILY.MIXED_NATIVE_SESSION_BATCH");
                if (sources[0].ValueDate == date) await destination.AppendAsync(sources, token).ConfigureAwait(false);
            }
        }
        finally { serial.Release(); }
    }

    static TimeProvider? ValidateReplay(string directory, IReplayDurableEffectTracker? effects, TimeProvider? clock)
    {
        if (effects is null && clock is null) return null;
        if (effects is not IReplayClockBinding binding || !ReferenceEquals(binding.BusinessClock, clock)
            || clock is not IMessageFrameClockIdentity || !Path.IsPathFullyQualified(directory))
            throw new ArgumentException("Replay ES input capture requires its exact bound clock/tracker and a run-owned absolute path.");
        return clock;
    }
    (byte[][] Sources, IReplayStagedEffect? Effect, MessageOrigin? Origin) DecodeWal(byte[] bytes, bool claim)
    {
        var reader = new MessagePackReader(new ReadOnlySequence<byte>(bytes));
        if (reader.NextMessagePackType != MessagePackType.Map)
        {
            if (replayEffects is not null) throw new InvalidDataException("REPLAY.ES_DAILY_UNFRAMED_WAL");
            return (ReadSources(bytes), null, null);
        }
        if (replayEffects is null) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_REQUIRES_REPLAY_OWNER");
        var record = ReadReplay(ref reader);
        if (record.Format != ReplayFormat || record.Source.Length == 0 || Hash(record.Source) != record.Sha256
            || string.IsNullOrWhiteSpace(record.Effect) || record.Effect.Length > 256)
            throw new InvalidDataException("REPLAY.ES_DAILY_WAL_IDENTITY_CHANGED");
        var origin = MessageOriginBinary.Deserialize(record.Origin);
        var clockIdentity = (IMessageClockIdentity)replayClock!;
        if (origin.RunId != clockIdentity.RunId || origin.Generation != clockIdentity.Generation || origin.ReplayFrameId is null
            || origin.ReplayMessageId is null || origin.ClockDomainId != clockIdentity.ClockDomainId)
            throw new InvalidDataException("REPLAY.ES_DAILY_WAL_GENERATION_FENCED");
        var effect = claim ? replayEffects.ClaimCommittedEffect(origin, record.Effect, record.Sha256)
            ?? throw new InvalidOperationException("REPLAY.ES_DAILY_WAL_EFFECT_MISSING") : null;
        return (ReadSources(record.Source), effect, origin);
    }
    static byte[][] ReadSources(byte[] bytes)
    {
        var reader = new MessagePackReader(new ReadOnlySequence<byte>(bytes)); var count = reader.ReadArrayHeader();
        if (count is < 1 or > 64) throw new InvalidDataException("ES_DAILY.NATIVE_WAL_BATCH_CAPACITY");
        var result = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            var source = reader.ReadBytes();
            if (source is null || source.Value.Length is < 1 or > 60 * 1024) throw new InvalidDataException("ES_DAILY.NATIVE_WAL_SOURCE_INVALID");
            result[i] = source.Value.ToArray();
        }
        if (!reader.End) throw new InvalidDataException("ES_DAILY.NATIVE_WAL_TRAILING_BYTES");
        return result;
    }
    static byte[] WriteReplay(byte[] source, string origin, string effect, string hash)
    {
        var buffer = new ArrayBufferWriter<byte>(); var writer = new MessagePackWriter(buffer);
        writer.WriteMapHeader(5);
        writer.Write("format"); writer.Write(ReplayFormat); writer.Write("source"); writer.Write(source.AsSpan());
        writer.Write("origin"); writer.Write(origin); writer.Write("effect"); writer.Write(effect);
        writer.Write("sha256"); writer.Write(hash); writer.Flush(); return buffer.WrittenSpan.ToArray();
    }
    static ReplayWalEnvelope ReadReplay(ref MessagePackReader reader)
    {
        if (reader.ReadMapHeader() != 5) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_SHAPE_INVALID");
        string format = "", origin = "", effect = "", hash = ""; byte[] source = []; int seen = 0;
        for (var i = 0; i < 5; i++)
        {
            var key = reader.ReadString();
            var bit = key switch { "format" => 1, "source" => 2, "origin" => 4, "effect" => 8, "sha256" => 16, _ => 0 };
            if (bit == 0 || (seen & bit) != 0) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_FIELDS_INVALID");
            seen |= bit;
            if (key == "source")
            {
                var bytes = reader.ReadBytes();
                if (bytes is null || bytes.Value.Length is < 1 or > 60 * 1024) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_SOURCE_CAPACITY");
                source = bytes.Value.ToArray(); continue;
            }
            var value = reader.ReadString() ?? throw new InvalidDataException("REPLAY.ES_DAILY_WAL_FIELD_MISSING");
            if (value.Length > 1024) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_FIELD_CAPACITY");
            switch (key) { case "format": format = value; break; case "origin": origin = value; break;
                case "effect": effect = value; break; case "sha256": hash = value; break; }
        }
        if (!reader.End) throw new InvalidDataException("REPLAY.ES_DAILY_WAL_TRAILING_BYTES");
        return new(format, source, origin, effect, hash);
    }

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
                foreach (var payload in DecodeWal(row.Payload, claim: false).Sources)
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
            var payload = MessagePackSerializer.Serialize(fresh.Select(FuturesItiJournalEnvelope.Encode).ToArray());
            IReplayStagedEffect? effect = null;
            if (replayEffects is not null)
            {
                var origin = MessageOrigins.Capture(new object(), replayClock!);
                if (origin.ReplayFrameId is null) throw new InvalidOperationException("REPLAY.ES_DAILY_INPUT_FRAME_REQUIRED");
                var identity = $"es-daily-input/{fresh[0].CommandId:N}/{fresh[^1].CommandId:N}";
                var hash = Hash(payload);
                effect = replayEffects.PrepareEffect(origin, identity, hash)
                    ?? throw new InvalidOperationException("REPLAY.ES_DAILY_INPUT_EFFECT_MISSING");
                try { payload = WriteReplay(payload, MessageOriginBinary.Serialize(origin), identity, hash); }
                catch { effect.ConfirmRolledBack(); throw; }
            }
            await wal!.AppendAsync(payload, token).ConfigureAwait(false);
            effect?.ConfirmCommitted();
            available.Writer.TryWrite(1);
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
            if (pendingLease is not null) return pendingLease;
            var pendingPath = Path.Combine(directory, "dispatch-lease.json");
            var batching = SupportsLiveRecovery && File.Exists(Path.Combine(directory, "bounded-dispatch-v1"));
            var pinned = SupportsLiveRecovery && File.Exists(pendingPath)
                ? JsonSerializer.Deserialize<FuturesItiInputWal.Position>(File.ReadAllText(pendingPath)) : default;
            if (pinned != default && !After(pinned, acknowledged))
            { await wal!.AcknowledgeAsync(acknowledged).ConfigureAwait(false); File.Delete(pendingPath); pinned = default; }
            var collected = new List<GenerateFuturesItiSignalCommand>();
            FuturesItiInputWal.Position end = default;
            await foreach (var row in wal!.ReplayAsync(token).ConfigureAwait(false))
                if (After(row.Position, acknowledged))
                {
                    var decoded = DecodeWal(row.Payload, claim: true);
                    var commands = decoded.Sources.Select(payload => decoded.Origin is { } origin
                        ? FuturesItiJournalEnvelope.DecodeCapturedReplayInput(payload, 0, origin)
                        : FuturesItiJournalEnvelope.Decode(payload, 0)).ToArray();
                    if (!SupportsLiveRecovery) return pendingLease = new(row.Position, commands, decoded.Effect);
                    if (collected.Count > 0 && (!batching || collected.Count + commands.Length > 64
                        || !CanMerge(collected[^1], commands[0]))) break;
                    collected.AddRange(commands); end = row.Position;
                    if (pinned != default && row.Position == pinned || pinned == default && (!batching || collected.Count == 64)) break;
                }
            if (collected.Count == 0) return null;
            if (pinned != default && end != pinned) throw new InvalidDataException("ES_DAILY.DISPATCH_LEASE_BOUNDARY_CHANGED");
            // Persist the exact group before actor dispatch. A crash after actor
            // commit cannot regroup an overlapping batch after more inputs arrive.
            if (pinned == default) Save("dispatch-lease.json", end);
            return pendingLease = new(end, collected.ToArray());
        }
        finally { serial.Release(); }
    }

    static bool CanMerge(GenerateFuturesItiSignalCommand before, GenerateFuturesItiSignalCommand next)
        => before.ContractId == next.ContractId && before.ValueDate == next.ValueDate
            && before.SourceCursor is { } a && next.SourceCursor is { } b
            && a.Dataset == b.Dataset && a.PublisherId == b.PublisherId && a.InstrumentId == b.InstrumentId
            && a.Epoch == b.Epoch && b.Ordinal == a.Ordinal + 1 && next.Timestamp >= before.Timestamp;

    public async Task AcknowledgeAsync(Lease lease, CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await OpenAsync(token).ConfigureAwait(false);
            if (!After(lease.Position, acknowledged))
            {
                // The consumer checkpoint can commit before WAL reclamation
                // fails. Retry that exact pending lease through the real ACK.
                if (ReferenceEquals(lease, pendingLease))
                {
                    await wal!.AcknowledgeAsync(lease.Position).ConfigureAwait(false);
                    FinishLease();
                    pendingLease = null; lease.ReplayEffect?.ConfirmDispatched();
                }
                return;
            }
            if (!ReferenceEquals(lease, pendingLease)) throw new InvalidOperationException("ES_DAILY.QUEUE_LEASE_NOT_OWNED");
            Save("consumer-checkpoint.json", lease.Position);
            acknowledged = lease.Position;
            await wal!.AcknowledgeAsync(lease.Position).ConfigureAwait(false);
            FinishLease();
            pendingLease = null;
            lease.ReplayEffect?.ConfirmDispatched();
        }
        finally { serial.Release(); }
    }

    void FinishLease()
    {
        if (!SupportsLiveRecovery) return;
        File.Delete(Path.Combine(directory, "dispatch-lease.json"));
        // The first old-format row is dispatched unchanged, so upgrading after
        // a crash can still retry an already committed legacy batch exactly.
        if (!File.Exists(Path.Combine(directory, "bounded-dispatch-v1"))) Save("bounded-dispatch-v1", 1);
    }

    static string Hash(byte[] value) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(value));

    /// <summary>Coalesced physical wakeup only; the durable WAL remains the
    /// authority. Recheck Peek after waking, including spurious/stale pulses.</summary>
    public async ValueTask WaitForAvailableAsync(CancellationToken token)
        => _ = await available.Reader.ReadAsync(token).ConfigureAwait(false);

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
        try { if (disposed) return; disposed = true; available.Writer.TryComplete(); if (wal is not null) await wal.DisposeAsync().ConfigureAwait(false); }
        finally { serial.Release(); }
    }
}
