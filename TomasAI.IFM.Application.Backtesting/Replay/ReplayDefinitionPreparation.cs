using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Frozen preparation receipt emitted only after successful offline SDK
/// conversion. Both original DBN and derived JSON retain independent hashes.</summary>
public sealed record ReplayDefinitionSource(string Dataset, string SourceSha256,
    string PreparedPath, long PreparedLength, string PreparedSha256);

/// <summary>As-of definitions only. Source rows are not indicator readiness or
/// historical strategy preparation receipts.</summary>
public sealed class ReplayPreparedDefinitions
{
    public DateTimeOffset AsOfUtc { get; }
    public string SourceSha256 { get; }
    public string PreparedSha256 { get; }
    public int SourceDefinitions { get; }
    public int FutureDefinitions { get; }
    public IReadOnlyList<ExactInstrumentDefinition> Definitions { get; }
    internal ReplayPreparedDefinitions(DateTimeOffset asOfUtc, string sourceSha256, string preparedSha256,
        int sourceDefinitions, int futureDefinitions, IReadOnlyList<ExactInstrumentDefinition> definitions)
        => (AsOfUtc, SourceSha256, PreparedSha256, SourceDefinitions, FutureDefinitions, Definitions)
            = (asOfUtc, sourceSha256, preparedSha256, sourceDefinitions, futureDefinitions, definitions);
}

/// <summary>File-only definition preparation. It uses the existing native parser
/// and catalog mapping without configuring historical HTTP or a live provider.</summary>
public static class ReplayDefinitionPreparation
{
    const int MaximumRows = 4096;
    const long MaximumPreparedBytes = 64 * 1024 * 1024;

    public static async Task<ReplayPreparedDefinitions> ReadAsync(NativeMarketDataRuntime parser,
        ReplayDefinitionSource source, DateTimeOffset asOfUtc, CancellationToken physicalCancellation)
        => await ReadWithProjectionAsync(parser.ProjectDefinition, source, asOfUtc, physicalCancellation).ConfigureAwait(false);

    public static async Task<ReplayPreparedDefinitions> ReadWithProjectionAsync(Func<string, string, ExactInstrumentDefinition> project,
        ReplayDefinitionSource source, DateTimeOffset asOfUtc, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(project); ArgumentNullException.ThrowIfNull(source);
        if (source.Dataset is not ("GLBX.MDP3" or "XCBF.PITCH") || !Hash(source.SourceSha256)
            || source.PreparedLength is < 8 or > MaximumPreparedBytes || asOfUtc.Offset != TimeSpan.Zero
            || asOfUtc <= DateTimeOffset.UnixEpoch)
            throw new ArgumentException("A frozen supported source and explicit positive UTC as-of time are required.");
        var asOfNs = checked((ulong)(asOfUtc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        await using var file = await VerifiedReplayArchive.OpenAsync(source.PreparedPath, source.PreparedLength,
            source.PreparedSha256, physicalCancellation).ConfigureAwait(false);
        var selected = new Dictionary<(ushort Publisher, uint Instrument), ExactInstrumentDefinition>();
        ulong availability = 0;
        int count = 0, future = 0;
        await foreach (var row in ReplayPreparedJson.ReadAsync(file.Input, source.Dataset, source.SourceSha256,
            MaximumRows, physicalCancellation).ConfigureAwait(false))
        {
            count++;
            var definition = project(source.Dataset, row.Json);
            if (definition.EventNanoseconds == 0 || definition.ReceivedNanoseconds == 0
                || definition.EventNanoseconds > long.MaxValue || definition.ReceivedNanoseconds > long.MaxValue)
                throw new InvalidDataException("REPLAY.DEFINITION_TIMESTAMP_INVALID");
            availability = Math.Max(availability, Math.Max(definition.EventNanoseconds, definition.ReceivedNanoseconds));
            if (availability > asOfNs) { future++; continue; }
            var key = (definition.PublisherId, definition.InstrumentId);
            // A deletion must remove its earlier row; never resurrect old metadata.
            if (definition.Deleted) selected.Remove(key); else selected[key] = definition;
        }
        return new(asOfUtc, source.SourceSha256, source.PreparedSha256, count, future,
            Array.AsReadOnly(selected.OrderBy(p => p.Key.Publisher).ThenBy(p => p.Key.Instrument).Select(p => p.Value).ToArray()));
    }

    /// <summary>Hydrates a dedicated native runtime atomically. Missing requested
    /// registrations fail in the ordinary catalog constructor, without acquisition.</summary>
    public static async Task<NativeContractCatalog> CreateCatalogAsync(NativeMarketDataRuntime runtime,
        ReplayPreparedDefinitions prepared, DatabentoMarketDataRuntimeOptions registrations,
        ReplayTimeProvider clock, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(runtime); ArgumentNullException.ThrowIfNull(prepared);
        ArgumentNullException.ThrowIfNull(registrations); ArgumentNullException.ThrowIfNull(clock);
        if (clock.GetUtcNow() != prepared.AsOfUtc || prepared.Definitions.Count is < 1 or > MaximumRows)
            throw new InvalidDataException("REPLAY.DEFINITION_PREPARATION_CLOCK_OR_COVERAGE_MISMATCH");
        physicalCancellation.ThrowIfCancellationRequested();
        runtime.ConfigureCatalog(MaximumRows, (uint)MaximumPreparedBytes);
        await runtime.HydrateCatalogAsync(Source(), physicalCancellation).ConfigureAwait(false);
        return new NativeContractCatalog(runtime, registrations, clock);

        async IAsyncEnumerable<CatalogSourceLine> Source()
        {
            foreach (var definition in prepared.Definitions)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                yield return new(definition.Dataset, definition.Json);
            }
            await Task.CompletedTask.ConfigureAwait(false);
        }
    }

    static bool Hash(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
}
