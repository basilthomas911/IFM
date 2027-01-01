using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Stages genuine as-of native definitions through the existing catalog
/// coordinator and atomic event-sourced publication. Retry verifies every exact
/// retained provider record before reusing the current publication.</summary>
public sealed class ReplayInstrumentCatalogPreparation(Func<ReplayPreparedDefinitions> source,
    ReplayTimeProvider clock, ReplayCausalBarrier barrier, IInstrumentDefinitionStore store,
    IReferenceDbReadContext database, ILogger<InstrumentDefinitionRefresh> logger,
    Func<IReadOnlyList<ReplayPreparedDefinitions>>? universe = null) : IApplicationStartupPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.CATALOG.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var inputs = universe?.Invoke() ?? [source()];
        var definitions = inputs.SelectMany(input => input.Definitions).ToArray();
        if (inputs.Count is < 1 or > 16 || inputs.Any(input => input.AsOfUtc > clock.GetUtcNow()) || definitions.Length is < 1 or > 4096
            || definitions.Any(row => (row.Dataset, row.Asset) is not (("GLBX.MDP3", "ES") or ("XCBF.PITCH", "VX"))
                || row.InstrumentClass != "F" || row.Currency != "USD" || row.Deleted)
            || definitions.GroupBy(row => (row.Dataset,row.PublisherId,row.InstrumentId)).Any(group => group.Count() != 1))
            throw new InvalidDataException("BACKTEST.CATALOG.ASOF_UNIVERSE_DEFINITIONS_REQUIRED");
        var datasets = definitions.Select(row => row.Dataset).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var current = await store.GetSnapshotAsync(token).ConfigureAwait(false);
        if (current is null)
        {
            using var refresh = new InstrumentDefinitionRefresh(new ReplayInstrumentDefinitionProvider(() => inputs, clock), store,
                new() { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                    TradeStrategySymbolDatasets = datasets, Contracts = [] }, clock, logger);
            current = await refresh.RefreshAsync(token).ConfigureAwait(false);
        }
        if (current.RecordCount != definitions.Length || current.CompletedUtc > clock.GetUtcNow().UtcDateTime
            || !current.Datasets.Order(StringComparer.Ordinal).SequenceEqual(datasets))
            throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_SNAPSHOT_MISMATCH");
        var expected = definitions.Select(row => Hash(row.Json)).Order(StringComparer.Ordinal).ToArray();
        List<string> actual = [];
        foreach (var dataset in datasets)
          for (var bucket = 0; bucket < 128; bucket++)
            await foreach (var json in database.ReadInstrumentDefinitionJsonAsync(current.Id, dataset, bucket, token).ConfigureAwait(false))
            {
                if (actual.Count >= expected.Length) throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_RECORD_COUNT_MISMATCH");
                actual.Add(Hash(json));
            }
        if (!expected.SequenceEqual(actual.Order(StringComparer.Ordinal)))
            throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_ORIGINAL_RECORD_MISMATCH");
        var products = await store.GetSymbolsAsync(current.Id, TradeStrategyFamilyType.Futures, token).ConfigureAwait(false);
        var expectedRoots = definitions.Select(row => row.Asset).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        if (!products.Select(row => row.Symbol).Order(StringComparer.Ordinal).SequenceEqual(expectedRoots)
            || products.Any(row => row.Currency != "USD" || row.Symbol == "ES" && row.Exchange is not ("CME" or "XCME")
                || row.Symbol == "VX" && row.Exchange is not ("CFE" or "XCBF")))
            throw new InvalidDataException("BACKTEST.CATALOG.EXACT_UNIVERSE_PRODUCTS_REQUIRED");
    }
    static string Hash(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}
