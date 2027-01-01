using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Shared.EventModelActor;

namespace IFM.Qualification.EsDailyLiveSource;

public sealed record PreparedSourceRow(BacktestingPreparedCompactTrade Trade, GenerateFuturesItiSignalCommand Command,
    EsDailyIndicatorEvidence Indicators, HistoricalIndicatorPresence Presence)
{
    public BacktestingPreparedReplayRecord MarketRow { get; init; } = null!;
}

/// <summary>Cold fixture adapter. No financial authority and no assertion that historical availability was observed live.</summary>
public sealed class PreparedCaseFeed
{
    public BacktestingPreparedSessionPayload Payload { get; }
    public BacktestingPreparedCausalSource Source { get; }
    public Guid Epoch { get; } = Guid.NewGuid();
    public Guid Scope { get; } = Guid.NewGuid();
    public string Namespace => "IN04.CaseFeed." + Scope.ToString("N");
    public string EvaluationScope => "IN04.CaseFeed.Nonfinancial.v1";
    public ImmutableArray<PreparedSourceRow> Rows { get; }
    public ImmutableArray<PreparedSourceRow> WarmupRows { get; }
    public ImmutableArray<FuturesEmaSourceObservation> ModeledEmaPublications { get; }
    public EsDailySnapshotAuxiliaryPublication Auxiliary { get; }
    public ImmutableArray<EsDailyStrategySnapshot> Templates { get; }
    public static DateTime Utc(long ns) => DateTime.UnixEpoch.AddTicks(ns / 100);
    static EsDailyField<string> Text(string s) => EsDailyField<string>.Present(s);
    static EsDailyField<EsDailyNumber> N(long n) => EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64, "nanoseconds", "IN04.ExplicitCaseFeed.v1", n.ToString(CultureInfo.InvariantCulture)));
    static long Long(EsDailyField<EsDailyNumber> f) => f.Value?.ExactText is { } text ? long.Parse(text, CultureInfo.InvariantCulture) : 0;
    static double Number(EsDailyField<EsDailyNumber> f) => f.Value is not { } n ? 0 : n.ExactText is { } t
        ? double.Parse(t, CultureInfo.InvariantCulture) : BitConverter.UInt64BitsToDouble(Convert.ToUInt64(n.BitsHex, 16));
    static decimal? Decimal(EsDailyField<EsDailyNumber>? f) => f?.Status == EsDailyFieldStatus.Present ? checked((decimal)Number(f)) : null;
    static EsDailyField<EsDailyH2Manifest> Clock(EsDailyField<EsDailyH2Manifest> h) => h.Value is { } value
        ? h with { Value = value with { ClockId = value.ClockId.Value switch { "Bull.ATRmax10" => Text(EsDailyNativeClockIdentity.Bull), "Bear.Fixed15" => Text(EsDailyNativeClockIdentity.Bear), _ => value.ClockId } } } : h;

    public PreparedCaseFeed(BacktestingPreparedSessionPayload payload, int maximumRows, string? originalPrefixCsvPath = null)
    {
        Payload = payload;
        Source = payload.CausalSource ?? throw new InvalidDataException("Existing genuine causal source is required.");
        if (payload.Classification != BacktestingPreparedSourceClassification.IndependentHistoricalDerivation ||
            Source.Provenance.SourceSha256.Length != 64 || Source.Trades.IsDefaultOrEmpty || Source.Cohorts.IsDefaultOrEmpty ||
            payload.StrategyTemplates.Length != 4)
            throw new InvalidDataException("A complete explicit historical preparation is required; synthetic/live substitution is forbidden.");
        var first = Source.Trades[0];
        var instrument = payload.Instruments.Single(i => i.Contract == Source.Contract);
        var cal = payload.Calendar;
        var session = EsDailyField<EsDailyInstrumentSession>.Present(new()
        {
            Contract = Text(Source.Contract), ValueDate = Text(payload.SessionDate.ToString("yyyy-MM-dd")),
            CalendarId = cal.CalendarId ?? new(), CalendarVersion = cal.CalendarVersion ?? new(), ExchangeTimezone = Text(cal.TimeZone),
            RthStartNs = N(cal.SessionOpenNs), RthEndNs = N(cal.SessionCloseNs), FlattenNs = cal.FlattenNs ?? new(),
            IsTradingSession = cal.IsTradingSession ?? new(), IsHoliday = cal.IsHoliday ?? new(), IsShortened = EsDailyField<EsDailyFlag>.Present(new(cal.IsShortSession)),
            TickSize = EsDailyField<EsDailyNumber>.Present(instrument.TickSize), Multiplier = EsDailyField<EsDailyNumber>.Present(instrument.PointValue), Currency = instrument.Currency ?? new(),
            Windows = EsDailyField<EsDailyWindowRoster>.Present(new() { Items = payload.StrategyBindings.Select(b => new EsDailyWindow { WindowId = Text(b.Strategy), StartNs = N(b.WindowStartNs), EndNs = N(b.WindowEndNs) }).ToImmutableArray() })
        });
        var templates = ImmutableArray.CreateBuilder<EsDailyStrategySnapshot>(4);
        var targets = ImmutableDictionary.CreateBuilder<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget>();
        foreach (var template in payload.StrategyTemplates)
        {
            var strategy = Enum.Parse<EsDailyStrategyCode>(template.Strategy);
            var history = Clock(template.H2);
            var extensions = ImmutableDictionary.CreateBuilder<string, EsDailyCanonicalValue>();
            if (template.PolicyDeclarations is { } p)
            {
                if (p.ProtectionConstruction is { } protection) extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey] = EsDailyProtectionConstructionRecipeCodec.Write(protection);
                if (p.MarketCalculation is { } market) extensions["ES.Daily.ResolvedMarketCalculationPolicy.v1"] = market;
                if (p.CohortPolicy is { } cohort) extensions["ES.Daily.ResolvedCohortPolicy.v1"] = cohort;
                if (p.RiskPolicy is { } risk) extensions["ES.Daily.ResolvedRiskPolicy.v1"] = risk;
                if (p.FundingRecipe is { } funding) extensions["ES.Daily.ResolvedFundingRecipe.v1"] = funding;
            }
            var frozenExtensions = extensions.ToImmutable();
            templates.Add(new()
            {
                Identity = EsDailyRuntimeCaptureOwner.FactsIdentity(new(Namespace, EvaluationScope, Scope), strategy),
                InstrumentSession = session, Configuration = template.Configuration, Catalog = template.Catalog,
                Market = template.MarketTemplate ?? new(), Extensions = frozenExtensions,
                MorningBull = EsDailyField<EsDailyMorningBullPayload>.Present(new() { Guard = template.Guard, History = history, Protection = template.Protection }),
                MorningBear = EsDailyField<EsDailyMorningBearPayload>.Present(new() { Protection = template.Protection }),
                AfternoonBullFade = EsDailyField<EsDailyAfternoonBullFadePayload>.Present(new() { History = history, Protection = template.Protection }),
                AfternoonBearExtension = EsDailyField<EsDailyAfternoonBearExtensionPayload>.Present(new() { History = history, Protection = template.Protection })
            });
            targets.Add(strategy, new() { InstrumentSession = session, Configuration = template.Configuration, Catalog = template.Catalog,
                MorningBullGuard = template.Guard, History = history, Market = template.MarketTemplate, Extensions = frozenExtensions });
        }
        Templates = templates.MoveToImmutable();
        Auxiliary = new(Namespace, EvaluationScope, Source.Contract, payload.SessionDate.ToString("yyyy-MM-dd"),
            "IN04.ExplicitHistoricalCaseFeed.PreparedConfiguration", first.AvailableNs, first.EventNs, targets.ToImmutable());
        var cohorts = Source.Cohorts.Where(c => c.Value is not null).Select(c => c.Value!).OrderBy(c => Long(c.AvailableNs)).ToArray();
        var cohortIds = cohorts.ToDictionary(c => Long(c.AvailableNs), _ => Guid.NewGuid());
        ModeledEmaPublications = cohorts.Where(c => c.Warm.Status == EsDailyFieldStatus.Present && c.Warm.Value is not null && c.Valid.Status == EsDailyFieldStatus.Present && c.Valid.Value is not null)
            .Select(c => new FuturesEmaSourceObservation(Guid.NewGuid(), 0,
            new FuturesEmaSignalReadModel { Ema20 = Decimal(c.Ema20), Ema50 = Decimal(c.Ema50), Ema200 = Decimal(c.Ema200),
                IsWarm = c.Warm.Value?.Value == true, IsProvisional = false,
                Metadata = new() { ContractId = Source.Contract, ValueDate = payload.SessionDate,
                    ObservationId = new(cohortIds[Long(c.AvailableNs)]), MarketDataAsOfUtc = Utc(Long(c.BarEndNs)),
                    CalculatedAtUtc = Utc(Long(c.PublishedNs)), SchemaVersion = 1, IsValid = c.Valid.Value?.Value == true,
                    CalculationVersion = "IN04.HistoricalModeledCompletedEmaPublication.v1", StreamEpochId = Epoch } },
            new() { ContractId = Source.Contract, ValueDate = payload.SessionDate, TimeFrame = TimeFrameType.FiveMinutes,
                IntervalEndUtc = Utc(Long(c.BarEndNs)), ObservationId = new(cohortIds[Long(c.AvailableNs)]) },
            Utc(Long(c.AvailableNs)), Utc(Long(c.PublishedNs)), Utc(Long(c.AvailableNs)),
            FuturesEmaSourceObservationKind.GeneratedCachePublication)).ToImmutableArray();
        var prefix = originalPrefixCsvPath is null ? ImmutableArray<BacktestingPreparedCompactTrade>.Empty : ReadPrefix(originalPrefixCsvPath, Source);
        var rows = ImmutableArray.CreateBuilder<PreparedSourceRow>(prefix.Length + Math.Min(Source.Trades.Length, maximumRows));
        var ci = -1;
        var quotes = new BacktestingPreparedQuoteCursor(payload.QuoteSource);
        foreach (var row in prefix.Concat(Source.Trades.Take(maximumRows)))
        {
            while (ci + 1 < cohorts.Length && Long(cohorts[ci + 1].AvailableNs) <= row.EventNs) ci++;
            var c = ci >= 0 ? cohorts[ci] : null;
            if (c is not null && Long(c.BarEndNs) != (row.EventNs - 1_000_000_000L) / 300_000_000_000L * 300_000_000_000L) c = null;
            var cursor = new FuturesItiSourceCursor("GLBX.MDP3", row.PublisherId, Source.InstrumentId, Epoch, row.OriginalSourceOrdinal,
                row.ProviderSequence ?? 0, Utc(row.EventNs), Utc(row.ReceiveNs));
            var at = Utc(row.EventNs);
            var threshold = c is null ? null : new DailyItiAtrThreshold(Source.Contract, Number(c.Atr14), Utc(Long(c.BarEndNs)), Utc(Long(c.PublishedNs)), Long(c.AtrReceipt.Value?.SourceOrdinal ?? new()));
            var emaId = c is null ? Guid.Empty : cohortIds[Long(c.AvailableNs)];
            var raw = new EsMorningFrozenObservation
            {
                SourceId = new(Convert.FromHexString(row.OriginalRowSha256).AsSpan(0, 16)), EventTimestampNanoseconds = row.EventNs, Size = row.Quantity,
                ContractVerified = true, TradeUsable = true, EmaBarEndUtc = c is null ? null : Utc(Long(c.BarEndNs)),
                EmaPublishedAtUtc = c is null ? null : Utc(Long(c.PublishedNs)), Ema20 = Decimal(c?.Ema20), Ema50 = Decimal(c?.Ema50), Ema200 = Decimal(c?.Ema200), EmaObservationId = emaId
            };
            var command = new GenerateFuturesItiSignalCommand(Source.Contract, payload.SessionDate, TimeFrameType.Daily, at, (double)row.Price, 0)
            {
                CommandId = EsDailyNativeCommandFactory.SourceIdentity(Source.Contract, payload.SessionDate, cursor),
                StrategyDelivery = FuturesItiDeliveryOrigin.CaseFeedIntake, SourceCursor = cursor, InputsFrozen = true,
                VerifiedEpochStart = prefix.Length > 0 && row.OriginalSourceOrdinal == 1, RequireDailyAtr = true, DailyAtr = threshold, MorningObservation = raw,
                EsDailyInputs = threshold is null ? null : new(raw, threshold, payload.SessionDate),
                InputUnavailableReason = threshold is null ? "Original prepared completed cohort unavailable at this source cut." : null
            };
            var evidence = c is null ? new EsDailyIndicatorEvidence() : new() { Atr14 = Number(c.Atr14), Ema20 = Number(c.Ema20), Ema50 = Number(c.Ema50), Ema200 = Number(c.Ema200), BarEndNs = Long(c.BarEndNs), PublishedNs = Long(c.PublishedNs) };
            rows.Add(new(row, command, evidence, new(c is not null, c is not null, c is not null, c is not null)) {
                MarketRow = new(row.OriginalSourceOrdinal - first.OriginalSourceOrdinal + 1, row.OriginalSourceOrdinal,
                    row.EventNs, row.ReceiveNs, row.AvailableNs, Source.InstrumentId, BacktestingPreparedReplayKind.Trade,
                    new(EsDailyNumericType.Decimal,"points",Source.Provenance.ProducerVersion,ExactText:row.Price.ToString(CultureInfo.InvariantCulture)),
                    row.Quantity, [], [], Source.Provenance, row.ProviderSequence, row.OriginalRowSha256, row.PublisherId)
                    { QuoteObservation = quotes.At(row.AvailableNs), QuoteChannelBound = payload.QuoteSource is not null } });
        }
        var all = rows.MoveToImmutable(); WarmupRows = all.Take(prefix.Length).ToImmutableArray(); Rows = all.Skip(prefix.Length).ToImmutableArray();
    }

    static ImmutableArray<BacktestingPreparedCompactTrade> ReadPrefix(string path, BacktestingPreparedCausalSource source)
    {
        using (var file = File.OpenRead(path))
            if (!Convert.ToHexStringLower(SHA256.HashData(file)).Equals(source.Provenance.SourceSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Original prefix archive differs from the pinned genuine source.");
        var count = source.Trades[0].OriginalSourceOrdinal - 1;
        if (count is < 1 or > 262144) throw new InvalidDataException("Explicit prefix exceeds the finite warmup bound.");
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != "event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action") throw new InvalidDataException("Original raw CSV schema mismatch.");
        var rows = ImmutableArray.CreateBuilder<BacktestingPreparedCompactTrade>((int)count); long previousAvailable = 0;
        for (long ordinal = 1; ordinal <= count; ordinal++)
        {
            var line = reader.ReadLine() ?? throw new InvalidDataException("Original prefix ended early."); var f = line.Split(',');
            var ns = long.Parse(f[0], CultureInfo.InvariantCulture); var receive = long.Parse(f[1], CultureInfo.InvariantCulture);
            if (long.Parse(f[5], CultureInfo.InvariantCulture) != source.InstrumentId || ns >= source.Trades[0].EventNs)
                throw new InvalidDataException("Original prefix contract/time conflicts with the prepared window.");
            var available = Math.Max(previousAvailable, checked(Math.Max(ns, receive) + 1_000_000)); previousAvailable = available;
            rows.Add(new(ordinal, ns, receive, available, decimal.Parse(f[3], CultureInfo.InvariantCulture),
                long.Parse(f[4], CultureInfo.InvariantCulture), long.Parse(f[2], CultureInfo.InvariantCulture),
                ushort.Parse(f[6], CultureInfo.InvariantCulture), Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)))));
        }
        if (previousAvailable > source.Trades[0].AvailableNs) throw new InvalidDataException("Original prefix availability exceeds the selected window.");
        return rows.MoveToImmutable();
    }

    public EsDailyTypedWorkflowSession CreateResident(CaseFeedClock clock, EsDailyRuntimeImplementationCompatibility? compatibility = null)
    {
        var context = new EsDailyRuntimePreparedContext(Templates);
        return new(context, new EsDailyRuntimePreparedPolicies(context, compatibility), () => clock.Nanoseconds, "CaseFeed.HistoricalModeledAvailability.Utc");
    }
}
