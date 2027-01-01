using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Exact producer fields retained as immutable records, without serializing or hashing source intent.
/// Local financial/journal capabilities and resident batch arrays are deliberately not retained.</summary>
public static class EsDailyOriginalSourceIdentity
{
 public static GenerateFuturesItiSignalCommand Capture(GenerateFuturesItiSignalCommand value)=>value with
 {ResidentAdmission=null,JournalSequence=0,JournalPayload=null,ResidentBatch=null};
 public static bool Same(GenerateFuturesItiSignalCommand a,GenerateFuturesItiSignalCommand b)
 {
  if(ReferenceEquals(a,b))return true;
  return a.CommandId==b.CommandId&&Equals(a.Subject,b.Subject)&&a.PostEvents==b.PostEvents&&a.EntityId==b.EntityId&&a.ErrorCode==b.ErrorCode&&Equals(a.RouteTo,b.RouteTo)
   &&a.ContractId==b.ContractId&&a.ValueDate==b.ValueDate&&a.TimePeriod==b.TimePeriod&&Date(a.Timestamp,b.Timestamp)
   &&Bits(a.FuturesPrice,b.FuturesPrice)&&Bits(a.VixFuturesPrice,b.VixFuturesPrice)&&a.TimeFrameStartValueDate==b.TimeFrameStartValueDate
   &&Atr(a.DailyAtr,b.DailyAtr)&&a.RequireDailyAtr==b.RequireDailyAtr&&Cursor(a.SourceCursor,b.SourceCursor)
   &&a.InputsFrozen==b.InputsFrozen&&a.InputUnavailableReason==b.InputUnavailableReason&&a.VerifiedEpochStart==b.VerifiedEpochStart
   &&a.SourceCaptureRequired==b.SourceCaptureRequired&&a.SourceEventId==b.SourceEventId&&Observation(a.MorningObservation,b.MorningObservation)
   &&Inputs(a.EsDailyInputs,b.EsDailyInputs);
 }
 static bool Bits(double a,double b)=>BitConverter.DoubleToInt64Bits(a)==BitConverter.DoubleToInt64Bits(b);
 static bool Date(DateTime a,DateTime b)=>a.Ticks==b.Ticks&&a.Kind==b.Kind;
 static bool Date(DateTime? a,DateTime? b)=>a.HasValue==b.HasValue&&(!a.HasValue||Date(a.Value,b!.Value));
 static bool Atr(DailyItiAtrThreshold? a,DailyItiAtrThreshold? b)=>ReferenceEquals(a,b)||a is not null&&b is not null&&a==b&&Bits(a.Value,b.Value)&&Date(a.ObservedAtUtc,b.ObservedAtUtc)&&Date(a.CalculatedAtUtc,b.CalculatedAtUtc);
 static bool Cursor(FuturesItiSourceCursor? a,FuturesItiSourceCursor? b)=>ReferenceEquals(a,b)||a is not null&&b is not null&&a==b&&Date(a.EventAtUtc,b.EventAtUtc)&&Date(a.ReceivedAtUtc,b.ReceivedAtUtc);
 static bool Decimal(decimal? a,decimal? b)
 {
  if(a.HasValue!=b.HasValue)return false;if(!a.HasValue)return true;
  Span<int> first=stackalloc int[4],next=stackalloc int[4];decimal.GetBits(a.Value,first);decimal.GetBits(b!.Value,next);return first.SequenceEqual(next);
 }
 static bool Observation(EsMorningFrozenObservation? a,EsMorningFrozenObservation? b)=>ReferenceEquals(a,b)||a is not null&&b is not null&&a==b&&Date(a.EmaBarEndUtc,b.EmaBarEndUtc)&&Date(a.EmaPublishedAtUtc,b.EmaPublishedAtUtc)&&Decimal(a.Ema20,b.Ema20)&&Decimal(a.Ema50,b.Ema50)&&Decimal(a.Ema200,b.Ema200);
 static bool Inputs(EsDailyFrozenInputs? a,EsDailyFrozenInputs? b)=>ReferenceEquals(a,b)||a is not null&&b is not null&&a.AtrValueDate==b.AtrValueDate&&Observation(a.Observation,b.Observation)&&Atr(a.Atr,b.Atr);
}
