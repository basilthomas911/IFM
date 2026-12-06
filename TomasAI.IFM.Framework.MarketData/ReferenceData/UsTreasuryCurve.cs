using System.Collections.Immutable;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using TomasAI.IFM.Shared.MarketData.Contracts;

namespace TomasAI.IFM.Framework.MarketData.ReferenceData;

/// <summary>Official daily Treasury par/CMT observations. Missing values are never synthesized.</summary>
/// <param name="client">The client.</param>
/// <param name="timeProvider">The clock used for timestamps and elapsed-time measurements.</param>
public sealed class UsTreasuryCurve(HttpClient client, TimeProvider? timeProvider = null)
    : ITreasuryCurve, ITreasuryCurveIdentity, IDisposable
{
    public const string Source = "USTreasury";
    public const string Series = "daily_treasury_yield_curve";
    public const string Endpoint = "https://home.treasury.gov/resource-center/data-chart-center/interest-rates/pages/xml";
    public const string PublishedEndpoint = "https://home.treasury.gov/sites/default/files/interest-rates/yield.xml";
    public const string ConventionEvidence = "https://home.treasury.gov/policy-issues/financing-the-government/interest-rate-statistics/interest-rates-frequently-asked-questions";
    public static TreasuryRateConversionPolicy ConversionPolicy { get; } = new(Source, Series,
        TreasuryRateConvention.UsTreasuryCmtNominalSemiannual, "USTreasury-ParCmt-Semiannual/v1", ConventionEvidence);
    static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    static readonly XNamespace Data = "http://schemas.microsoft.com/ado/2007/08/dataservices";
    static readonly XNamespace Meta = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata";
    static readonly (string Name, TreasuryTenor Tenor)[] Columns =
    [
        ("BC_1MONTH", TreasuryTenor.OneMonth), ("BC_2MONTH", TreasuryTenor.TwoMonth),
        ("BC_3MONTH", TreasuryTenor.ThreeMonth), ("BC_6MONTH", TreasuryTenor.SixMonth),
        ("BC_1YEAR", TreasuryTenor.OneYear), ("BC_2YEAR", TreasuryTenor.TwoYear),
        ("BC_3YEAR", TreasuryTenor.ThreeYear), ("BC_5YEAR", TreasuryTenor.FiveYear),
        ("BC_7YEAR", TreasuryTenor.SevenYear), ("BC_10YEAR", TreasuryTenor.TenYear),
        ("BC_20YEAR", TreasuryTenor.TwentyYear), ("BC_30YEAR", TreasuryTenor.ThirtyYear)
    ];
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<DateOnly, (DateTimeOffset Expires, ImmutableArray<TreasuryCurveSnapshot> Rows)> months = new();
    (DateTimeOffset Expires, ImmutableArray<TreasuryCurveSnapshot> Rows)? published;
    public string DownloadLogProvider => Source;

    /// <inheritdoc/>
    public TreasuryContinuousRateResult GetContinuouslyCompoundedAnnualRate(
        TreasuryCurveSnapshot snapshot, TreasuryTenor tenor, TreasuryRateConversionPolicy policy)
        
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return policy == ConversionPolicy && string.Equals(snapshot.Source,Source,StringComparison.Ordinal)
            ? TreasuryRateConversion.Convert(snapshot, tenor, policy)
            : TreasuryContinuousRateResult.Failed("TreasuryConventionUnverified");
    }

    /// <inheritdoc/>
    public async Task<TreasuryCurveSnapshot?> GetLatestAsync(DateOnly asOfDate, CancellationToken cancellationToken = default)
    {
        using var operationTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30), clock);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, operationTimeout.Token);
        cancellationToken = operation.Token;
        var from = DateOnly.FromDayNumber(Math.Max(new DateOnly(1990, 1, 1).DayNumber, asOfDate.DayNumber - 13));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (published is { } cached && cached.Expires > clock.GetUtcNow()
                && cached.Rows.LastOrDefault(row => row.ValueDate >= from && row.ValueDate <= asOfDate) is { } known)
                return months.Values.Where(month => month.Expires > clock.GetUtcNow()).SelectMany(month => month.Rows)
                    .Where(row => row.ValueDate >= known.ValueDate && row.ValueDate <= asOfDate).Append(known)
                    .MaxBy(row => row.ValueDate);
        }
        finally { gate.Release(); }
        TreasuryCurveSnapshot? monthly = null;
        try
        {
            var rows = await GetRangeAsync(from, asOfDate, cancellationToken).ConfigureAwait(false);
            monthly = rows.Count > 0 ? rows[^1] : null;
        }
        catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
        { /* Latest-only fallback may cross a month boundary; range coverage remains exact. */ }
        if (monthly?.ValueDate == asOfDate) return monthly;
        // A successful monthly endpoint can lag the official published report.
        // Compare original observations; pricing still owns deadline qualification.
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try { await ReadPublishedLockedAsync(cancellationToken).ConfigureAwait(false); }
            catch (HttpRequestException) when (monthly is not null) { return monthly; }
            var latest = published!.Value.Rows.LastOrDefault(row => row.ValueDate >= from && row.ValueDate <= asOfDate);
            return latest is not null && (monthly is null || latest.ValueDate > monthly.ValueDate) ? latest : monthly;
        }
        finally { gate.Release(); }
    }

    async Task ReadPublishedLockedAsync(CancellationToken token)
    {
        if (published is not { } cached || cached.Expires <= clock.GetUtcNow())
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(PublishedEndpoint));
            request.Headers.UserAgent.ParseAdd("TomasAI.IFM/1.0");
            request.Headers.Accept.ParseAdd("application/xml");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1_048_576, token).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
            var doc = await XDocument.LoadAsync(reader, LoadOptions.None, token).ConfigureAwait(false);
            var retrieved = clock.GetUtcNow();
            published = (retrieved.AddMinutes(1), ParsePublished(doc, retrieved));
        }
    }


    /// <inheritdoc/>
    public async Task<IReadOnlyList<TreasuryCurveSnapshot>> GetRangeAsync(DateOnly fromInclusive, DateOnly toInclusive,
        CancellationToken cancellationToken = default)
    {
        if (fromInclusive.Year < 1990 || toInclusive < fromInclusive || toInclusive.DayNumber - fromInclusive.DayNumber >= 366)
            throw new ArgumentOutOfRangeException(nameof(fromInclusive), "Treasury requests require 1–366 days from 1990 onward.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var result = ImmutableArray.CreateBuilder<TreasuryCurveSnapshot>();
            var lastMonth = new DateOnly(toInclusive.Year, toInclusive.Month, 1);
            for (var month = new DateOnly(fromInclusive.Year, fromInclusive.Month, 1); month <= lastMonth; month = month.AddMonths(1))
            {
                linked.Token.ThrowIfCancellationRequested();
                if (!months.TryGetValue(month, out var entry) || entry.Expires <= clock.GetUtcNow())
                {
                    var uri = $"{Endpoint}?data={Series}&field_tdr_date_value_month={month.ToString("yyyyMM", CultureInfo.InvariantCulture)}";
                    using var response = await client.GetAsync(new Uri(uri), HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
                    if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        await ReadPublishedLockedAsync(linked.Token).ConfigureAwait(false);
                        var rows = published!.Value.Rows;
                        if (!rows.Any(row => row.ValueDate.Year == month.Year && row.ValueDate.Month == month.Month))
                            response.EnsureSuccessStatusCode(); // Never invent historical month coverage.
                        entry = published!.Value;
                    }
                    else
                    {
                        response.EnsureSuccessStatusCode();
                        await response.Content.LoadIntoBufferAsync(1_048_576, linked.Token).ConfigureAwait(false);
                        var stream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
                        await using var streamDisposal = stream.ConfigureAwait(false);
                        using var reader = XmlReader.Create(stream, new XmlReaderSettings
                        {
                            Async = true,
                            DtdProcessing = DtdProcessing.Prohibit,
                            XmlResolver = null,
                            MaxCharactersInDocument = 1_048_576
                        });
                        var document = await XDocument.LoadAsync(reader, LoadOptions.None, linked.Token).ConfigureAwait(false);
                        var retrieved = clock.GetUtcNow();
                        entry = (retrieved.AddMinutes(1), Parse(document, month, retrieved));
                    }
                    // Keep the cache bounded, including on-demand historical imports. Never retimestamp cache hits.
                    if (!months.ContainsKey(month) && months.Count >= 2)
                        months.Remove(months.MinBy(x => x.Value.Expires).Key);
                    months[month] = entry;
                }
                var current = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                if (month.Year == current.Year && month.Month == current.Month
                    && (entry.Rows.Length == 0 || entry.Rows[^1].ValueDate < toInclusive))
                {
                    try
                    {
                        await ReadPublishedLockedAsync(linked.Token).ConfigureAwait(false);
                        var supplement = published!.Value;
                        entry = (entry.Expires < supplement.Expires ? entry.Expires : supplement.Expires,
                            entry.Rows.Concat(supplement.Rows.Where(row => row.ValueDate.Year == month.Year && row.ValueDate.Month == month.Month))
                                .DistinctBy(row => row.ValueDate).OrderBy(row => row.ValueDate).ToImmutableArray());
                        months[month] = entry;
                    }
                    catch (HttpRequestException) when (entry.Rows.Length > 0)
                    { /* Keep real monthly observations; pricing still rejects stale value dates. */ }
                }
                result.AddRange(entry.Rows.Where(x => x.ValueDate >= fromInclusive && x.ValueDate <= toInclusive));
                if (month == lastMonth) break;
            }
            return result.ToImmutable();
        }
        finally { gate.Release(); }
    }

    static ImmutableArray<TreasuryCurveSnapshot> Parse(XDocument document, DateOnly month, DateTimeOffset retrieved)
    {
        if (document.Root?.Name != Atom + "feed") throw new InvalidDataException("Expected Treasury Atom feed.");
        if (document.Root.Elements(Atom + "link").Any(x => string.Equals((string?)x.Attribute("rel"),"next",StringComparison.Ordinal)))
            throw new InvalidDataException("Unexpected truncated monthly Treasury feed.");
        var rows = new SortedDictionary<DateOnly, TreasuryCurveSnapshot>();
        var entries = document.Root.Elements(Atom + "entry").ToArray();
        if (entries.Length > 31) throw new InvalidDataException("Monthly Treasury response exceeds its date bound.");
        foreach (var entry in entries)
        {
            var properties = entry.Element(Atom + "content")?.Element(Meta + "properties")
                ?? throw new InvalidDataException("Treasury entry has no properties.");
            if (properties.Elements().GroupBy(x => x.Name).Any(x => x.Count() != 1))
                throw new InvalidDataException("Duplicate Treasury field.");
            if (!DateTime.TryParseExact((string?)properties.Element(Data + "NEW_DATE"),
                    "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || parsed.TimeOfDay != TimeSpan.Zero || parsed.Year != month.Year || parsed.Month != month.Month)
                throw new InvalidDataException("Treasury value date is missing or outside the requested month.");
            var points = ImmutableArray.CreateBuilder<TreasuryRatePoint>();
            foreach (var (name, tenor) in Columns)
            {
                var field = properties.Element(Data + name);
                if (field is null || string.Equals((string?)field.Attribute(Meta + "null"),"true",StringComparison.Ordinal) || string.IsNullOrWhiteSpace(field.Value)) continue;
                if (!decimal.TryParse(field.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var rate) || rate <= -200m || rate > 1000m)
                    throw new InvalidDataException($"Invalid Treasury rate: {name}.");
                points.Add(new(tenor, rate));
            }
            var date = DateOnly.FromDateTime(parsed);
            var snapshot = new TreasuryCurveSnapshot(date, points.ToImmutable(), retrieved, Source);
            if (rows.TryGetValue(date, out var prior) && !prior.Rates.SequenceEqual(snapshot.Rates))
                throw new InvalidDataException("Conflicting Treasury observations for the same value date.");
            rows[date] = snapshot;
        }
        return rows.Values.ToImmutableArray();
    }

    static ImmutableArray<TreasuryCurveSnapshot> ParsePublished(XDocument doc, DateTimeOffset retrieved)
    {
        if (doc.Root?.Name != "QR_BC_CM") throw new InvalidDataException("Expected published Treasury par curve report.");
        var entries = doc.Root.Elements("LIST_G_WEEK_OF_MONTH").Elements("G_WEEK_OF_MONTH")
            .Elements("LIST_G_NEW_DATE").Elements("G_NEW_DATE").ToArray();
        if (entries.Length is < 1 or > 31) throw new InvalidDataException("Published Treasury report date bound exceeded.");
        DateOnly? month = null;
        var dates = new HashSet<DateOnly>();
        var normalized = new XElement(Atom + "feed");
        foreach (var entry in entries)
        {
            var fields = entry.Elements("NEW_DATE").ToArray();
            var text = fields.Length == 1 ? fields[0].Value : string.Empty;
            var closed = text.EndsWith(" MARKET CLOSED", StringComparison.Ordinal);
            if (closed) text = text[..^14];
            if (fields.Length != 1 || !DateOnly.TryParseExact(text, "MM-dd-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !dates.Add(date)) throw new InvalidDataException("Invalid or duplicate published Treasury date.");
            month ??= new(date.Year, date.Month, 1);
            if (month.Value.Year != date.Year || month.Value.Month != date.Month) throw new InvalidDataException("Published Treasury report spans multiple months.");
            var categories = entry.Elements("LIST_G_BC_CAT").Elements("G_BC_CAT").ToArray();
            if (categories.Length != 1 || categories[0].Elements().GroupBy(x => x.Name).Any(g => g.Count() != 1))
                throw new InvalidDataException("Invalid or duplicate published Treasury rate fields.");
            if (closed)
            {
                if (string.IsNullOrWhiteSpace((string?)categories[0].Element("BOND_MKT_UNAVAIL"))
                    || Columns.Any(column => categories[0].Element(column.Name) is { } field && !string.IsNullOrWhiteSpace(field.Value)
                        && (string?)field.Attribute(Meta + "null") != "true"))
                    throw new InvalidDataException("Inconsistent closed Treasury publication.");
                continue;
            }
            var properties = new XElement(Meta + "properties", new XElement(Data + "NEW_DATE", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00"));
            foreach (var (name, _) in Columns)
                if (categories[0].Element(name) is { } rate)
                    properties.Add(new XElement(Data + name, rate.Attributes().Where(a => a.Name == Meta + "null"), rate.Value));
            normalized.Add(new XElement(Atom + "entry", new XElement(Atom + "content", properties)));
        }
        if (!normalized.HasElements) throw new InvalidDataException("Published Treasury report has no observations.");
        return Parse(new XDocument(normalized), month!.Value, retrieved);
    }

    /// <summary>Releases the resources owned by this instance.</summary>
    public void Dispose() => gate.Dispose();
}
