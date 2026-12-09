using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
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
    IReferenceDbReadContext database, ILogger<InstrumentDefinitionRefresh> logger) : IApplicationStartupPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.CATALOG.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var definitions = source();
        if (definitions.AsOfUtc > clock.GetUtcNow() || definitions.Definitions.Count is < 1 or > 4096
            || definitions.Definitions.Any(row => row.Dataset != "GLBX.MDP3" || row.Asset != "ES"
                || row.InstrumentClass != "F" || row.Currency != "USD" || row.Deleted))
            throw new InvalidDataException("BACKTEST.CATALOG.ES_ASOF_DEFINITIONS_REQUIRED");
        var current = await store.GetSnapshotAsync(token).ConfigureAwait(false);
        if (current is null)
        {
            using var refresh = new InstrumentDefinitionRefresh(new FrozenProvider(definitions), store,
                new() { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                    TradeStrategySymbolDatasets = ["GLBX.MDP3"], Contracts = [] }, clock, logger);
            current = await refresh.RefreshAsync(token).ConfigureAwait(false);
        }
        if (current.RecordCount != definitions.Definitions.Count || current.CompletedUtc > clock.GetUtcNow().UtcDateTime
            || !current.Datasets.SequenceEqual(new[] { "GLBX.MDP3" }))
            throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_SNAPSHOT_MISMATCH");
        var expected = definitions.Definitions.Select(row => Hash(row.Json)).Order(StringComparer.Ordinal).ToArray();
        List<string> actual = [];
        for (var bucket = 0; bucket < 128; bucket++)
            await foreach (var json in database.ReadInstrumentDefinitionJsonAsync(current.Id, "GLBX.MDP3", bucket, token).ConfigureAwait(false))
            {
                if (actual.Count >= expected.Length) throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_RECORD_COUNT_MISMATCH");
                actual.Add(Hash(json));
            }
        if (!expected.SequenceEqual(actual.Order(StringComparer.Ordinal)))
            throw new InvalidDataException("BACKTEST.CATALOG.RETAINED_ORIGINAL_RECORD_MISMATCH");
        var products = await store.GetSymbolsAsync(current.Id, TradeStrategyFamilyType.Futures, token).ConfigureAwait(false);
        if (products.Length != 1 || products[0].Symbol != "ES" || products[0].Currency != "USD"
            || products[0].Exchange is not ("CME" or "XCME"))
            throw new InvalidDataException("BACKTEST.CATALOG.EXACT_ES_PRODUCT_REQUIRED");
    }
    static string Hash(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    sealed class FrozenProvider(ReplayPreparedDefinitions definitions) : IInstrumentDefinitionProvider
    {
        public async IAsyncEnumerable<ExactInstrumentDefinition> ReadLatestAsync(string dataset,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (dataset != "GLBX.MDP3") throw new InvalidOperationException("BACKTEST.CATALOG.DATASET_NOT_COVERED");
            foreach (var row in definitions.Definitions) { cancellationToken.ThrowIfCancellationRequested(); yield return row; }
            await Task.CompletedTask;
        }
    }
}
