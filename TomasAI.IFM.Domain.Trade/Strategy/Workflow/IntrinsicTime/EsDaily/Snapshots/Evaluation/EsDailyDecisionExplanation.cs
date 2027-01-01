using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
internal static class EsDailyDecisionExplanation
{
 static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
 public static string N(double value)=>value.ToString("R",CultureInfo.InvariantCulture);
 public static string N(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
 public static string Time(long ns)=>TimeZoneInfo.ConvertTime(DateTimeOffset.UnixEpoch.AddTicks(ns/100),Eastern).ToString("yyyy-MM-dd HH:mm:ss.fff 'ET'",CultureInfo.InvariantCulture);
 public static string Name(EsDailyStrategyCode code)=>code switch{EsDailyStrategyCode.MorningBull=>"Morning Bull",EsDailyStrategyCode.MorningBear=>"Morning Bear",EsDailyStrategyCode.AfternoonBullFade=>"Afternoon Bull Fade",_=>"Afternoon Bear Extension"};
 public static string Scope(EsDailyStrategySnapshot s)=>Name(s.Identity.StrategyCode);
 public static string Ema(double e20,double e50,double e200)=>e20>e50&&e50>e200?"Strongly Bullish":e20<e50&&e50<e200?"Strongly Bearish":"Rangebound";
 public static string At(EsDailyField<EsDailyNumber>? field)=>field is{Status:EsDailyFieldStatus.Present,Value:{} value}&&long.TryParse(value.ExactText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var ns)?Time(ns):"unavailable";
 public static string Value(EsDailyField<EsDailyNumber>? field)
 {
  if(field is not{Status:EsDailyFieldStatus.Present,Value:{} value})return "unavailable";
  if(value.NumericType is EsDailyNumericType.Int64 or EsDailyNumericType.Decimal)return value.ExactText??"unavailable";
  return value.NumericType==EsDailyNumericType.Float64&&ulong.TryParse(value.BitsHex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits)?N(BitConverter.UInt64BitsToDouble(bits)):"unavailable";
 }
 public static string Selection(EsDailyStrategySnapshot s,string outcome,bool selected,IReadOnlyCollection<EsDailyStrategyCode> eligible,IReadOnlyCollection<EsDailyStrategyCode> unknown,string claim,long? row,decimal? price)
 {
  var candidates=eligible.Count==0?"none":string.Join(", ",eligible.Select(Name));var unresolved=unknown.Count==0?"none":string.Join(", ",unknown.Select(Name));
  if(selected)return $"{Scope(s)} selected. Native entry row {row}, price {(price is{} p?N(p):"unavailable")}; eligible candidates={eligible.Count} ({candidates}), unknown contenders=0, opportunity claim={claim}; exactly one candidate and a successful claim are required, so continue to Order Composition.";
  return outcome switch{
   "ES_DAILY.SIMULTANEOUS_CONFLICT"=>$"{Scope(s)} no trade. {eligible.Count} candidates qualify ({candidates}); RejectSimultaneous requires exactly one, so no candidate is selected.",
   "ES_DAILY.SELECTION_GROUP_UNAVAILABLE"=>$"{Scope(s)} strategy error. Eligibility is unknown for {unresolved}; known candidates={candidates}, but selection requires every contender resolved and exactly one candidate.",
   "ES_DAILY.GROUP_CONTEXT_CONFLICT"=>$"{Scope(s)} strategy error. Shared source/session context disagreement is observed across the target group; selection requires identical contract, session, source epoch, source row and signal time for all targets.",
   "ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE"=>$"{Scope(s)} strategy error. An executable entry is present at row {row}, but its opportunity identity is unavailable; claim requires contract/session, source epoch, native clock/direction and DC row.",
   "ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE"=>$"{Scope(s)} strategy error. The opportunity owner returned {claim}; a new retained claim is required, but the bounded claim store has no capacity.",
   "ES_DAILY.OPPORTUNITY_CONSUMED"=>$"{Scope(s)} no trade. The opportunity owner returned {claim}; entry requires a new Consumed claim, so this wave cannot submit another order.",
   "ES_DAILY.NO_CANDIDATE"=>$"{Scope(s)} no trade. Eligible candidates=0 and unknown contenders={unknown.Count}; selection requires exactly one eligible candidate with no unknown contenders.",
   _=>$"{Scope(s)} strategy error. Group outcome={outcome}, eligible={candidates}, unknown={unresolved}, claim={claim}; selection requires one eligible candidate, no unknown contender and a successful opportunity claim."};
 }
}
