using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchGuardCalibrationRecipe(int Version,string Mode,string Clock,DateOnly ForecastMonth,DateOnly FirstRawSession,long KnowledgeCutNs,long ModeledAvailableNs,ResearchPinnedInput FrozenFoldBundle);
public sealed record ResearchFrozenGuardProjection(string Classification,string Mode,string Clock,DateOnly ForecastMonth,DateOnly HistoryStart,int HistoryWaves,long MaximumTrainingSourceNs,long ModeledAvailableNs,string SourceSha256,string SourceLineage,EsDailyGuardCutoffs Cutoffs,bool Retrained=false,bool HistoricalPublicationObserved=false);
/// <summary>Consumes preserved fitted cutoffs as original calibration inputs, not saved trade decisions/outcomes.</summary>
public static class ResearchFrozenGuardCalibration
{
 public static ResearchFrozenGuardProjection Read(ResearchGuardCalibrationRecipe r)
 {
  if(r.Version!=1||r.Mode is not("Ticks" or "Bars")||r.Clock!="Bull"||r.ForecastMonth.Day!=1||r.ForecastMonth.Year<1971||r.FirstRawSession==default||r.ModeledAvailableNs<=0||r.ModeledAvailableNs>r.KnowledgeCutNs)throw new InvalidDataException("RESEARCH.CALIBRATION.EXPLICIT_ORIGINAL_SCOPE_REQUIRED");
  using var doc=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(r.FrozenFoldBundle,33_554_432));var matches=doc.RootElement.EnumerateArray().Where(f=>f.GetProperty("Mode").GetString()==r.Mode&&f.GetProperty("Clock").GetString()==r.Clock&&f.GetProperty("Month").GetString()==r.ForecastMonth.ToString("yyyy-MM",CultureInfo.InvariantCulture)).ToArray();if(matches.Length!=1)throw new InvalidDataException("RESEARCH.CALIBRATION.EXACT_FROZEN_FOLD_REQUIRED");var fold=matches[0];var historyStart=DateOnly.ParseExact(fold.GetProperty("HistoryStart").GetString()!,"yyyy-MM",CultureInfo.InvariantCulture);var maximum=fold.GetProperty("HistoryMaxNs").GetInt64();var waves=fold.GetProperty("HistoryWaves").GetInt32();var cutoff=new EsDailyGuardCutoffs(fold.GetProperty("ATR").GetDouble(),fold.GetProperty("Eff").GetDouble(),fold.GetProperty("VWAP").GetDouble(),fold.GetProperty("Open").GetDouble(),fold.GetProperty("Downside").GetDouble());
  var monthNs=checked((r.ForecastMonth.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).Ticks-DateTime.UnixEpoch.Ticks)*100);if(historyStart!=r.ForecastMonth.AddMonths(-6)||maximum<=0||maximum>=monthNs||maximum>=r.ModeledAvailableNs||waves<=0||new[]{cutoff.AtrQ40,cutoff.EfficiencyQ40,cutoff.VwapQ80,cutoff.RthReturnQ80,cutoff.DownsideQ60}.Any(n=>!double.IsFinite(n)))throw new InvalidDataException("RESEARCH.CALIBRATION.CAUSAL_TRAINING_PERIOD_REQUIRED");
  var lineage=r.Mode=="Bars"?"OriginalCompletedSecondBarsFeatureCalibration":historyStart<r.FirstRawSession?"OriginalTicksCalibration.WithExplicitBarsBeforeFirstRaw":"OriginalRawTicksFeatureCalibration";
  return new("PreservedOriginalCalibrationInput.WithDeclaredAvailability",r.Mode,r.Clock,r.ForecastMonth,historyStart,waves,maximum,r.ModeledAvailableNs,r.FrozenFoldBundle.Sha256,lineage,cutoff);
 }
}
