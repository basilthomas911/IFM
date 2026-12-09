using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Reapplies original, point-in-time accepted calendar facts through their
/// owning command actor. It cannot acquire provider data or rewrite download times.</summary>
public sealed class ReplayEconomicCalendarImport : IFmpMarketDataImportCoordinator, IReplayClockBinding
{
    static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    readonly ReplayTimeProvider clock;
    readonly IActorService actors;
    readonly IDownloadLogCommandApi downloads;
    readonly IReadOnlyDictionary<DateOnly, EconomicCalendarsImportedCompleteEvent> accepted;
    readonly DateTimeOffset asOf;
    public TimeProvider BusinessClock => clock;
    public DateTimeOffset AsOfUtc => asOf;
    public IReadOnlyList<ReplayCalendarEvidence> Evidence => accepted.OrderBy(pair => pair.Key)
        .Select(pair => new ReplayCalendarEvidence(pair.Key, pair.Value.CommandId, pair.Value.Id,
            pair.Value.DownloadOutcome!.FinishedAtUtc, pair.Value.DownloadOutcome.ComputeHash(), pair.Value.EconomicCalendars.Length)).ToArray();

    ReplayEconomicCalendarImport(ReplayTimeProvider clock, IActorService actors, IDownloadLogCommandApi downloads,
        DateTimeOffset asOf, IReadOnlyDictionary<DateOnly, EconomicCalendarsImportedCompleteEvent> accepted)
        => (this.clock, this.actors, this.downloads, this.asOf, this.accepted) = (clock, actors, downloads, asOf, accepted);

    public static async Task<ReplayEconomicCalendarImport> OpenAsync(string path, long length, string sha256,
        ReplayTimeProvider clock, IActorService actors, IDownloadLogCommandApi downloads, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(actors); ArgumentNullException.ThrowIfNull(downloads);
        if (length > 4 * 1024 * 1024) throw new InvalidDataException("REPLAY.CALENDAR.ARCHIVE_TOO_LARGE");
        await using var lease = await VerifiedReplayArchive.OpenAsync(path, length, sha256, token).ConfigureAwait(false);
        var archive = await JsonSerializer.DeserializeAsync<CalendarArchive>(lease.Input, Json, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("REPLAY.CALENDAR.EMPTY_ARCHIVE");
        if (archive.Version != 1 || archive.Kind != "OriginalAcceptedEconomicCalendarEvents"
            || archive.AsOfUtc.Offset != TimeSpan.Zero || archive.AsOfUtc > clock.GetUtcNow()
            || archive.Rows is not { Length: > 0 and <= 370 })
            throw new InvalidDataException("REPLAY.CALENDAR.INVALID_ARCHIVE");
        Dictionary<DateOnly, EconomicCalendarsImportedCompleteEvent> facts = [];
        foreach (var row in archive.Rows)
        {
            if (row.EventVersion <= 0 || row.StreamVersion != 1
                || row.EventType?.Split(',')[0] != typeof(EconomicCalendarsImportedCompleteEvent).FullName
                || row.Stream != $"market-data/economic-calendar/accepted/{row.ImportCommandId:N}")
                throw new InvalidDataException("REPLAY.CALENDAR.INVALID_EVENT_IDENTITY");
            var value = EventLogMessagePackCodec.Shared.Deserialize<EconomicCalendarsImportedCompleteEvent>(
                row.EventVersion, Convert.FromBase64String(row.EventPayloadBase64));
            var outcome = value.DownloadOutcome ?? throw new InvalidDataException("REPLAY.CALENDAR.MISSING_OUTCOME");
            outcome.Validate();
            if (value.Id != row.SourceTerminalEventId || value.CommandId != row.ImportCommandId
                || outcome.ImportCommandId != row.ImportCommandId || outcome.SourceTerminalEventId != row.SourceTerminalEventId
                || outcome.ValueDate != row.ValueDate || outcome.Dataset != MarketDataDownloadDataset.EconomicCalendar
                || outcome.Provider != "FMP" || outcome.Scope != "US" || outcome.Status != MarketDataDownloadStatus.Completed
                || outcome.RequestedAtUtc != row.RequestedAtUtc.UtcDateTime || outcome.FinishedAtUtc != row.FinishedAtUtc.UtcDateTime
                || row.RequestedAtUtc.Offset != TimeSpan.Zero || row.FinishedAtUtc.Offset != TimeSpan.Zero
                || outcome.FinishedAtUtc > archive.AsOfUtc.UtcDateTime || outcome.ComputeHash() != row.PayloadSha256
                || value.EconomicCalendars is null || outcome.PersistedRecordCount != value.EconomicCalendars.LongLength
                || DateOnly.FromDateTime(value.ImportedDate) != row.ValueDate
                || MarketDataDownloadOutcome.CanonicalScope(value.CountryCodes) != "US"
                || !facts.TryAdd(row.ValueDate, value))
                throw new InvalidDataException("REPLAY.CALENDAR.POINT_IN_TIME_EVIDENCE_MISMATCH");
        }
        return new(clock, actors, downloads, archive.AsOfUtc, facts);
    }

    public async Task<FmpMarketDataImportResult> ImportAsync(FmpMarketDataImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IncludeTreasury || !request.IncludeEconomicCalendar
            || MarketDataDownloadOutcome.CanonicalScope(request.CountryCodes) != "US"
            || request.FromInclusive == default || request.ToInclusive < request.FromInclusive
            || request.ToInclusive.DayNumber - request.FromInclusive.DayNumber > 30 || clock.GetUtcNow() < asOf)
            throw new ReplayNoCoverageException("EconomicCalendarRequest");
        List<EconomicCalendarsImportedCompleteEvent> selected = [];
        for (var date = request.FromInclusive; date <= request.ToInclusive; date = date.AddDays(1))
            selected.Add(accepted.TryGetValue(date, out var fact) ? fact : throw new ReplayNoCoverageException("EconomicCalendarDate"));
        // Validate the complete requested range before sending any business command.
        List<FmpImportDateResult> results = [];
        foreach (var fact in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = new ApplyEconomicCalendarsImportCommand
            {
                CommandId = fact.Id, EntityId = fact.EntityId, Accepted = fact,
                Subject = new(ActorType.Command, ImportEconomicCalendarsCommand.Actor,
                    ApplyEconomicCalendarsImportCommand.Verb, fact.EntityId.Format())
            };
            var applied = await actors.RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(command, cancellationToken).ConfigureAwait(false);
            if (!applied.Success) throw new IOException($"REPLAY.CALENDAR.APPLY_FAILED:{applied.ErrorCode}");
            var logged = await downloads.RecordAsync(fact.DownloadOutcome!, cancellationToken).ConfigureAwait(false);
            if (!logged.Success) throw new IOException($"REPLAY.CALENDAR.COVERAGE_COMMIT_FAILED:{logged.ErrorCode}");
            results.Add(new(fact.DownloadOutcome!.ValueDate, FmpImportDataset.EconomicCalendar,
                FmpImportDateStatus.Submitted, fact.CommandId, 0, null));
        }
        return new(request.FromInclusive, request.ToInclusive, selected.Count, results.Count, 0, 0, false, results);
    }

    public sealed record CalendarArchive(int Version, string Kind, DateTimeOffset AsOfUtc, CalendarEvent[] Rows);
    public sealed record CalendarEvent(DateOnly ValueDate, DateTimeOffset RequestedAtUtc, DateTimeOffset FinishedAtUtc,
        Guid ImportCommandId, Guid SourceTerminalEventId, string PayloadSha256, long EventVersion, long StreamVersion,
        string Stream, string EventType, string EventPayloadBase64);
}

public sealed record ReplayCalendarEvidence(DateOnly ValueDate, Guid ImportCommandId, Guid SourceTerminalEventId,
    DateTime FinishedAtUtc, string OutcomeSha256, int RecordCount);
