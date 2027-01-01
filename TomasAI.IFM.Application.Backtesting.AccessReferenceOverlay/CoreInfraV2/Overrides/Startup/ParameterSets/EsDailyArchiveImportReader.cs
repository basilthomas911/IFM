using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Opt-in emulator archive bootstrap. File authority is consumed and verified only during this explicit command;
/// committed completion/provenance events, rather than files, remain runtime business authority.</summary>
public sealed class EsDailyArchiveImportReader(IConfiguration configuration, IHostEnvironment environment,
    ITradeBroker broker, IMarketSessionCalendar calendar, TimeProvider clock,
    TomasAI.IFM.Application.Api.Server.Core.Startup.Application.ApplicationAnalyticsScope? replayScope = null,
    EsDailyPreparedHistoryFixture? preparedHistory = null) : IEsDailyArchiveImportReader
{
    public async Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command, CancellationToken token)
    {
        var replay = environment.IsEnvironment("Backtesting") && replayScope is not null;
        if (replay)
        {
            replayScope!.RequireClock(clock);
            if (clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: not null })
                throw new UnauthorizedAccessException("ES_DAILY.ARCHIVE_REPLAY_FRAME_REQUIRED");
        }
        if ((!environment.IsDevelopment() && !replay) || broker.Environment != BrokerEnvironment.Emulator
            || !configuration.GetValue("EsDailyArchiveBootstrap:Enabled", false))
            throw new InvalidOperationException($"ES_DAILY.ARCHIVE_IMPORT_NOT_AUTHORIZED: environment={environment.EnvironmentName}; broker={broker.Environment}; enabled={configuration.GetValue("EsDailyArchiveBootstrap:Enabled", false)}");
        var path = configuration["EsDailyArchiveBootstrap:ManifestPath"];
        var expected = configuration["EsDailyArchiveBootstrap:ManifestSha256"];
        if (string.IsNullOrWhiteSpace(path) || expected?.Length != 64 || command.ManifestSha256 != expected)
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_MANIFEST_NOT_PINNED");
        using var manifestFile = Open(path, expected);
        using var manifest = JsonDocument.Parse(manifestFile);
        if (replay && (manifest.RootElement.GetProperty("Version").GetString() != "ES.Daily.LocalArchiveManifest.v1"
            || !manifest.RootElement.GetProperty("HistoricalOnly").GetBoolean() || manifest.RootElement.GetProperty("NetworkAccess").GetBoolean()))
            throw new InvalidDataException("ES_DAILY.ARCHIVE_REPLAY_REQUIRES_OFFLINE_HISTORY");
        var entry = manifest.RootElement.GetProperty("Entries").EnumerateArray().Single(row => row.GetProperty("Key").GetString() == command.EntryKey);
        string Text(string key) => entry.GetProperty(key).GetString()!;
        var date = DateOnly.ParseExact(Text("Date"), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var now = clock.GetUtcNow();
        if (command.EntityId.Date != date || command.EntityId.Contract != Text("Contract")
            || command.EntityId.SourceLineage != "RawWithInitialBarCalibration.v1" || !calendar.IsTradingDate(date)
            || date >= calendar.GetValueDate(now)
            || !System.Text.RegularExpressions.Regex.IsMatch(command.EntityId.Contract, "^ES[0-9]{8}$"))
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_SCOPE_OR_FUTURE_DATA_INVALID");
        var bounds = calendar.GetSession(date);
        // At Globex evening startup the completed prior session can share the
        // clock's UTC date. Operational date alone still cannot prove its close.
        if (bounds.EndUtc > now)
            throw new InvalidOperationException("ES_DAILY.ARCHIVE_SCOPE_OR_FUTURE_DATA_INVALID");
        if(preparedHistory is not null)
        {
            if(!replay)throw new UnauthorizedAccessException("ES_DAILY.PREPARED_HISTORY_REQUIRES_REPLAY");
            return preparedHistory.Read(command,entry,calendar);
        }
        return await CalculateEntryAsync(entry,command.EntityId,command.ManifestSha256,calendar,token).ConfigureAwait(false);
    }

    /// <summary>File-only original calculation, also used by explicit preparation. No event or trading state is created.</summary>
    public static async Task<EsDailyArchiveImportResult> CalculateEntryAsync(JsonElement entry,EsDailySessionEntityId id,
        string manifestSha256,IMarketSessionCalendar calendar,CancellationToken token)
    {
        string Text(string key)=>entry.GetProperty(key).GetString()!;
        var date=DateOnly.ParseExact(Text("Date"),"yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(id.Date!=date || id.Contract!=Text("Contract") || id.SourceLineage!="RawWithInitialBarCalibration.v1" || !calendar.IsTradingDate(date))
            throw new InvalidDataException("ES_DAILY.ARCHIVE_CALCULATION_SCOPE_INVALID");
        var bounds=calendar.GetSession(date);
        using var raw = Open(Text("TradesPath"), Text("TradesSha256"));
        using var seed = Open(Text("WarmupPath"), Text("WarmupSha256"));
        var warmup = Bars(seed).ToArray();
        if (warmup.Length < 200 || warmup[^1].EndNs > EsDailyArchiveReplay.Ns(bounds.StartUtc.UtcDateTime))
            throw new InvalidDataException("ES_DAILY.ARCHIVE_WARMUP_FUTURE_OR_INSUFFICIENT");
        var open = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9, 30)), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var flattenMinute = entry.GetProperty("FlattenMinute").GetInt32();
        if (flattenMinute is not (765 or 955)) throw new InvalidDataException("ES_DAILY.ARCHIVE_CALENDAR_INVALID");
        var flatten = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(flattenMinute / 60, flattenMinute % 60)),
            TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var firstNs = EsDailyArchiveReplay.Ns(bounds.StartUtc.UtcDateTime);
        var endNs = EsDailyArchiveReplay.Ns(bounds.EndUtc.UtcDateTime);
        var summary = await Task.Run(() => EsDailyArchiveReplay.Calculate(id, open, flatten, warmup,
            Trades(raw, firstNs, endNs, entry.GetProperty("InstrumentId").GetInt64()), entry.GetProperty("Eligible").GetBoolean(), Text("EligibilityReason"), token), token).ConfigureAwait(false);
        if (summary.SourceOrdinal != entry.GetProperty("OriginalRows").GetInt64())
            throw new InvalidDataException("ES_DAILY.ARCHIVE_ORIGINAL_ROW_COUNT_MISMATCH");
        return new(summary, new(manifestSha256, Text("Key"), Text("TradesSha256"), Text("WarmupSha256"),
            summary.SourceOrdinal, warmup.Length, EsDailyArchiveReplay.Version, true)
        {
            OriginalArchiveSha256s = entry.GetProperty("OriginalArchiveSha256s").EnumerateArray().Select(row => row.GetString()!).ToArray(),
            OriginalProofSha256 = Text("OriginalProofSha256"), SourceFormat = Text("SourceFormat")
        }, open, flatten);
    }

    internal static FileStream Open(string path, string expected)
    {
        if (!Path.IsPathFullyQualified(path) || expected.Length != 64) throw new InvalidDataException("ES_DAILY.ARCHIVE_PATH_OR_HASH_INVALID");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        try
        {
            if (!Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ES_DAILY.ARCHIVE_HASH_MISMATCH");
            stream.Position = 0; return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    public static IEnumerable<EsDailyArchiveTrade> Trades(Stream stream, long firstNs, long endNs, long instrument)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        var header = reader.ReadLine()?.Split(',') ?? throw new InvalidDataException("Missing trade header.");
        int Field(string name) => Array.IndexOf(header, name) is var i && i >= 0 ? i : throw new InvalidDataException("Missing original trade column: " + name);
        var ti = Field("event_ns"); var pi = Field("price"); var si = Field("size"); var ii = Field("instrument"); var ai = Field("action");
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var fields = line.Split(',');
            var ns = long.Parse(fields[ti], CultureInfo.InvariantCulture);
            if (ns < firstNs || ns >= endNs || long.Parse(fields[ii], CultureInfo.InvariantCulture) != instrument || fields[ai] is not ("84" or "T"))
                throw new InvalidDataException("ES_DAILY.ARCHIVE_TRADE_SCOPE_INVALID");
            yield return new(ns, decimal.Parse(fields[pi], CultureInfo.InvariantCulture), long.Parse(fields[si], CultureInfo.InvariantCulture));
        }
    }
    public static IEnumerable<EsDailyArchiveBar> Bars(Stream stream)
    {
        using var reader = new StreamReader(stream, leaveOpen: true); _ = reader.ReadLine(); string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var f = line.Split(',');
            long Ns(int i) => EsDailyArchiveReplay.Ns(DateTimeOffset.Parse(f[i], CultureInfo.InvariantCulture).UtcDateTime);
            decimal Price(int i) => decimal.Parse(f[i], CultureInfo.InvariantCulture);
            yield return new(Ns(0), Ns(1), Price(2), Price(3), Price(4), Price(5), Ns(7));
        }
    }
}
