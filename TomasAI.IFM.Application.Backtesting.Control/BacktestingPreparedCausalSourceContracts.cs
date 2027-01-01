using System.Collections.Immutable;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Prepared original trades with one provenance declaration, not repeated per-row metadata.</summary>
public sealed record BacktestingPreparedCompactTrade(
 [property:JsonPropertyName("o")]long OriginalSourceOrdinal,
 [property:JsonPropertyName("t")]long EventNs,
 [property:JsonPropertyName("r")]long ReceiveNs,
 [property:JsonPropertyName("a")]long AvailableNs,
 [property:JsonPropertyName("p")]decimal Price,
 [property:JsonPropertyName("q")]long Quantity,
 [property:JsonPropertyName("s")]long? ProviderSequence,
 [property:JsonPropertyName("u")]ushort PublisherId,
 [property:JsonPropertyName("h")]string OriginalRowSha256);
/// <summary>Source progress and causal publications only; no workflow or financial execution state.</summary>
public sealed record BacktestingPreparedCausalSource(
 string Kind,long InstrumentId,string Contract,BacktestingPreparedProvenance Provenance,
 EsDailyHistoricalNativeSourceSeed Seed,long SeedAvailableNs,
 string PreparationProducerVersion,string PreparationProducerSha256,
 ImmutableArray<EsDailyField<EsDailyIndicatorFacts>> Cohorts,
 ImmutableArray<BacktestingPreparedCompactTrade> Trades)
{
 public const string SupportedKind="OriginalTradesWithNativeSeed.v1";
 // Matches the finite financial source-owner ceiling. Each saved case declares its exact row bound.
 public const int MaximumTrades=1000000;
}
