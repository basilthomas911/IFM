using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Shared.MarketData.Definitions;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Exact authenticated cold definitions for ordinary InstrumentDefinitionRefresh. No online fallback.</summary>
public sealed class ReplayInstrumentDefinitionProvider(Func<IReadOnlyList<ReplayPreparedDefinitions>> sources, ReplayTimeProvider clock)
    : IInstrumentDefinitionProvider
{
    public async IAsyncEnumerable<ExactInstrumentDefinition> ReadLatestAsync(string dataset,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var inputs = sources().ToArray();
        if (inputs.Length is < 1 or > 16 || inputs.Any(input => input.AsOfUtc > clock.GetUtcNow()))
            throw new InvalidDataException("REPLAY.DEFINITIONS.SOURCE_CUT_MISMATCH");
        var rows = inputs.SelectMany(input => input.Definitions).Where(row => row.Dataset == dataset).ToArray();
        if (rows.Length is < 1 or > 4096) throw new ReplayNoCoverageException("InstrumentDefinitionDataset:" + dataset);
        foreach (var group in rows.GroupBy(row => (row.PublisherId, row.InstrumentId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Select(row => row.Json).Distinct(StringComparer.Ordinal).Count() != 1)
                throw new InvalidDataException("REPLAY.DEFINITIONS.CONFLICTING_ORIGINALS");
            yield return group.First();
        }
        await Task.CompletedTask;
    }
}
