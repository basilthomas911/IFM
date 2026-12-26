using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Pure event-sourced session transitions. Published/indicator/source authority is checked by actor admission.</summary>
public static class EsDailySessionCommands
{
    public static bool ImportedDuplicate(ImportEsDailyArchiveSessionCommand command, EsDailySessionCommandState state)
        => Duplicate(state.Definition, command.CommandId, ImportHash(command));

    // Keep the original hash for legacy create-only commands and stored retries.
    static string ImportHash(ImportEsDailyArchiveSessionCommand command) => command.ExistingSessionRevision is { } revision
        ? Hash((command.EntityId, command.ManifestSha256, command.EntryKey, revision))
        : Hash((command.EntityId, command.ManifestSha256, command.EntryKey));

    public static ServiceResult<GuidResult> ImportArchive(ImportEsDailyArchiveSessionCommand command,
        EsDailySessionCommandState state, EsDailyArchiveImportResult imported)
    {
        if (ImportedDuplicate(command, state)) return Ok(command);
        var s = imported.Summary; var p = imported.Provenance;
        if (command.CommandId == Guid.Empty || !command.EntityId.HistoryId.IsValid
            || command.Subject.EntityId != command.EntityId.Format() || command.ManifestSha256.Length != 64
            || p.ManifestSha256 != command.ManifestSha256 || p.EntryKey != command.EntryKey || p.OriginalRows <= 0
            || p.TradesSha256.Length != 64 || p.WarmupSha256.Length != 64 || p.WarmupBars < 200
            || p.CalculationVersion != "ES.Daily.LocalArchiveCapture.v1" || !p.SimulatedPublicationTiming
            || s.Date != command.EntityId.Date || s.Contract != command.EntityId.Contract || s.SourceLineage != command.EntityId.SourceLineage
            || s.SourceResolution != "RawTrades.v1" || s.SourceOrdinal != p.OriginalRows || s.CompletedThroughNs <= 0
            || imported.RthOpenUtc.Kind != DateTimeKind.Utc || imported.FlattenUtc.Kind != DateTimeKind.Utc)
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_IMPORT_INVALID_OR_ALREADY_ACTIVATED");
        var current = state.Definition;
        if (current is not null && (current.Id != command.EntityId || command.ExistingSessionRevision != current.Revision || current.Completed
            || current.ArchiveImport is not null || current.CapacityDecisionId is not null
            || current.Decisions.Length != 0 || current.Settlements.Length != 0))
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_REPAIR_REQUIRES_EXACT_INACTIVE_UNTRADED_SESSION");
        if (current is null && command.ExistingSessionRevision is not null)
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_REPAIR_SESSION_MISSING");
        // Reader admission requires a fully closed historical date, emulator mode
        // and the exact pinned original tape. Preserve the partial runtime cursor,
        // activation, operations and diagnostic flags; append qualified history only.
        var next = current is not null ? current with
        {
            Completed = true, HistoricalWaves = s.Waves, MorningRows = s.MorningRows, ArchiveImport = p
        } : new EsDailySessionDefinition
        {
            Id = command.EntityId, Completed = true, LastOrdinal = s.SourceOrdinal, LastEventNs = s.CompletedThroughNs,
            HistoricalWaves = s.Waves, MorningRows = s.MorningRows, ArchiveImport = p, SourceInputsIncomplete = !s.Eligible,
            Activation = new() { CaptureOnly = true, SourceEpoch = command.CommandId, SourceResolution = "RawTrades.v1",
                History = new(command.EntityId.HistoryId, 0, [], []), RthOpenUtc = imported.RthOpenUtc,
                FlattenUtc = imported.FlattenUtc, CalendarVersion = "ES.Daily.LocalArchiveCalendar.v1" }
        };
        var result = Commit(state, command, next, ImportHash(command));
        if (!state.Update(new EsDailySessionHistoryCompletedEvent
        {
            Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-archive-history", command.EntityId.Format(), command.CommandId.ToString("N")),
            CommandId = command.CommandId, EntityId = command.EntityId, Summary = s,
            Subject = new(ActorType.Event, EsDailySessionHistoryCompletedEvent.Actor, EsDailySessionHistoryCompletedEvent.Verb, command.EntityId.Format())
        }, command)) throw new InvalidOperationException("ES_DAILY.ARCHIVE_COMPLETION_APPLY_FAILED");
        return result;
    }

    extension(SettleEsDailyCapacityCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailySessionCommandState state)
        {
            var hash = Hash((command.EntityId, command.ExpectedRevision, command.Settlement));
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.SESSION_NOT_ACTIVATED");
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            var receipt = command.Settlement;
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.Subject.EntityId != current.Id.Format())
                throw new ArgumentException("ES_DAILY.CAPACITY_SETTLEMENT_INVALID: command ownership");
            if (receipt is null || receipt.DecisionId == Guid.Empty || receipt.SourceEventId == Guid.Empty)
                throw new ArgumentException("ES_DAILY.CAPACITY_SETTLEMENT_INVALID: business source identity");
            if (receipt.SourceEventLogId <= 0 || receipt.SourceStreamVersion <= 0)
                throw new ArgumentException($"ES_DAILY.CAPACITY_SETTLEMENT_INVALID: numeric source receipt {receipt.SourceEventLogId}/{receipt.SourceStreamVersion}");
            if (current.Settlements.SingleOrDefault(value => value.DecisionId == receipt.DecisionId) is { } settled)
            {
                if (settled != receipt) throw new InvalidOperationException("ES_DAILY.CAPACITY_SETTLEMENT_CONFLICT");
                return Ok(command);
            }
            if (command.ExpectedRevision != current.Revision) throw new InvalidOperationException("ES_DAILY.CAPACITY_REVISION_CONFLICT");
            if (current.CapacityDecisionId != receipt.DecisionId) throw new InvalidOperationException("ES_DAILY.CAPACITY_OWNER_MISMATCH");
            return Commit(state, command, current with { CapacityDecisionId = null, Settlements = current.Settlements.Append(receipt).ToArray() }, hash);
        }
    }
    extension(ActivateEsDailySessionCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailySessionCommandState state)
        {
            var hash = Hash((command.EntityId, command.Activation));
            if (Duplicate(state.Definition, command.CommandId, hash)) return Ok(command);
            var a = command.Activation;
            if (state.Definition is not null) throw new InvalidOperationException("ES_DAILY.SESSION_ALREADY_ACTIVATED");
            if (command.CommandId == Guid.Empty || !command.EntityId.HistoryId.IsValid || command.EntityId.Date.Year < 1971
                || !System.Text.RegularExpressions.Regex.IsMatch(command.EntityId.Contract ?? "", "^ES[0-9]{8}$")
                || command.Subject.EntityId != command.EntityId.Format() || a is null || a.SourceEpoch == Guid.Empty
                || a.RthOpenUtc.Kind != DateTimeKind.Utc || a.FlattenUtc.Kind != DateTimeKind.Utc || a.RthOpenUtc >= a.FlattenUtc
                || a.MorningBear is not null && !a.MorningBear.IsResearchedPolicy
                || string.IsNullOrWhiteSpace(a.CalendarVersion) || a.History is null || a.History.Id != command.EntityId.HistoryId)
                throw new ArgumentException("ES_DAILY.SESSION_ACTIVATION_INVALID");
            if (a.SourceResolution is not ("RawTrades.v1" or "CompletedSecondBars.v1")
                || command.EntityId.SourceLineage == "CompletedSecondBars.v1" && a.SourceResolution != "CompletedSecondBars.v1")
                throw new ArgumentException("ES_DAILY.SESSION_SOURCE_RESOLUTION_INVALID");
            var eastern = TimeZoneInfo.ConvertTimeFromUtc(a.RthOpenUtc, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
            if (DateOnly.FromDateTime(eastern) != command.EntityId.Date || eastern.TimeOfDay != new TimeSpan(9, 30, 0))
                throw new ArgumentException("ES_DAILY.SESSION_CALENDAR_INVALID");
            if (!a.CaptureOnly && (a.Guard is null || a.Guard.ForecastMonth != new DateOnly(command.EntityId.Date.Year, command.EntityId.Date.Month, 1)
                || a.Guard.CalculationEventId == Guid.Empty || a.Portfolio is null || a.Portfolio.Version <= 0
                || a.Portfolio.ComponentCode != ParameterSchemaRegistry.EsDailyPortfolioComponent || a.Portfolio.PayloadSha256.Length != 64
                || string.IsNullOrWhiteSpace(a.AccountAlias) || a.PortfolioId <= 0 || a.FundId <= 0))
                throw new ArgumentException("ES_DAILY.SESSION_PARAMETERS_REQUIRED");
            foreach (var clock in Enum.GetValues<EsDailyHistoryClock>())
                foreach (var direction in new[] { -1, 1 })
                    _ = EsDailyHistoryCalculations.FailureContext(a.History, command.EntityId.Date, a.PriorEligibleSessions, clock, direction);
            var next = new EsDailySessionDefinition { Id = command.EntityId, Activation = EsDailySessionCommandState.Copy(a) };
            return Commit(state, command, next, hash);
        }
    }

    extension(ObserveEsDailyFramesCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailySessionCommandState state, IEsDailyNativeDetector detector, EsDailySourceFactStore? sourceFacts = null)
        {
            var native = command.NativeCursor;
            var hash = SourceFingerprint(command);
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.SESSION_NOT_ACTIVATED");
            if (command.FactsOnly)
            {
                if (!current.Activation.CaptureOnly || native is null || native.EntryAllowed || command.AllowInputRecovery
                    || command.FactCalibrationReceiptSha256 is not { Length: 64 } calibration
                    || calibration.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
                    || command.Frames is not { Length: > 0 and <= 64 }
                    || command.Frames.Any(f => f.Indicators is null || !double.IsFinite(f.Indicators.Atr14) || f.Indicators.Atr14 <= 0))
                    throw new ArgumentException("ES_DAILY.EXPLICIT_FACT_SOURCE_AND_CALIBRATION_REQUIRED");
            }
            else if (command.FactCalibrationReceiptSha256 is not null)
                throw new ArgumentException("ES_DAILY.FACT_CALIBRATION_WITHOUT_FACT_MODE");
            if (current.NativeFactCalibrationReceiptSha256 is { } boundCalibration
                ? !command.FactsOnly || boundCalibration != command.FactCalibrationReceiptSha256
                : command.FactsOnly && current.LastOrdinal != 0)
                throw new InvalidOperationException("ES_DAILY.FACT_SOURCE_MODE_OR_CALIBRATION_CHANGED");
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            if (native is null && current.NativeCursor is not null)
                throw new InvalidOperationException("ES_DAILY.NATIVE_SOURCE_GAP_OR_MIXED_LINEAGE");
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.Subject.EntityId != current.Id.Format()
                || (native is null ? command.ExpectedRevision != current.Revision : command.ExpectedRevision != 0)
                || command.SourceEpoch != current.Activation.SourceEpoch
                || command.Frames is not { Length: > 0 and <= 4096 } || detector.Policy != EsDailyPolicyIds.Detector || current.Completed)
                throw new ArgumentException("ES_DAILY.SOURCE_BATCH_INVALID");
            if (native is not null)
            {
                if (native.IndicatorsUnavailable && native.EntryAllowed) throw new ArgumentException("ES_DAILY.UNQUALIFIED_SOURCE_CANNOT_ENTER");
                if (current.Activation.SourceResolution != "RawTrades.v1" || native.Dataset != "GLBX.MDP3"
                    || native.PublisherId == 0 || native.InstrumentId == 0 || native.Epoch == Guid.Empty || native.FirstOrdinal <= 0
                    || native.LastOrdinal - native.FirstOrdinal + 1 != command.Frames.Length
                    || native.SourceIds is null || native.SourceIds.Length != command.Frames.Length || native.SourceIds.Any(value => value == Guid.Empty)
                    || native.SourceIds.Distinct().Count() != native.SourceIds.Length
                    || command.Frames.Where((frame, index) => frame.Ordinal != native.FirstOrdinal + index).Any())
                    throw new ArgumentException("ES_DAILY.NATIVE_SOURCE_INVALID");
                if (current.NativeCursor is { } previous
                    ? previous.Dataset != native.Dataset || previous.PublisherId != native.PublisherId
                        || previous.InstrumentId != native.InstrumentId
                        || (previous.Epoch == native.Epoch ? native.FirstOrdinal != previous.LastOrdinal + 1
                            : !command.VerifiedEpochStart || native.FirstOrdinal != 1)
                    : current.LastOrdinal != 0)
                    throw new InvalidOperationException("ES_DAILY.NATIVE_SOURCE_GAP_OR_MIXED_LINEAGE");
            }
            var next = command.FactsOnly ? current with { NativeFactCalibrationReceiptSha256 = command.FactCalibrationReceiptSha256 } : current;
            var exitFrames = new List<EsDailyExitSourceFrame>();
            var retainedFacts = new List<(EsDailySourceFrame Frame, EsDailyWaveCheckpoint? Bull, EsDailyWaveCheckpoint? Bear, EsDailyWaveCheckpoint? PriorBull, EsDailyWaveCheckpoint? PriorBear)>();
            var originalFrameIndex = 0;
            foreach (var supplied in command.Frames)
            {
                var frame = native is null ? supplied : supplied with { Ordinal = next.LastOrdinal + 1, OriginalSourceOrdinal = supplied.Ordinal };
                var priorBullWave = next.BullWave; var priorBearWave = next.BearWave;
                var previousBull = next.BullNative;
                var previousBear = next.BearNative;
                next = command.FactsOnly ? EsDailySessionCalculation.ObserveFacts(next, frame, detector)
                    : native is { IndicatorsUnavailable: true } ? EsDailySessionCalculation.ObserveUnavailable(next, frame, command.AllowInputRecovery)
                    : EsDailySessionCalculation.Observe(next, frame, detector, requireCurrentCohort: native is not null,
                        entryAllowed: native?.EntryAllowed ?? true, allowRecovery: command.AllowInputRecovery);
                retainedFacts.Add((native is null ? supplied : supplied with { OriginalSourceOrdinal = supplied.Ordinal }, next.BullWave, next.BearWave, priorBullWave, priorBearWave));
                var completeExitCapture=native is not null&&supplied.ObservationAvailableNs is >0;
                var changedExtreme=completeExitCapture&&!ReferenceEquals(previousBull,next.BullNative)&&next.BullNative is{} currentBull&&(int)currentBull.IntrinsicTimeMode is 1 or 2 or 7;
                EsDailyTrendExtremeField? extremeField=changedExtreme&&next.BullNative is{} actualBull&&double.IsFinite(actualBull.TrendExtreme)&&actualBull.TrendExtreme>0&&actualBull.TrendExtreme<(double)decimal.MaxValue
                    ?new((decimal)actualBull.TrendExtreme,native!.Epoch,supplied.Ordinal,native.SourceIds[originalFrameIndex],frame.EventNs,supplied.ObservationAvailableNs!.Value,(int)actualBull.IntrinsicTimeMode,actualBull.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1){AvailabilityBasis=EsDailyExitPolicyVersions.OriginalSourceReceiptAvailability}:null;
                exitFrames.Add(new(frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
                    !ReferenceEquals(previousBull, next.BullNative) && next.BullNative?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended,
                    next.BullNative?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1,
                    !ReferenceEquals(previousBear, next.BearNative) && next.BearNative?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended,
                    next.BearNative?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1)
                {
                    SourceUnqualified = next.SourceInputsIncomplete,
                    OriginalNativeOrdinal = native is null ? null : supplied.Ordinal,
                    OriginalNativeEpoch = native?.Epoch,
                    OriginalNativeObservationId = native is null ? null : native.SourceIds[originalFrameIndex],
                    ObservationAvailableNs=completeExitCapture?supplied.ObservationAvailableNs:null,
                    TrendExtremeField=extremeField,
                    TrendExtremeCoverage=completeExitCapture&&(!changedExtreme||extremeField is not null)?EsDailyExitPolicyVersions.CompleteTrendExtremeCoverage:null
                });
                originalFrameIndex++;
            }
            if (native is not null) next = next with { NativeCursor = native };
            var result = Commit(state, command, next, hash);
            if (!state.Update(new EsDailyFramesObservedEvent
            {
                Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-source-frames", command.EntityId.Format(), command.CommandId.ToString("N")),
                CommandId = command.CommandId, EntityId = command.EntityId, SessionRevision = state.Definition!.Revision,
                PreviousOrdinal = current.LastOrdinal, PreviousNs = current.LastEventNs, Frames = exitFrames.ToArray(), SourceEpoch = command.SourceEpoch,
                NativeCursor = native, FactCalibrationReceiptSha256 = command.FactsOnly ? command.FactCalibrationReceiptSha256 : null,
                Subject = new(ActorType.Event, EsDailyFramesObservedEvent.Actor, EsDailyFramesObservedEvent.Verb, command.EntityId.Format())
            }, command)) throw new InvalidOperationException("ES_DAILY.SOURCE_JOURNAL_APPLY_FAILED");
            // Publish process-local facts only after both state transitions were applied; no rehydration callback or executable work.
            if (sourceFacts is not null && native is not null)
            {
                var availableNs = checked((DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) * 100);
                foreach (var fact in retainedFacts) sourceFacts.Record(native.Epoch, fact.Frame, fact.Bull, fact.Bear, fact.PriorBull, fact.PriorBear, availableNs);
            }
            if (!current.Completed && next.Completed)
            {
                var summary = new EsDailyHistorySession
                {
                    Date = next.Id.Date, Contract = next.Id.Contract, SourceLineage = next.Id.SourceLineage,
                    SourceResolution = next.Activation.SourceResolution,
                    Eligible = !next.SourceInputsIncomplete && next.InputRecovery?.HadRthUnavailable != true,
                    EligibilityReason = next.SourceInputsIncomplete || next.InputRecovery?.HadRthUnavailable == true ? "UnqualifiedOriginalIndicatorInputs" : "QualifiedCompletedSession", SourceOrdinal = next.LastOrdinal,
                    CompletedThroughNs = next.LastEventNs, Waves = next.HistoricalWaves, MorningRows = next.MorningRows
                };
                state.Update(new EsDailySessionHistoryCompletedEvent
                {
                    Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-session-history", command.EntityId.Format(), command.CommandId.ToString("N")),
                    CommandId = command.CommandId, EntityId = command.EntityId, Summary = summary,
                    Subject = new(ActorType.Event, EsDailySessionHistoryCompletedEvent.Actor, EsDailySessionHistoryCompletedEvent.Verb, command.EntityId.Format())
                }, command);
            }
            return result;
        }
    }

    static ServiceResult<GuidResult> Commit(EsDailySessionCommandState state, ICommand command, EsDailySessionDefinition next, string hash)
    {
        var operations = next.Operations.Append(new(command.CommandId, hash) { NativeSource = command is ObserveEsDailyFramesCommand { NativeCursor: not null } }).ToArray();
        var previousLength = operations.Length;
        if (operations.Count(value => value.NativeSource) > 512)
        {
            var retained = operations.Where(value => value.NativeSource).TakeLast(512).Select(value => value.CommandId).ToHashSet();
            operations = operations.Where(value => !value.NativeSource || retained.Contains(value.CommandId)).ToArray();
        }
        next = next with { Revision = next.Revision + 1, Operations = operations,
            NativeOperationsPruned = next.NativeOperationsPruned + previousLength - operations.Length };
        var fact = new EsDailySessionStateSnapshottedEvent
        {
            Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-session", next.Id.Format(), command.CommandId.ToString("N")),
            EntityId = next.Id, CommandId = command.CommandId, Definition = next,
            NewDecisionIds = next.Decisions.Skip(state.Definition?.Decisions.Length ?? 0).Select(value => value.Id).ToArray(),
            Subject = new(ActorType.Event, EsDailySessionStateSnapshottedEvent.Actor, EsDailySessionStateSnapshottedEvent.Verb, next.Id.Format())
        };
        if (!state.Update(fact, command)) throw new InvalidOperationException("ES_DAILY.SESSION_APPLY_FAILED");
        return Ok(command);
    }
    public static string SourceFingerprint(ObserveEsDailyFramesCommand command)
    {
        // Recovery is delivery/admission policy, like EntryAllowed. Changing it
        // must never reinterpret an already committed original source operation.
        var original = command.NativeCursor is not { } native ? Hash((command.EntityId, command.ExpectedRevision, command.SourceEpoch, command.Frames))
            : Hash((command.EntityId, command.SourceEpoch, native with { EntryAllowed = true }, command.Frames));
        return command.FactsOnly ? Hash(("ES.Daily.DurableNativeFacts.v1", original, command.FactCalibrationReceiptSha256)) : original;
    }
    static ServiceResult<GuidResult> Ok(ICommand command) => new ServiceOk<GuidResult>(new(command.CommandId));
    static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(value)));
    static bool Duplicate(EsDailySessionDefinition? state, Guid commandId, string hash)
    {
        var operation = state?.Operations.SingleOrDefault(value => value.CommandId == commandId);
        if (operation is null) return false;
        if (operation.RequestHash != hash) throw new InvalidOperationException("ES_DAILY.SESSION_CONFLICTING_DUPLICATE");
        return true;
    }
}
