using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

/// <summary>Provider-free, sequential bounded-file preflight. It never creates a
/// run clock, actor session or ledger and never admits future payloads to business
/// services. Native parsing/decoding is supplied by the existing offline boundary.</summary>
public sealed class ReplaySessionPlanPreflight(IMarketSessionCalendar calendar,
    IReplayMarketArchiveDecoder decoder, Func<string, string, ExactInstrumentDefinition> projectDefinition,
    Func<ExactInstrumentDefinition, string, string?, bool, bool, FuturesContractV3ReadModel> projectFuture)
{
    const string Prefix = "BACKTEST.SESSION_PLAN.";
    const int MaximumSessions = 2048;
    readonly NoBusinessCalls noBusiness = new();

    public async Task<ReplaySessionPlanPreflightReceipt> ValidateAsync(ReplaySessionPlan plan,
        TimeSpan archivePhysicalBudget, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (archivePhysicalBudget <= TimeSpan.Zero || archivePhysicalBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentOutOfRangeException(nameof(archivePhysicalBudget));
        token.ThrowIfCancellationRequested();
        var frozen = Freeze(plan);
        ValidateHeader(frozen);
        var expected = Dates(frozen.StartDate, frozen.EndDateInclusive).Where(calendar.IsTradingDate).ToArray();
        if (!expected.SequenceEqual(frozen.Sessions.Select(value => value.Market.ValueDate)))
            throw Failure("COMPLETE_ORDERED_TRADING_ROSTER_REQUIRED");
        var history = await HistoryAsync(frozen, token).ConfigureAwait(false);
        var prior = history.ToHashSet();
        List<ReplaySessionPreflightEvidence> evidence = [];
        DateTimeOffset? priorEnd = null;
        for (var index = 0; index < frozen.Sessions.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var slice = frozen.Sessions[index]; var market = slice.Market;
            if (slice.Sequence != index + 1 || slice.SessionEpoch == Guid.Empty
                || frozen.Sessions.Take(index).Any(value => value.SessionEpoch == slice.SessionEpoch))
                throw Failure("DISTINCT_ORDERED_SESSION_EPOCH_REQUIRED");
            var bounds = calendar.GetSession(market.ValueDate);
            if (slice.ExchangeSession != bounds || slice.ExchangeSession.StartUtc.Offset != TimeSpan.Zero || slice.ExchangeSession.EndUtc.Offset != TimeSpan.Zero
                || bounds.StartUtc.Offset != TimeSpan.Zero || bounds.EndUtc.Offset != TimeSpan.Zero
                || bounds.StartUtc >= bounds.EndUtc || priorEnd > bounds.StartUtc
                || market.InitialHistoryStartUtc.Offset != TimeSpan.Zero || market.BusinessStartUtc.Offset != TimeSpan.Zero
                || market.BusinessExclusiveEndUtc.Offset != TimeSpan.Zero || market.InitialHistoryStartUtc >= market.BusinessStartUtc
                || market.BusinessStartUtc < bounds.StartUtc || market.BusinessExclusiveEndUtc > bounds.EndUtc
                || market.BusinessStartUtc >= market.BusinessExclusiveEndUtc)
                throw Failure("EXACT_EXCHANGE_SESSION_REQUIRED");
            priorEnd = bounds.EndUtc;
            var month = new DateOnly(market.ValueDate.Year, market.ValueDate.Month, 1);
            var requiredPrior = Dates(month.AddMonths(-6), market.ValueDate.AddDays(-1)).Where(calendar.IsTradingDate).ToArray();
            if (requiredPrior.Any(date => !prior.Contains(date))) throw Failure("CAUSAL_HISTORY_COVERAGE_REQUIRED");
            List<string> hashes = [];
            await VerifySourcesAsync(market, hashes, token).ConfigureAwait(false);
            await ValidateDefinitionAsync(market, token).ConfigureAwait(false);
            await CalendarAsync(market, frozen.Identity, hashes, token).ConfigureAwait(false);
            var quotes = await QuotesAsync(market, hashes, archivePhysicalBudget, token).ConfigureAwait(false);
            evidence.Add(new(slice.Sequence, slice.SessionEpoch, market.ValueDate, market.Contract, month.AddMonths(-6), month,
                requiredPrior.Length, quotes, Array.AsReadOnly(hashes.Distinct(StringComparer.Ordinal).ToArray())));
            // This is only a prospective dependency roster. Runtime must replace
            // it with the normal, durably completed session-history receipt.
            prior.Add(market.ValueDate);
        }
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(frozen)));
        return new(frozen, hash, Array.AsReadOnly(history), Array.AsReadOnly(evidence.ToArray()));
    }

    static ReplaySessionPlan Freeze(ReplaySessionPlan plan)
    {
        if (plan.Sessions is null || plan.Strategies is null || plan.Sessions.Count is < 1 or > MaximumSessions)
            throw Failure("BOUNDED_SESSIONS_REQUIRED");
        return plan with { Strategies = Array.AsReadOnly(plan.Strategies.ToArray()), Sessions = Array.AsReadOnly(plan.Sessions.Select(slice =>
        {
            if (slice?.Market is not { } source || source.MarketArchives is null) throw Failure("SESSION_SOURCE_REQUIRED");
            return slice with { Market = source with { MarketArchives = Array.AsReadOnly(source.MarketArchives.ToArray()),
                AdditionalWarmup = source.AdditionalWarmup is null ? null : Array.AsReadOnly(source.AdditionalWarmup.ToArray()),
                AdditionalEconomicCalendars = source.AdditionalEconomicCalendars is null ? null : Array.AsReadOnly(source.AdditionalEconomicCalendars.ToArray()) } };
        }).ToArray()) };
    }
    static void ValidateHeader(ReplaySessionPlan plan)
    {
        var account = plan.Account;
        if (plan.Version != 1 || plan.Scope != "ES.Daily.EmulatorResearch.v1" || plan.Identity is null
            || plan.StartDate == default || plan.EndDateInclusive < plan.StartDate
            || plan.EndDateInclusive.DayNumber - plan.StartDate.DayNumber > 3660 || !Hash(plan.StrategyPresetSha256)
            || account is null || string.IsNullOrWhiteSpace(account.Alias) || account.Alias.Length > 128
            || account.PortfolioId <= 0 || account.FundId <= 0 || account.Currency != "USD" || account.InitialCapital <= 0
            || account.FuturesCashPolicy != "IntradayEsVariationMargin.v1"
            || !plan.Strategies.Order().SequenceEqual(new[] { EsDailyStrategyKind.MorningBull,
                EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension }.Order()))
            throw Failure("EXPLICIT_ES_DAILY_RUN_ACCOUNT_AND_POLICIES_REQUIRED");
    }
    async Task<DateOnly[]> HistoryAsync(ReplaySessionPlan plan, CancellationToken token)
    {
        var source = plan.InitialHistoryManifest;
        if (source is null || source.Bytes > 1024 * 1024) throw Failure("BOUNDED_INITIAL_HISTORY_REQUIRED");
        await using var file = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(file.Input, cancellationToken: token).ConfigureAwait(false);
        var root = document.RootElement; var month = new DateOnly(plan.StartDate.Year, plan.StartDate.Month, 1);
        if (root.GetProperty("Version").GetString() != "ES.Daily.LocalArchiveManifest.v1"
            || !root.GetProperty("HistoricalOnly").GetBoolean() || root.GetProperty("NetworkAccess").GetBoolean()
            || DateOnly.FromDateTime(root.GetProperty("GuardCalibrationStart").GetDateTime()) != month.AddMonths(-6)
            || DateOnly.FromDateTime(root.GetProperty("GuardCalibrationEndExclusive").GetDateTime()) != month)
            throw Failure("PRIOR_SIX_MONTH_HISTORY_REQUIRED");
        var rows = root.GetProperty("Entries").EnumerateArray().ToArray();
        if (rows.Length is < 1 or > 250 || rows.Any(row =>
            row.GetProperty("Contract").GetString() is not { Length: 10 } contract
            || !contract.StartsWith("ES", StringComparison.Ordinal)
            || !DateOnly.TryParseExact(contract.AsSpan(2), "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _)
            || string.IsNullOrWhiteSpace(row.GetProperty("Key").GetString())))
            throw Failure("ES_DAILY_HISTORY_SOURCE_IDENTITY_REQUIRED");
        var dates = rows.Select(row => DateOnly.ParseExact(row.GetProperty("Date").GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var expected = Dates(month.AddMonths(-6), plan.StartDate.AddDays(-1)).Where(calendar.IsTradingDate).ToArray();
        if (dates.Length is < 1 or > 250 || dates.Distinct().Count() != dates.Length || dates.Any(date => date >= plan.StartDate)
            || !dates.Order().SequenceEqual(expected)) throw Failure("INITIAL_HISTORY_MUST_BE_COMPLETE_AND_PRIOR_ONLY");
        return dates.Order().ToArray();
    }
    async Task VerifySourcesAsync(ReplayEsDataset market, List<string> hashes, CancellationToken token)
    {
        if (market.Version != 1 || market.Definitions.Dataset != "GLBX.MDP3" || market.Warmup.Dataset != "GLBX.MDP3"
            || market.Contract is not { Length: 10 } || !market.Contract.StartsWith("ES", StringComparison.Ordinal)
            || market.OriginalDefinitions.Sha256 != market.Definitions.SourceSha256
            || market.OriginalWarmup.Sha256 != market.Warmup.SourceSha256
            || market.Contract != market.Warmup.Contract || market.ProviderSymbol != market.Warmup.ProviderSymbol
            || market.Instrument == 0 || market.Instrument != market.Warmup.Instrument || market.Publisher == 0 || market.Publisher != market.Warmup.Publisher
            || market.MarketArchives.Count is < 1 or > 4 || market.AdditionalWarmup is { Count: > 7 }
            || market.AdditionalEconomicCalendars is { Count: > 32 } || market.ReplayExecutable is null)
            throw Failure("MATCHING_LOCAL_ES_SOURCES_REQUIRED");
        var files = new List<ReplayLocalFile> { market.NativeLibrary, market.ReplayExecutable, market.OriginalDefinitions,
            market.OriginalWarmup, new(market.Warmup.PreparedPath, market.Warmup.PreparedLength, market.Warmup.PreparedSha256) };
        foreach (var dependency in market.AdditionalWarmup ?? [])
        {
            if (dependency.Original.Sha256 != dependency.Prepared.SourceSha256 || dependency.Prepared.Dataset != "GLBX.MDP3"
                || dependency.Prepared.Contract != market.Contract || dependency.Prepared.Instrument != market.Instrument
                || dependency.Prepared.Publisher != market.Publisher || dependency.Prepared.ProviderSymbol != market.ProviderSymbol)
                throw Failure("WARMUP_SOURCE_MAPPING_CHANGED");
            files.Add(dependency.Original); files.Add(new(dependency.Prepared.PreparedPath, dependency.Prepared.PreparedLength, dependency.Prepared.PreparedSha256));
        }
        foreach (var source in files)
        {
            await using var lease = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, token).ConfigureAwait(false);
            hashes.Add(lease.Sha256);
        }
        hashes.Add(market.Definitions.PreparedSha256);
    }
    internal async Task ValidateDefinitionAsync(ReplayEsDataset market, CancellationToken token)
    {
        var prepared = await ReplayDefinitionPreparation.ReadWithProjectionAsync(projectDefinition, market.Definitions,
            market.InitialHistoryStartUtc, token).ConfigureAwait(false);
        var matches = prepared.Definitions.Where(value => value.RawSymbol == market.ProviderSymbol).Take(2).ToArray();
        if (matches.Length != 1) throw new ReplayNoCoverageException("SessionAsOfEsDefinition");
        var value = matches[0]; var model = value.Summary;
        if (value.Dataset != "GLBX.MDP3" || value.Asset != "ES" || value.InstrumentClass != "F" || value.Currency != "USD"
            || value.InstrumentId != market.Instrument || value.PublisherId != market.Publisher
            || model.MinimumPriceIncrement != 250_000_000 || model.MaturityDate is not { } expiry
            || market.Contract != FormattableString.Invariant($"ES{expiry:yyyyMMdd}")) throw Failure("ES_DEFINITION_ECONOMICS_MISMATCH");
        if (expiry <= market.ValueDate) throw new ReplayNoCoverageException("SessionContractExpiryOrAssignment");
        // contract_multiplier is a provider deliverable count (and may be
        // undefined). Use the same source-backed native economics normalizer as
        // the ordinary configured futures catalog, never that raw field.
        var normalized = projectFuture(value, market.Contract, null, true, false);
        var digest = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value.Json)));
        if (normalized.SchemaVersion < 1 || normalized.Dataset != value.Dataset || normalized.PublisherId != value.PublisherId
            || normalized.InstrumentId != value.InstrumentId || normalized.RawSymbol != market.ProviderSymbol
            || normalized.ContractId != market.Contract || normalized.Symbol != "ES" || normalized.LocalSymbol != market.ProviderSymbol
            || normalized.Currency != "USD" || normalized.MultiplierValue != 50m || normalized.TickSize != .25m
            || normalized.LastTradeDate != expiry || normalized.ExpirationUtc is not { } expiration
            || DateOnly.FromDateTime(expiration.UtcDateTime) != expiry || normalized.LastTradingUtc is not { } lastTrading
            || DateOnly.FromDateTime(lastTrading.UtcDateTime) != expiry || normalized.DefinitionDigest != digest
            || string.IsNullOrWhiteSpace(normalized.MappingVersion)) throw Failure("ES_DEFINITION_ECONOMICS_MISMATCH");
    }
    async Task CalendarAsync(ReplayEsDataset market, ReplayGeneration identity, List<string> hashes, CancellationToken token)
    {
        if (market.EconomicCalendar is null) throw new ReplayNoCoverageException("SessionOriginalEconomicCalendar");
        DateTimeOffset? previous = null;
        var sources = new[] { market.EconomicCalendar }.Concat(market.AdditionalEconomicCalendars ?? []).ToArray();
        if (sources.Select(value => value.Sha256).Distinct(StringComparer.Ordinal).Count() != sources.Length)
            throw Failure("DISTINCT_CALENDAR_VERSIONS_REQUIRED");
        foreach (var source in sources)
        {
            if (source.Bytes > 4 * 1024 * 1024) throw Failure("BOUNDED_CALENDAR_REQUIRED");
            await using var file = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(file.Input, cancellationToken: token).ConfigureAwait(false);
            var at = document.RootElement.GetProperty("AsOfUtc").GetDateTimeOffset();
            if (at.Offset != TimeSpan.Zero || at >= market.BusinessExclusiveEndUtc || previous >= at
                || previous is null && at > market.BusinessStartUtc)
                throw Failure("CALENDAR_AVAILABILITY_ORDER_REQUIRED");
            var archive = await ReplayEconomicCalendarImport.OpenAsync(source.Path, source.Bytes, source.Sha256,
                new ReplayTimeProvider(at, identity), noBusiness, noBusiness, token).ConfigureAwait(false);
            var covered = archive.Evidence.Select(value => value.ValueDate).ToHashSet();
            if (Enumerable.Range(-1, 3).Any(offset => !covered.Contains(market.ValueDate.AddDays(offset))))
                throw new ReplayNoCoverageException("SessionOriginalCalendarThreeDayCoverage");
            previous = at; hashes.Add(source.Sha256);
        }
    }
    async Task<ReplayExecutableQuoteEvidence> QuotesAsync(ReplayEsDataset market, List<string> hashes, TimeSpan budget, CancellationToken token)
    {
        var archives = market.MarketArchives;
        if (archives.Select(value => value.SourceId).Distinct(StringComparer.Ordinal).Count() != archives.Count
            || archives.Select(value => value.NativeSource).Distinct().Count() != archives.Count
            || archives.Any(value => value.NativeSource == 0 || string.IsNullOrWhiteSpace(value.SourceId)
                || value.CoverageStartUtc.Offset != TimeSpan.Zero || value.CoverageExclusiveEndUtc.Offset != TimeSpan.Zero || value.CoverageStartUtc >= value.CoverageExclusiveEndUtc)
            || archives[0].CoverageStartUtc > market.InitialHistoryStartUtc || archives[^1].CoverageExclusiveEndUtc < market.BusinessExclusiveEndUtc
            || archives.Zip(archives.Skip(1)).Any(pair => pair.First.CoverageExclusiveEndUtc != pair.Second.CoverageStartUtc))
            throw new ReplayNoCoverageException("SessionContiguousExecutableMbp10Coverage");
        long frames = 0, quotes = 0; DateTimeOffset? first = null, last = null;
        foreach (var source in archives)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(budget);
            await using var file = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, deadline.Token).ConfigureAwait(false);
            ulong ordinal = 0; long available = 0;
            await foreach (var frame in decoder.ReadReplayMbp10Async(file.Input, source.Path, source.Bytes, source.Sha256,
                "GLBX.MDP3", source.NativeSource, budget, deadline.Token).ConfigureAwait(false))
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (frame.Schema != 2 || frame.Source != source.NativeSource || frame.Instrument != market.Instrument || frame.Publisher != market.Publisher
                    || frame.Ordinal <= ordinal || frame.AvailableNs < available || frame.EventNs <= 0 || frame.ReceiveNs <= 0
                    || frame.AvailableNs < frame.EventNs || frame.AvailableNs < frame.ReceiveNs)
                    throw Failure("ORIGINAL_MBP10_FRAME_MAPPING_OR_ORDER_CHANGED");
                ordinal = frame.Ordinal; available = frame.AvailableNs;
                var at = DateTimeOffset.UnixEpoch.AddTicks(frame.AvailableNs / 100);
                if (at < source.CoverageStartUtc || at >= source.CoverageExclusiveEndUtc) throw Failure("SOURCE_FRAME_OUTSIDE_FROZEN_COVERAGE");
                frames++;
                if (at < market.BusinessStartUtc || at >= market.BusinessExclusiveEndUtc) continue;
                if ((frame.Presence & 1) == 0 || frame.Bid is <= 0 or >= long.MaxValue || frame.Ask is <= 0 or >= long.MaxValue
                    || frame.Ask < frame.Bid || frame.BidSize == 0 || frame.AskSize == 0
                    || frame.Bid % 250_000_000 != 0 || frame.Ask % 250_000_000 != 0) continue;
                first ??= at; last = at; quotes++;
            }
            hashes.Add(source.Sha256);
        }
        if (quotes == 0 || first is null || last is null) throw new ReplayNoCoverageException("SessionActualExecutableBidAsk");
        return new(frames, quotes, first.Value, last.Value);
    }
    static IEnumerable<DateOnly> Dates(DateOnly first, DateOnly last)
    { for (var day = first.DayNumber; day <= last.DayNumber; day++) yield return DateOnly.FromDayNumber(day); }
    static bool Hash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    static InvalidDataException Failure(string code) => new(Prefix + code);
    sealed class NoBusinessCalls : IActorService, IDownloadLogCommandApi
    {
        public ValueTask<ServiceResult<Guid>> SendAsync<T, TId>(T command, TId id) where T : class, ICommand<TId> where TId : IActorEntityId => throw new InvalidOperationException(Prefix + "PREFLIGHT_ACTOR_CALL_FORBIDDEN");
        public ValueTask<ServiceResult<T>> RequestAsync<T, TQuery>(TQuery query) where TQuery : class, IQuery<T> where T : class => throw new InvalidOperationException(Prefix + "PREFLIGHT_ACTOR_CALL_FORBIDDEN");
        public ValueTask<ServiceResult<Guid>> RequestAsync<T, TId>(T command) where T : class, ICommand<TId> where TId : IActorEntityId => throw new InvalidOperationException(Prefix + "PREFLIGHT_ACTOR_CALL_FORBIDDEN");
        public ValueTask<ServiceResult<GuidResult>> RecordAsync(MarketDataDownloadOutcome value, CancellationToken token = default) => throw new InvalidOperationException(Prefix + "PREFLIGHT_DOWNLOAD_COMMIT_FORBIDDEN");
    }
}
