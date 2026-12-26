using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.InMemoryCSharp;
public sealed partial class PreparedPublicationDataset
{
 EsDailyIndicatorFacts Cohort(PreparedCohortPublication p)
 {
  var receipt=new EsDailySourceReceipt{SourceId=Text("SyntheticControlled.PreparedCalibrationPublication"),SourceVersion=Text(Version),SourceOrdinal=N(p.Sequence),EventNs=N(p.BarEndNs),CalculatedNs=N(p.PublishedNs),AvailableNs=N(p.AvailableNs),PayloadSha256=Text(Sha256),ClockDomain=Text("UTC")};
  return new(){Atr14=F(p.Atr14),Ema20=F(p.Ema20),Ema50=F(p.Ema50),Ema200=F(p.Ema200),CohortId=Text(p.Id),IntervalNs=N(300_000_000_000),BarEndNs=N(p.BarEndNs),PublishedNs=N(p.PublishedNs),AvailableNs=N(p.AvailableNs),Warm=EsDailyField<EsDailyFlag>.Present(new(true)),Valid=EsDailyField<EsDailyFlag>.Present(new(true)),AtrReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt),EmaReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
 }
 public EsDailySourceReceipt FeedReceipt(PreparedFeedPublication p)=>new(){SourceId=Text("SyntheticControlled.DeclaredFeedHealth"),SourceVersion=Text(Version),SourceEpoch=Text(p.Generation),SourceOrdinal=N(p.Sequence),EventNs=N(p.EventNs),ObservedNs=N(p.EventNs),AvailableNs=N(p.AvailableNs),PayloadSha256=Text(Sha256),ClockDomain=Text("UTC")};
 public EsDailySourceReceipt SessionReceipt(PreparedFeedPublication p,string version)=>FeedReceipt(p) with{SourceId=Text("SyntheticControlled.DeclaredFixedSessionCalendar"),SourceVersion=Text(version),SourceEpoch=Text(Sha256)};
 public EsDailySourceReceipt CalendarReceipt(PreparedFeedPublication p,string version)=>FeedReceipt(p) with{SourceId=Text("SyntheticControlled.DeclaredFixedEconomicCoverage"),SourceVersion=Text(version),SourceEpoch=Text(Sha256)};
 static EsDailyField<string> Text(string text)=>EsDailyField<string>.Present(text);
 static EsDailyField<EsDailyNumber> N(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds",Version,ExactText:n.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> F(double n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points",Version,BitsHex:BitConverter.DoubleToUInt64Bits(n).ToString("x16",CultureInfo.InvariantCulture)));
}
