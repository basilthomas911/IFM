using System.Globalization;
namespace Ifm.ResearchCohortInputs;
/// <summary>Technical source/checkpoint consistency, never strategy readiness or eligibility.</summary>
public static class CohortRecordValidation
{
 public static void Require(CohortObservation o)
 {
  string Bits(double n)=>BitConverter.DoubleToUInt64Bits(n).ToString("x16",CultureInfo.InvariantCulture);bool Same(decimal? expected,double actual)=>expected is{} n&&Bits((double)n)==Bits(actual);
  if(o.OriginalRawOrdinal is <1 or >195104||!o.DerivedWarm||!o.DerivedValid||o.ActualEmaCheckpoint.Count<200||o.ActualAtrCheckpoint.ObservationCount<14||!Same(o.ActualEmaCheckpoint.Ema20,o.Numeric.Ema20)||!Same(o.ActualEmaCheckpoint.Ema50,o.Numeric.Ema50)||!Same(o.ActualEmaCheckpoint.Ema200,o.Numeric.Ema200)||!Same(o.ActualAtrCheckpoint.CurrentAtr,o.Numeric.Atr14)||o.ModeledAvailableNs!=o.Numeric.BarEndNs+1000000000||o.Numeric.PublishedNs!=o.ModeledAvailableNs||o.ModeledAvailableNs>o.OriginalEventNs||o.AvailabilityModel!="Declared.CompletedBarPlusOneSecond.PublicationAvailability.v1"||o.Numeric.EmaEventId!=Guid.Empty||o.Numeric.AtrEventId!=Guid.Empty||o.Numeric.EmaEventLogId!=0||o.Numeric.AtrEventLogId!=0)throw new InvalidDataException("COHORT.CHECKPOINT_SOURCE_IDENTITY_OR_MODEL_CONFLICT");
 }
}
