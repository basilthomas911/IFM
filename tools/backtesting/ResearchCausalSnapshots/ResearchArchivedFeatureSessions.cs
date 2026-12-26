using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchArchivedFeatureSessionInput(DateOnly Date,string Contract,ResearchPinnedInput OriginalRaw12,ResearchPinnedInput OriginalExtractedFeatures);
public sealed record ResearchArchivedFeatureSession(EsDailyHistorySession Summary,ResearchPinnedInput OriginalRaw12,ResearchPinnedInput OriginalExtractedFeatures,string Classification="PreservedSourceFeatures.NotTradeOutcomesOrEventStoreReceipts.v1");
/// <summary>Source qualification, detector wave outcomes and calibration features only. Saved trade outcomes/accepted sets never generate current signals.</summary>
public static class ResearchArchivedFeatureSessions
{
 public static ResearchArchivedFeatureSession Read(ResearchArchivedFeatureSessionInput input)
 {
  var raw=ResearchCorpusScope.ReadPinned(input.OriginalRaw12,268_435_456);if(raw.Length==0||raw.Length%12!=0)throw new InvalidDataException("RESEARCH.FEATURES.ORIGINAL_RAW12_REQUIRED");var lastNs=System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(raw.Length-12,8));
  using var source=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(input.OriginalExtractedFeatures,33_554_432));var day=input.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);var sessions=source.RootElement.GetProperty("Sessions").EnumerateArray().Where(s=>s.GetProperty("Date").GetString()==day&&s.GetProperty("Contract").GetString()==input.Contract).ToArray();if(sessions.Length!=1||sessions[0].GetProperty("Rows").GetInt64()!=raw.LongLength/12||lastNs<=0)throw new InvalidDataException("RESEARCH.FEATURES.EXACT_ORIGINAL_SESSION_AND_ROWS_REQUIRED");
  var waves=source.RootElement.GetProperty("Waves").EnumerateArray().Where(w=>w.GetProperty("Date").GetString()==day&&w.GetProperty("Clock").GetString() is "Bull" or "Bear").Select(w=>new EsDailyHistoricalWave(w.GetProperty("Clock").GetString()=="Bull"?EsDailyHistoryClock.Bull:EsDailyHistoryClock.Bear,w.GetProperty("Direction").GetInt32(),w.GetProperty("DCNs").GetInt64(),w.GetProperty("EndNs").GetInt64(),w.GetProperty("ReachedExtension").GetBoolean(),w.GetProperty("Resolved").GetBoolean())).ToArray();
  var morning=source.RootElement.GetProperty("Morning").EnumerateArray().Where(m=>m.GetProperty("Date").GetString()==day&&m.GetProperty("ID").GetString()!.Contains(":Bull:",StringComparison.Ordinal)).Select(m=>{var f=m.GetProperty("Features");var signal=m.GetProperty("Signal15");return new EsDailyMorningHistoryRow(m.GetProperty("DCNs").GetInt64(),f.GetProperty("ATRRatio").GetDouble(),f.GetProperty("ReversalEfficiency").GetDouble(),f.GetProperty("DCVWAPDistanceT").GetDouble(),f.GetProperty("DCRTHReturnT").GetDouble(),signal.ValueKind==JsonValueKind.Null?null:signal.GetProperty("DownsideT").GetDouble());}).ToArray();
  if(waves.Any(w=>w.DcNs<=0||w.EndNs<w.DcNs||w.EndNs>lastNs||w.Direction is not(-1 or 1))||morning.Any(m=>m.DcNs<=0||m.DcNs>lastNs||new[]{m.AtrRatio,m.ReversalEfficiency,m.VwapDistanceT,m.RthReturnT}.Any(x=>!double.IsFinite(x))))throw new InvalidDataException("RESEARCH.FEATURES.CAUSAL_NUMERIC_SOURCE_REQUIRED");
  var summary=new EsDailyHistorySession{Date=input.Date,Contract=input.Contract,Eligible=sessions[0].GetProperty("Eligible").GetBoolean(),EligibilityReason="OriginalPreservedSourceQualification.NotTradeEligibility",SourceLineage="RawWithInitialBarCalibration.v1",SourceResolution="RawTrades.v1",SourceOrdinal=raw.LongLength/12,CompletedThroughNs=lastNs,Waves=waves,MorningRows=morning};return new(summary,input.OriginalRaw12,input.OriginalExtractedFeatures);
 }
}
