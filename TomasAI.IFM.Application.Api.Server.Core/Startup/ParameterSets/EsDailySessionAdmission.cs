using MessagePack;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Checks the exact published graph, calendar, source fences and completed indicator facts before actor decisions.</summary>
public sealed class EsDailySessionAdmission(IParameterSetsApi parameters, IMarketDataQueryApi contracts,
    IEventSourceActorDbContext source, IMarketSessionCalendar calendar, TimeProvider clock,
    TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySourceReadStore sessions) : IEsDailySessionAdmission
{
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public async ValueTask<string?> ActivationRejectionAsync(ActivateEsDailySessionCommand command, CancellationToken token)
    {
        var a = command.Activation;
        if (a is null || !command.EntityId.HistoryId.IsValid || !calendar.IsTradingDate(command.EntityId.Date))
            return "ES_DAILY.ACTIVATION_SCOPE_INVALID";
        var contract = await contracts.GetFuturesContractAsync(command.EntityId.Contract).WaitAsync(token).ConfigureAwait(false);
        if (!contract.Success || contract.Value is not { Symbol: "ES", Currency: "USD", Multiplier: "50" } definition
            || definition.ContractId != command.EntityId.Contract || definition.SecurityType is not ("Futures" or "FUT"))
            return "ES_DAILY.EXACT_ES_DEFINITION_REQUIRED";
        var rthOpen = TimeZoneInfo.ConvertTimeToUtc(command.EntityId.Date.ToDateTime(new TimeOnly(9, 30)), Eastern);
        if (a.RthOpenUtc != rthOpen || a.CalendarVersion != "ES.Daily.ExchangeCalendar.v1")
            return "ES_DAILY.CALENDAR_EVIDENCE_MISMATCH";
        if (a.History is null || a.History.Id != command.EntityId.HistoryId) return "ES_DAILY.HISTORY_SCOPE_MISMATCH";
        var rosterAuthority = a.History;
        if (a.History.Revision > 0)
        {
            var row = await source.GetEventLogByEventIdAsync(a.HistorySnapshotEventLogId, token).ConfigureAwait(false);
            if (row?.ToDomainEvent() is not EsDailyHistoryStateSnapshottedEvent checkpoint
                || row.StreamVersion != a.HistorySnapshotStreamVersion || checkpoint.EntityId != a.History.Id
                || !MessagePackSerializer.Serialize(a.PressureHistoryOnly
                    ? TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.EsDailyPressureHistoryContext.Select(checkpoint.Definition, a.PriorEligibleSessions)
                    : checkpoint.Definition).SequenceEqual(MessagePackSerializer.Serialize(a.History)))
                return "ES_DAILY.HISTORY_FENCE_SOURCE_MISMATCH";
            rosterAuthority = checkpoint.Definition;
            var historyStream = new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,
                AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, a.History.Id.Format()).StreamId;
            if ((await source.GetEventStreamIdFromDbAsync(historyStream).ConfigureAwait(false))?.EventStreamId != row.EventStreamId)
                return "ES_DAILY.HISTORY_FENCE_OWNER_MISMATCH";
        }
        else if (a.History.Sessions.Length != 0 || a.PriorEligibleSessions.Length != 0 || !a.CaptureOnly)
            return "ES_DAILY.HISTORY_FENCE_REQUIRED";
        var prior = PriorRoster(rosterAuthority, command.EntityId.Date, a.SourceResolution);
        if (prior is null || !a.PriorEligibleSessions.SequenceEqual(prior)) return "ES_DAILY.EXPECTED_HISTORY_ROSTER_MISMATCH";
        if (a.CaptureOnly) return a.FlattenUtc==EsDailySessionCoordinator.FlattenAt(calendar,command.EntityId.Date)
            ||a.FlattenUtc==EsDailySessionCoordinator.FlattenAt(calendar,command.EntityId.Date,EsDailyFlattenPolicy.HistoricalRegularMinute)
            ?null:"ES_DAILY.CALENDAR_EVIDENCE_MISMATCH";
        if (a.Portfolio is null || a.Portfolio.SetId != command.EntityId.ScopeId) return "ES_DAILY.PORTFOLIO_SCOPE_MISMATCH";
        var root = await VersionAsync(a.Portfolio, token).ConfigureAwait(false);
        if (root?.Parameters is not EsDailyPortfolioParameterValue rootValue) return "ES_DAILY.PORTFOLIO_PUBLICATION_MISSING";
        var p = rootValue.Value;
        var references = p.Strategies.Concat([p.Filter!, p.Guard!]).ToArray();
        var children = new List<ParameterSetVersion>();
        foreach (var reference in references)
        {
            var child = await VersionAsync(new(reference.SetId, reference.Version, reference.ComponentCode, reference.PayloadSha256), token).ConfigureAwait(false);
            if (child is null) return "ES_DAILY.BUNDLE_DEPENDENCY_MISSING";
            children.Add(child);
        }
        _ = EsDailyPublishedBundle.Validate(root, children, command.EntityId.Date, clock.GetUtcNow().UtcDateTime);
        if(a.FlattenUtc!=EsDailySessionCoordinator.FlattenAt(calendar,command.EntityId.Date,children.Select(x=>x.Parameters).OfType<EsDailyStrategyParameterValue>().Select(x=>x.Value)))
            return "ES_DAILY.CALENDAR_EVIDENCE_MISMATCH";
        var morningBear = children.Select(v => v.Parameters).OfType<EsDailyStrategyParameterValue>().SingleOrDefault(v => v.Value.Kind == EsDailyStrategyKind.MorningBear)?.Value.MorningBear;
        if (a.MorningBear != morningBear) return "ES_DAILY.MORNING_BEAR_PUBLICATION_MISMATCH";
        if (children.Select(value => value.Parameters).OfType<EsDailyStrategyParameterValue>().Any(value =>
            value.Value.Workflow is not { ActivationId: var activationId, ActivationVersion: > 0, ActivationSha256.Length: 64 } workflow
                || activationId == Guid.Empty || workflow.Deployment.Id == Guid.Empty || workflow.Deployment.Version <= 0))
            return "ES_DAILY.STRATEGY_WORKFLOW_BINDINGS_REQUIRED";
        if (p.AccountAlias != a.AccountAlias || p.FundId != a.FundId || p.PortfolioId != a.PortfolioId
            || p.Guard is null || a.Guard is null || a.Guard.Reference != Neutral(p.Guard))
            return "ES_DAILY.BUNDLE_OWNERSHIP_MISMATCH";
        var scope = EsDailyParameterScopeModel.Create(a.AccountAlias, a.FundId, a.PortfolioId);
        var assigned = await parameters.AssignmentAsync(scope, token).ConfigureAwait(false);
        if (!assigned.Success || assigned.Value?.Assignment is not { Enabled: true } assignment
            || assignment.AssignmentId != a.AssignmentId || assignment.Revision != a.AssignmentRevision
            || Neutral(assignment.Reference) != a.Portfolio)
            return "ES_DAILY.EXACT_ASSIGNMENT_RECEIPT_REQUIRED";
        var guard = ((EsDailyMorningGuardParameterValue)children[^1].Parameters!).Value;
        if (!GuardMatches(a.Guard, guard) || guard.SourceLineage != command.EntityId.SourceLineage)
            return "ES_DAILY.GUARD_PUBLICATION_MISMATCH";
        var calibrationRow = await source.GetEventLogByEventIdAsync(a.Guard.CalculationEventLogId, token).ConfigureAwait(false);
        if (calibrationRow?.ToDomainEvent() is not EsDailyGuardCalibratedEvent calculated || calculated.Id != guard.CalculationEventId
            || calculated.EntityId != command.EntityId.HistoryId || !GuardMatches(calculated.Calibration.Guard, guard))
            return "ES_DAILY.GUARD_CALCULATION_SOURCE_MISMATCH";
        var calibrationStream = new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,
            AcceptEsDailyHistorySessionCommand.Actor, CalculateEsDailyGuardCommand.Verb, command.EntityId.HistoryId.Format()).StreamId;
        if ((await source.GetEventStreamIdFromDbAsync(calibrationStream).ConfigureAwait(false))?.EventStreamId != calibrationRow.EventStreamId)
            return "ES_DAILY.GUARD_CALCULATION_OWNER_MISMATCH";
        var expected = Dates(guard.HistoryStart, guard.HistoryEndExclusive).Where(calendar.IsTradingDate).ToArray();
        if (!calculated.Calibration.ExpectedSessions.SequenceEqual(expected)) return "ES_DAILY.GUARD_COMPLETE_ROSTER_REQUIRED";
        return null;
    }

    public async ValueTask<string?> SourceRejectionAsync(ObserveEsDailyFramesCommand command, CancellationToken token)
    {
        if (command.Frames is not { Length: > 0 and <= 4096 }) return "ES_DAILY.SOURCE_BATCH_INVALID";
        if (command.AllowInputRecovery && (command.NativeCursor is null || clock is TomasAI.IFM.Shared.Time.IMessageClockIdentity))
            return "ES_DAILY.LIVE_INPUT_RECOVERY_ONLY";
        var maximumNs = Ns(clock.GetUtcNow());
        var session = await sessions.SessionAsync(command.EntityId, token).ConfigureAwait(false);
        if (session is null || session.Activation.SourceEpoch != command.SourceEpoch) return "ES_DAILY.SOURCE_SESSION_MISMATCH";
        // Retry of a committed operation is not a new market observation. The
        // command owner still verifies the exact original payload fingerprint.
        if (session.Operations.Any(operation => operation.CommandId == command.CommandId)) return null;
        if (command.NativeCursor is { } old && session.NativeCursor is { } cursor && old.Epoch == cursor.Epoch
            && old.LastOrdinal <= cursor.LastOrdinal && await SourceAlreadyCommittedAsync(command, token).ConfigureAwait(false)) return null;
        if (command.NativeCursor is { } incoming && session.NativeCursor is { } previous && incoming.Epoch != previous.Epoch)
        {
            var owner = TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor.FuturesItiLocalCommandEndpoint.Current;
            var descriptor = new GenerateFuturesItiSignalCommand(command.EntityId.Contract, command.EntityId.Date,
                TimeFrameType.Daily, DateTime.UnixEpoch, 0, 0);
            var stream = new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,
                GenerateFuturesItiSignalCommand.Actor, GenerateFuturesItiSignalCommand.Verb, descriptor.EntityId.Format()).StreamId;
            if (!command.VerifiedEpochStart || incoming.FirstOrdinal != 1 || owner is null
                || !await owner.ProveProcessedEpochHandoffAsync(stream, previous.Epoch, previous.LastOrdinal, incoming.Epoch, token).ConfigureAwait(false))
                return "ES_DAILY.NATIVE_EPOCH_HANDOFF_UNPROVEN";
        }
        if (!session.Activation.CaptureOnly && command.NativeCursor is not { EntryAllowed: false }
            && command.Frames.Any(frame => frame.EventNs < maximumNs - 15_000_000_000))
            return "ES_DAILY.SOURCE_FRAME_STALE";
        if (command.NativeCursor is null && !session.Activation.CaptureOnly
            && command.Frames.Any(frame => !TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyIndicatorCohort.IsCurrent(frame)))
            return "ES_DAILY.LATEST_COMPLETED_INDICATOR_COHORT_REQUIRED";
        if (command.NativeCursor is { IndicatorsUnavailable: true } unavailable)
            return unavailable.EntryAllowed || command.Frames.Any(frame => frame.EventNs > maximumNs || frame.Price <= 0
                || frame.Price % .25m != 0 || frame.Size <= 0) ? "ES_DAILY.UNQUALIFIED_SOURCE_CANNOT_ENTER" : null;
        foreach (var frame in command.Frames.DistinctBy(frame => frame.Indicators))
        {
            var e = frame.Indicators;
            if (e is null || e.EmaEventLogId <= 0 || e.AtrEventLogId <= 0 || frame.EventNs > maximumNs
                || e.PublishedNs > frame.EventNs) return "ES_DAILY.INDICATOR_RECEIPTS_REQUIRED";
            var originals = await source.ReadEventLogOwnershipPairAsync(e.EmaEventLogId, e.AtrEventLogId, token).ConfigureAwait(false);
            if (originals.Count > 2 || originals.Any(row => row.Event.EventVersion != e.EmaEventLogId && row.Event.EventVersion != e.AtrEventLogId))
                return "ES_DAILY.INDICATOR_SOURCE_MISMATCH";
            var emaOriginal = originals.SingleOrDefault(row => row.Event.EventVersion == e.EmaEventLogId);
            var atrOriginal = originals.SingleOrDefault(row => row.Event.EventVersion == e.AtrEventLogId);
            var emaRow = emaOriginal?.Event;
            var atrRow = atrOriginal?.Event;
            if (emaRow?.ToDomainEvent() is not FuturesEmaSignalGeneratedEvent ema
                || atrRow?.ToDomainEvent() is not FuturesAtrSignalGeneratedEvent atr || ema.Id != e.EmaEventId || atr.Id != e.AtrEventId
                || ema.FuturesEmaSignal is not { IsWarm: true, IsProvisional: false } stack
                || stack.Ema20 is not { } ema20 || stack.Ema50 is not { } ema50 || stack.Ema200 is not { } ema200
                || atr.FuturesAtrSignal is not { IsWarm: true, PeriodLength: 14, TimePeriod: TimeFrameType.FiveMinutes } range
                || range.ContractId != command.EntityId.Contract || stack.Metadata.ContractId != command.EntityId.Contract
                || stack.Metadata.TimeFrame != TimeFrameType.FiveMinutes || !stack.Metadata.IsValid
                || !EsDailyIndicatorReceiptReader.EmaOwnerCandidates(command.EntityId.Contract).Contains(ema.EntityId)
                || ema.EntityId.MarketSeriesIdentity != stack.Metadata.MarketSeriesIdentity
                || ema.EntityId.MarketSeriesIdentity != ema.Observation.MarketSeriesIdentity
                || range.Metadata is not { IsValid: true } metadata
                || !ema.Observation.IsComplete || !ema.Observation.IsValid || ema.Observation.TimeFrame != TimeFrameType.FiveMinutes
                || Ns(ema.Observation.IntervalEndUtc) != e.BarEndNs
                || Math.Max(Ns(stack.Metadata.CalculatedAtUtc), Ns(metadata.CalculatedAtUtc)) != e.PublishedNs
                || (double)ema20 != e.Ema20 || (double)ema50 != e.Ema50 || (double)ema200 != e.Ema200 || range.AtrValue != e.Atr14)
                return "ES_DAILY.INDICATOR_SOURCE_MISMATCH";
            var lineage = await EsDailyIndicatorLineage.ReadAsync(source, ema, atr, token).ConfigureAwait(false);
            if (lineage is null)
                return "ES_DAILY.INDICATOR_SOURCE_LINEAGE_UNPROVEN";
            var emaOwner = new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,
                GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb,
                ema.EntityId.Format());
            var atrOwner = new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,
                GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb,
                new FuturesAtrSignalEntityId(command.EntityId.Contract, command.NativeCursor is not null ? atr.EntityId.ValueDate : command.EntityId.Date, TimeFrameType.FiveMinutes, 14).Format());
            if (emaOriginal?.OwnerStreamId != emaRow.EventStreamId || emaOriginal.OwnerStream != emaOwner.StreamId
                || atr.EntityId.ValueDate > command.EntityId.Date
                || atrOriginal?.OwnerStreamId != atrRow.EventStreamId || atrOriginal.OwnerStream != atrOwner.StreamId)
                return "ES_DAILY.INDICATOR_SOURCE_OWNER_MISMATCH";
        }
        if (command.Frames.Any(frame => frame.EventNs > maximumNs)) return "ES_DAILY.SOURCE_FUTURE_FRAME";
        return null;
    }

    public async ValueTask<bool> SourceAlreadyCommittedAsync(ObserveEsDailyFramesCommand command, CancellationToken token)
    {
        var rows = await source.FindAggregateEventsAsync(command.StreamId, command.CommandId, token).ConfigureAwait(false);
        var snapshot = rows.Select(row => row.ToDomainEvent()).OfType<EsDailySessionStateSnapshottedEvent>()
            .SingleOrDefault(fact => fact.EntityId == command.EntityId);
        if (snapshot is null) return false;
        var operation = snapshot.Definition.Operations.SingleOrDefault(value => value.CommandId == command.CommandId);
        if (operation?.RequestHash != TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailySessionCommands.SourceFingerprint(command))
            throw new InvalidOperationException("ES_DAILY.SESSION_CONFLICTING_DUPLICATE");
        return true;
    }

    DateOnly[]? PriorRoster(EsDailyHistoryDefinition history, DateOnly date, string resolution)
    {
        var first = history.Sessions.Where(session => session.SourceResolution == resolution).Select(session => session.Date).DefaultIfEmpty(date).Min();
        var selected = new List<DateOnly>();
        for (var day = date.AddDays(-1); day >= first && selected.Count < 5; day = day.AddDays(-1))
        {
            if (!calendar.IsTradingDate(day)) continue;
            var session = history.Sessions.SingleOrDefault(value => value.Date == day);
            if (session is null || session.Eligible && session.SourceResolution != resolution) return null;
            if (session.Eligible) selected.Add(day);
        }
        return selected.Order().ToArray();
    }
    async Task<ParameterSetVersion?> VersionAsync(EsDailyParameterReference reference, CancellationToken token)
    {
        var result = await parameters.StateAsync(reference.SetId, token).ConfigureAwait(false);
        return result.Success ? result.Value?.Versions.SingleOrDefault(version => Neutral(version.Reference) == reference) : null;
    }
    static EsDailyParameterReference Neutral(ParameterVersionRef value) => new(value.SetId, value.Version, value.ComponentCode, value.PayloadSha256);
    static IEnumerable<DateOnly> Dates(DateOnly start, DateOnly end) { for (var date = start; date < end; date = date.AddDays(1)) yield return date; }
    static long Ns(DateTimeOffset at) => checked((at.UtcTicks - DateTime.UnixEpoch.Ticks) * 100);
    static bool GuardMatches(EsDailyGuardSnapshot snapshot, EsDailyMorningGuardParameterSet value)
        => snapshot.ForecastMonth == value.ForecastMonth && snapshot.CalculationEventId == value.CalculationEventId
        && snapshot.HistoryFenceHash == value.HistoryFenceHash && snapshot.HistoryStart == value.HistoryStart
        && snapshot.HistoryWaves == value.HistoryWaves && snapshot.Signal15Samples == value.Signal15Samples
        && snapshot.MaximumEvidenceNs == value.MaximumEvidenceNs && snapshot.AtrQ40 == value.AtrQ40
        && snapshot.EfficiencyQ40 == value.EfficiencyQ40 && snapshot.VwapQ80 == value.VwapQ80
        && snapshot.RthReturnQ80 == value.RthReturnQ80 && snapshot.DownsideQ60 == value.DownsideQ60;
}
