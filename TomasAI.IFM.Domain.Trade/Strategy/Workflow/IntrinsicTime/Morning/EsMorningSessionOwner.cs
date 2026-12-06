using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;
using TomasAI.IFM.Domain.Trade.Persistence;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

public sealed record EsMorningCapacityReservation(Guid Id, Guid CrossingId, string PolicyId);
public sealed record EsMorningHandoffFrame(EsMorningSourceTrade Trade, string Contract, DateOnly SessionDate,
    string BullStreamId, bool BullExtension, int BullDirection, string BearStreamId, bool BearExtension, int BearDirection,
    bool BullVerified, bool BearVerified);
public sealed record EsMorningSessionCheckpoint(int Schema, Guid ScopeId, string Account, string Contract,
    DateOnly SessionDate, Guid SourceEpoch, string? LastInputHash, EsMorningDetectorCheckpoint BullDetector,
    EsMorningDetectorCheckpoint BearDetector, EsMorningAdmissionSnapshot BullAdmission,
    EsMorningAdmissionSnapshot BearAdmission, EsMorningCapacityReservation? Reservation,
    EsMorningEntryDecision[] Decisions, EsMorningHandoffFrame[] PendingOpeningFrames);

/// <summary>Exclusive durable owner for both candidates. Commits decisions and shared capacity before any dispatch.</summary>
public sealed class EsMorningSessionOwner : IDisposable
{
    const int MaximumBytes = 64 * 1024 * 1024;
    readonly Lock gate = new();
    readonly string path;
    readonly FileStream lease;
    readonly IEsMorningDetectorFactory detectors;
    EsMorningSessionCheckpoint state;

    public EsMorningSessionOwner(string directory, Guid scopeId, string account, string contract, DateOnly sessionDate,
        IEsMorningDetectorFactory detectors)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);ArgumentNullException.ThrowIfNull(detectors);
        if (scopeId == Guid.Empty || sessionDate == default) throw new ArgumentException("MORNING.SCOPE_REQUIRED");
        this.detectors = detectors;
        var root = Path.GetFullPath(directory);AtomicDurableFile.EnsureDirectory(root);
        path = Path.Combine(root, "session.json");
        lease = new(Path.Combine(root, "owner.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length > MaximumBytes) throw new InvalidDataException("MORNING.CHECKPOINT_CAPACITY");
                var envelope = JsonSerializer.Deserialize<CheckpointEnvelope>(bytes) ?? throw new InvalidDataException("MORNING.CHECKPOINT_EMPTY");
                if (Convert.ToHexStringLower(SHA256.HashData(envelope.Payload)) != envelope.Sha256)
                    throw new InvalidDataException("MORNING.CHECKPOINT_HASH");
                state = JsonSerializer.Deserialize<EsMorningSessionCheckpoint>(envelope.Payload) ?? throw new InvalidDataException("MORNING.CHECKPOINT_EMPTY");
                if (state.Schema != 1 || state.ScopeId != scopeId || state.Account != account || state.Contract != contract || state.SessionDate != sessionDate)
                    throw new InvalidDataException("MORNING.CHECKPOINT_IDENTITY");
                Validate(state);
            }
            else
            {
                state = new(1, scopeId, account, contract, sessionDate, Guid.Empty, null,
                    new(EsMorningDetectorKind.AtrFloor10, contract, sessionDate, 0, Guid.Empty, 0, 0, null, null),
                    new(EsMorningDetectorKind.Fixed15, contract, sessionDate, 0, Guid.Empty, 0, 0, null, null),
                    new EsMorningAdmission(EsMorningCandidate.Bullish, contract, sessionDate).Snapshot(),
                    new EsMorningAdmission(EsMorningCandidate.Bearish, contract, sessionDate).Snapshot(), null, [], []);
                Commit(state);
            }
        }
        catch { lease.Dispose();throw; }
    }

    public EsMorningSessionCheckpoint Snapshot()
    {
        lock (gate) return JsonSerializer.Deserialize<EsMorningSessionCheckpoint>(JsonSerializer.SerializeToUtf8Bytes(state))!;
    }

    public EsMorningEntryDecision[] Observe(GenerateFuturesItiSignalCommand input, EsMorningRiskModel? model, bool tradingSession)
    {
        ArgumentNullException.ThrowIfNull(input);
        lock (gate)
        {
            var cursor = input.SourceCursor ?? throw new InvalidDataException("MORNING.SOURCE_CURSOR_REQUIRED");
            var raw = input.MorningObservation ?? throw new InvalidDataException("MORNING.FROZEN_OBSERVATION_REQUIRED");
            var hash = Convert.ToHexStringLower(SHA256.HashData(MessagePack.MessagePackSerializer.Serialize(input)));
            if (cursor.Ordinal == state.BullDetector.Sequence)
            {
                if (hash != state.LastInputHash) throw new InvalidDataException("MORNING.SOURCE_PAYLOAD_CONFLICT");
                return state.Decisions.Where(x => x.Crossing.SourceId == raw.SourceId).ToArray();
            }
            if (!input.InputsFrozen || input.ContractId != state.Contract || input.ValueDate != state.SessionDate
                || cursor.Epoch == Guid.Empty || state.SourceEpoch != Guid.Empty && cursor.Epoch != state.SourceEpoch
                || cursor.Ordinal != state.BullDetector.Sequence + 1 || raw.SourceId == Guid.Empty
                || raw.Size <= 0 || raw.EventTimestampNanoseconds <= 0
                || input.Timestamp != DateTime.UnixEpoch.AddTicks(raw.EventTimestampNanoseconds / 100)
                || state.SourceEpoch == Guid.Empty && !input.VerifiedEpochStart)
                throw new InvalidDataException("MORNING.SOURCE_CONTINUITY_UNVERIFIED");
            if (state.PendingOpeningFrames.Length >= 4096)
                throw new IOException("MORNING.HANDOFF_CAPACITY: retain source and protect filled exposure before advancing.");
            var trade = new EsMorningSourceTrade(raw.SourceId, cursor.Ordinal, raw.EventTimestampNanoseconds, (decimal)input.FuturesPrice, raw.Size);
            var bullNative = detectors.Restore(state.BullDetector);var bearNative = detectors.Restore(state.BearDetector);
            var bull = new EsMorningAdmission(state.BullAdmission);var bear = new EsMorningAdmission(state.BearAdmission);
            var b = Advance(bullNative, bull, trade, input, model, tradingSession, out var bullObservation);
            var s = Advance(bearNative, bear, trade, input, null, tradingSession, out var bearObservation);
            var decisions = new[] { b, s }.OfType<EsMorningEntryDecision>().ToArray();
            var reservation = state.Reservation;
            if (decisions.Count(d => d.Accepted) > 1)
                decisions = decisions.Select(d => d.Accepted ? d with { Accepted = false, Reason = "ENTRY.CONFLICTING_CANDIDATES" } : d).ToArray();
            if (decisions.SingleOrDefault(d => d.Accepted) is { } accepted)
                reservation = new(TradePlanContractIdentity.DeterministicId($"{state.ScopeId:N}|{state.Account}|{accepted.Crossing.SourceId:N}|morning-opening"),
                    accepted.Crossing.SourceId, accepted.PolicyId);
            // Record arbitration in the per-candidate duplicate reply as well as the audit history.
            var bullState = bull.Snapshot();var bearState = bear.Snapshot();
            if (decisions.FirstOrDefault(d => d.PolicyId == EsMorningPolicy.Bullish) is { } bd) bullState = bullState with { Decision = bd };
            if (decisions.FirstOrDefault(d => d.PolicyId == EsMorningPolicy.Bearish) is { } sd) bearState = bearState with { Decision = sd };
            var next = state with { SourceEpoch = cursor.Epoch, LastInputHash = hash,
                BullDetector = bullNative.Snapshot(), BearDetector = bearNative.Snapshot(), BullAdmission = bullState,
                BearAdmission = bearState, Reservation = reservation, Decisions = [.. state.Decisions, .. decisions],
                PendingOpeningFrames = reservation is null ? [] : [.. state.PendingOpeningFrames,
                    new(trade, state.Contract, state.SessionDate, bullNative.StreamId,
                        bullObservation.Published && bullObservation.Native?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended,
                        bullObservation.Native?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1, bearNative.StreamId,
                        bearObservation.Published && bearObservation.Native?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended,
                        bearObservation.Native?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1,
                        bullObservation.UnavailableReason is null, bearObservation.UnavailableReason is null)] };
            Commit(next);state = next;
            return decisions;
        }
    }

    EsMorningEntryDecision? Advance(IEsMorningDetectorStream detector, EsMorningAdmission admission,
        EsMorningSourceTrade trade, GenerateFuturesItiSignalCommand input, EsMorningRiskModel? model, bool tradingSession,
        out EsMorningDetectorObservation observation)
    {
        observation = detector.Advance(trade.Sequence, trade.SourceId, trade.EventNs, (double)trade.Price, input.DailyAtr);
        var native = observation.Native;
        var kind = observation.Bootstrap ? EsMorningNativeEvent.Bootstrap
            : !observation.Published ? EsMorningNativeEvent.None
            : native!.IntrinsicTimeMode == IntrinsicTimeModeType.TrendDirectionChanged ? EsMorningNativeEvent.DirectionChange
            : native.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended ? EsMorningNativeEvent.Extension : EsMorningNativeEvent.None;
        var sign = native?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1;
        var raw = input.MorningObservation!;
        EsMorningIndicators? indicators = raw.EmaBarEndUtc is { } end && raw.EmaPublishedAtUtc is { } published
            && raw.Ema20 is { } e20 && raw.Ema50 is { } e50 && raw.Ema200 is { } e200
                ? new(end, published, e20, e50, e200, input.DailyAtr is { } atr ? (decimal)atr.Value : null) : null;
        var arm = admission.Snapshot().Arm;
        var candidate = admission.Snapshot().Candidate;
        var target = arm is { Consumed: false } && EsMorningPolicy.Crossed(candidate, arm.DcPrice, arm.Threshold, trade.Price)
            ? detector.ProjectExtension(input.Timestamp, trade.Price) : null;
        return admission.Observe(new(trade, kind, sign, (decimal)(native?.Threshold ?? 0), target, indicators,
            tradingSession && raw.ContractVerified && raw.TradeUsable && observation.UnavailableReason is null), model, state.Reservation is not null);
    }

    void Validate(EsMorningSessionCheckpoint checkpoint)
    {
        _ = detectors.Restore(checkpoint.BullDetector);_ = detectors.Restore(checkpoint.BearDetector);
        _ = new EsMorningAdmission(checkpoint.BullAdmission);_ = new EsMorningAdmission(checkpoint.BearAdmission);
        if (checkpoint.BullDetector.Sequence != checkpoint.BearDetector.Sequence
            || checkpoint.BullDetector.Contract != checkpoint.Contract || checkpoint.BearDetector.Contract != checkpoint.Contract
            || checkpoint.BullDetector.SessionDate != checkpoint.SessionDate || checkpoint.BearDetector.SessionDate != checkpoint.SessionDate
            || checkpoint.BullDetector.Kind != EsMorningDetectorKind.AtrFloor10 || checkpoint.BearDetector.Kind != EsMorningDetectorKind.Fixed15
            || checkpoint.BullAdmission.Candidate != EsMorningCandidate.Bullish || checkpoint.BearAdmission.Candidate != EsMorningCandidate.Bearish
            || (checkpoint.BullAdmission.Last?.Sequence ?? 0) != checkpoint.BullDetector.Sequence
            || (checkpoint.BearAdmission.Last?.Sequence ?? 0) != checkpoint.BearDetector.Sequence
            || checkpoint.Decisions.Length > 4096 || checkpoint.PendingOpeningFrames.Length > 4096)
            throw new InvalidDataException("MORNING.CHECKPOINT_INCONSISTENT");
    }

    void Commit(EsMorningSessionCheckpoint next)
    {
        Validate(next);
        var payload = JsonSerializer.SerializeToUtf8Bytes(next);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new CheckpointEnvelope(Convert.ToHexStringLower(SHA256.HashData(payload)), payload));
        if (bytes.Length > MaximumBytes) throw new IOException("MORNING.CHECKPOINT_CAPACITY");
        var temporary = path + ".pending";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        { file.Write(bytes);file.Flush(flushToDisk: true); }
        AtomicDurableFile.Replace(temporary, path);
    }

    public void Dispose() => lease.Dispose();
    sealed record CheckpointEnvelope(string Sha256, byte[] Payload);
}
