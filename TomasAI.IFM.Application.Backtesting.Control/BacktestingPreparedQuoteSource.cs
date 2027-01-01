using System.Collections.Immutable;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Actual original best-book observations; nullable prices retain unavailable book states.</summary>
public sealed record BacktestingPreparedQuotePublication([property:JsonPropertyName("o")]long OriginalOrdinal,[property:JsonPropertyName("t")]long EventNs,[property:JsonPropertyName("r")]long ReceiveNs,[property:JsonPropertyName("a")]long AvailableNs,[property:JsonPropertyName("i")]long InstrumentId,[property:JsonPropertyName("b")]decimal? Bid,[property:JsonPropertyName("k")]decimal? Ask,[property:JsonPropertyName("bq")]long BidQuantity,[property:JsonPropertyName("aq")]long AskQuantity,[property:JsonPropertyName("s")]long? ProviderSequence,[property:JsonPropertyName("u")]ushort PublisherId);
public sealed record BacktestingPreparedQuoteSource(BacktestingPreparedProvenance Provenance,ImmutableArray<BacktestingPreparedQuotePublication> Publications);
/// <summary>Explicit harness assumptions, not observed historical live-health or an economic-event calendar.</summary>
public sealed record BacktestingPreparedReadinessModel(string ModelId,string SourceSha256,string FeedMeaning,string EconomicCoverageMeaning,long CoverageStartNs,long CoverageEndNs);
/// <summary>One forward in-memory pass. Invalid latest books replace older valid books; no lookahead or stale fallback.</summary>
public sealed class BacktestingPreparedQuoteCursor(BacktestingPreparedQuoteSource? source)
{
 int next;long lastCut=long.MinValue;BacktestingPreparedQuotePublication? current;
 public BacktestingPreparedQuotePublication? At(long availableNs)
 {
  if(availableNs<lastCut)throw new InvalidOperationException("Prepared quote cut regressed.");lastCut=availableNs;
  if(source is null)return null;
  var rows=source.Publications;
  while(next<rows.Length&&rows[next].AvailableNs<=availableNs)current=rows[next++];
  return current;
 }
}
