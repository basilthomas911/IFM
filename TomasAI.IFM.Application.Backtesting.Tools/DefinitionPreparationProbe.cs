using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;

/// <summary>Read-only genuine definition preparation/catalog proof. No strategy,
/// indicator, database writer or broker is started.</summary>
static class DefinitionPreparationProbe
{
    sealed record Manifest(string NativeLibrary, string NativeLibrarySha256, string OriginalArchive,
        long OriginalBytes, DateTimeOffset AsOfUtc, string Contract, string ProviderSymbol,
        uint Instrument, ushort Publisher, ReplayDefinitionSource Source);

    internal static async Task<int> RunAsync(string manifestPath, string reportPath)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2), TimeProvider.System);
        var bytes = await File.ReadAllBytesAsync(manifestPath, stop.Token);
        var manifest = JsonSerializer.Deserialize<Manifest>(bytes) ?? throw new InvalidDataException("Missing definition proof manifest.");
        await using var original = await VerifiedReplayArchive.OpenAsync(manifest.OriginalArchive,
            manifest.OriginalBytes, manifest.Source.SourceSha256, stop.Token);
        await using var library = await VerifiedReplayArchive.OpenAsync(manifest.NativeLibrary,
            new FileInfo(manifest.NativeLibrary).Length, manifest.NativeLibrarySha256, stop.Token);
        await using var native = new NativeMarketDataRuntime(manifest.NativeLibrary);
        var prepared = await ReplayDefinitionPreparation.ReadAsync(native, manifest.Source, manifest.AsOfUtc, stop.Token);
        var clock = new ReplayTimeProvider(manifest.AsOfUtc, new(Guid.NewGuid(), 1));
        var catalog = await ReplayDefinitionPreparation.CreateCatalogAsync(native, prepared, new()
        {
            FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, manifest.Source.Dataset),
            Contracts = [new DatabentoContractRegistration { DomainContractId = manifest.Contract,
                ProviderContractName = manifest.ProviderSymbol, Dataset = manifest.Source.Dataset,
                AssetTypeId = AssetTypeId.Futures, OnTheRun = true }]
        }, clock, stop.Token);
        var model = catalog.FindFutures(manifest.Contract) ?? throw new InvalidDataException("Prepared contract is missing.");
        var definition = catalog.Definitions[manifest.Contract];
        if (definition.Instrument != manifest.Instrument || definition.Publisher != manifest.Publisher
            || definition.Tick != 250_000_000 || model.Multiplier != "50")
            throw new InvalidDataException("Genuine native ES definition/catalog disagrees with frozen expected identity.");
        var report = new { Status = "Passed", Scope = "LocalDefinitionsAndNativeCatalogOnly",
            ManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), prepared.AsOfUtc,
            prepared.SourceSha256, prepared.PreparedSha256, prepared.SourceDefinitions, prepared.FutureDefinitions,
            AvailableDefinitions = prepared.Definitions.Count, Contract = model,
            definition.Instrument, definition.Publisher, definition.Tick,
            ProviderDeliverableCount = definition.Multiplier, UsdPerPoint = model.Multiplier,
            HistoricalHttpConfigured = false, TradingWorkersStarted = false, PaidData = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), stop.Token);
        Console.WriteLine("Passed genuine local definition/native catalog preparation; no trading qualification claimed.");
        return 0;
    }
}
