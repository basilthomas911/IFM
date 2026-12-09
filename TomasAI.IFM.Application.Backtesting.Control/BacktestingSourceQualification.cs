using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Provider-free metadata admission before actor acceptance or reset.
/// It preserves timestamp offsets, verifies bounded referenced manifests and
/// the executable artifact, and never starts native code or business services.
/// Full archive decoding and actual feed/seed readiness remain worker gates.</summary>
internal static class BacktestingSourceQualification
{
    const string RangeKind = "ES.Daily.SessionRange.v1";
    sealed record Range(int Version, string Kind, ReplayLocalFile[] Sessions);
    static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };

    internal static async Task ValidateAsync(byte[] bytes, BacktestingInputChoice choice,
        DateOnly start, DateOnly end, CancellationToken token)
    {
        using var document = JsonDocument.Parse(bytes);
        var sessions = new List<ReplayEsDataset>();
        if (document.RootElement.TryGetProperty("Kind", out _))
        {
            var range = document.RootElement.Deserialize<Range>(Json) ?? throw Invalid();
            if (range.Version != 1 || range.Kind != RangeKind || range.Sessions is not { Length: >= 2 and <= 2048 }
                || range.Sessions.Any(file => !FileMetadata(file) || file.Bytes > 65536)
                || range.Sessions.Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != range.Sessions.Length)
                throw Invalid();
            foreach (var source in range.Sessions)
            {
                await using var file = await VerifiedReplayArchive.OpenAsync(source.Path, source.Bytes, source.Sha256, token).ConfigureAwait(false);
                sessions.Add(await JsonSerializer.DeserializeAsync<ReplayEsDataset>(file.Input, Json, token).ConfigureAwait(false) ?? throw Invalid());
            }
        }
        else sessions.Add(document.RootElement.Deserialize<ReplayEsDataset>(Json) ?? throw Invalid());

        if (start == default || end < start || end.DayNumber - start.DayNumber > 3660
            || sessions[0].ValueDate != choice.FirstDate || sessions[^1].ValueDate != choice.LastDate
            || start != sessions[0].ValueDate || end != sessions[^1].ValueDate)
            throw Invalid();
        var calendar = new CmeFuturesMarketSessionCalendar();
        var expected = Enumerable.Range(0, end.DayNumber - start.DayNumber + 1)
            .Select(start.AddDays).Where(calendar.IsTradingDate);
        if (!expected.SequenceEqual(sessions.Select(source => source.ValueDate))) throw Invalid();
        var verifiedEngines = new HashSet<ReplayLocalFile>();
        DateTimeOffset? previousEnd = null;
        foreach (var source in sessions)
        {
            token.ThrowIfCancellationRequested();
            ValidateMetadata(source);
            var session = calendar.GetSession(source.ValueDate);
            if (source.BusinessStartUtc < session.StartUtc || source.BusinessExclusiveEndUtc > session.EndUtc
                || previousEnd > source.InitialHistoryStartUtc) throw Invalid();
            previousEnd = source.BusinessExclusiveEndUtc;
            if (verifiedEngines.Add(source.ReplayExecutable!))
            {
                await using var executable = await VerifiedReplayArchive.OpenAsync(source.ReplayExecutable!.Path,
                    source.ReplayExecutable.Bytes, source.ReplayExecutable.Sha256, token).ConfigureAwait(false);
            }
        }
    }

    static void ValidateMetadata(ReplayEsDataset source)
    {
        if (source.Version != 1 || source.ValueDate == default || source.Contract is not { Length: 10 }
            || !source.Contract.StartsWith("ES", StringComparison.Ordinal)
            || !DateOnly.TryParseExact(source.Contract.AsSpan(2), "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _)
            || string.IsNullOrWhiteSpace(source.ProviderSymbol) || source.Instrument == 0 || source.Publisher == 0
            || !FileMetadata(source.ReplayExecutable) || source.ReplayExecutable!.Bytes > 256 * 1024 * 1024
            || !FileMetadata(source.OriginalDefinitions) || !FileMetadata(source.OriginalWarmup)
            || source.Definitions is not { Dataset: "GLBX.MDP3" } definitions
            || !Prepared(definitions.PreparedPath, definitions.PreparedLength, definitions.PreparedSha256)
            || definitions.SourceSha256 != source.OriginalDefinitions.Sha256
            || source.Warmup is null || source.Warmup.SourceSha256 != source.OriginalWarmup.Sha256
            || !Warmup(source.Warmup, source) || source.AdditionalWarmup is { Count: > 7 }
            || source.AdditionalEconomicCalendars is { Count: > 32 }
            || !FileMetadata(source.EconomicCalendar)
            || (source.AdditionalEconomicCalendars ?? []).Any(file => !FileMetadata(file))
            || source.InitialHistoryStartUtc.Offset != TimeSpan.Zero || source.BusinessStartUtc.Offset != TimeSpan.Zero
            || source.BusinessExclusiveEndUtc.Offset != TimeSpan.Zero
            || source.InitialHistoryStartUtc >= source.BusinessStartUtc || source.BusinessStartUtc >= source.BusinessExclusiveEndUtc
            || source.InitializationPublicationStartUtc is { } initialization && (initialization.Offset != TimeSpan.Zero
                || initialization < source.InitialHistoryStartUtc || initialization >= source.BusinessStartUtc
                || source.BusinessStartUtc - initialization > TimeSpan.FromSeconds(2))
            || source.MarketArchives is not { Count: >= 1 and <= 4 }) throw Invalid();
        foreach (var dependency in source.AdditionalWarmup ?? [])
            if (dependency is null || !FileMetadata(dependency.Original) || !Warmup(dependency.Prepared, source)
                || dependency.Prepared.SourceSha256 != dependency.Original.Sha256) throw Invalid();
        var archives = source.MarketArchives;
        if (archives.Any(archive => archive is null || !Prepared(archive.Path, archive.Bytes, archive.Sha256)
                || string.IsNullOrWhiteSpace(archive.SourceId) || archive.NativeSource == 0
                || archive.CoverageStartUtc.Offset != TimeSpan.Zero || archive.CoverageExclusiveEndUtc.Offset != TimeSpan.Zero
                || archive.CoverageStartUtc >= archive.CoverageExclusiveEndUtc)
            || archives.Select(archive => archive.SourceId).Distinct(StringComparer.Ordinal).Count() != archives.Count
            || archives.Select(archive => archive.NativeSource).Distinct().Count() != archives.Count
            || archives.Zip(archives.Skip(1)).Any(pair => pair.First.CoverageExclusiveEndUtc != pair.Second.CoverageStartUtc)
            || archives[0].CoverageStartUtc > source.InitialHistoryStartUtc
            || archives[^1].CoverageExclusiveEndUtc < source.BusinessExclusiveEndUtc) throw Invalid();
    }
    static bool Warmup(ReplayWarmupBarSource? warmup, ReplayEsDataset source) => warmup is not null
        && warmup.Dataset == "GLBX.MDP3" && warmup.Contract == source.Contract && warmup.ProviderSymbol == source.ProviderSymbol
        && warmup.Instrument == source.Instrument && warmup.Publisher == source.Publisher
        && Hash(warmup.SourceSha256) && Prepared(warmup.PreparedPath, warmup.PreparedLength, warmup.PreparedSha256)
        && warmup.CoverageStartUtc.Offset == TimeSpan.Zero && warmup.CoverageExclusiveEndUtc.Offset == TimeSpan.Zero
        && warmup.CoverageStartUtc < warmup.CoverageExclusiveEndUtc && warmup.OriginalBarSeconds is 1 or 60;
    static bool FileMetadata(ReplayLocalFile? file) => file is not null && Prepared(file.Path, file.Bytes, file.Sha256);
    static bool Prepared(string? path, long bytes, string? hash) => path is not null && Path.IsPathFullyQualified(path) && bytes > 0 && Hash(hash);
    static bool Hash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    static InvalidDataException Invalid() => new("BACKTEST.INPUT.SOURCE_METADATA_NOT_QUALIFIED");
}
