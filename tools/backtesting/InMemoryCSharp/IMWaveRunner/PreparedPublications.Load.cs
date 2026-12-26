using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.InMemoryCSharp;
public sealed partial class PreparedPublicationDataset
{
 public static PreparedPublicationDataset Load(InputPin pin,PreparedContext<EsDailyStrategySnapshot> context)
 {
  using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length is <1 or >1024*1024||stream.Length>pin.MaximumBytes)throw new InvalidDataException("IM.PUBLICATIONS.BYTE_LIMIT");
  var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);
  if(stream.ReadByte()!=-1||Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("IM.PUBLICATIONS.PIN_MISMATCH");
  var d=JsonSerializer.Deserialize<PreparedPublicationDocument>(bytes,Options())??throw new InvalidDataException("IM.PUBLICATIONS.NULL");var snapshot=context.OpeningSnapshots[0];
  if(d.Schema!=Version||d.Classification!="SyntheticControlled"||d.CaseSha256!=context.Inputs["case"].Sha256||d.SourceSha256!=context.SourceSha256||d.CalibrationSha256!=context.Inputs["calibration.json"].Sha256||d.Contract!=snapshot.InstrumentSession.Value!.Contract.Value||d.Session!=snapshot.InstrumentSession.Value.ValueDate.Value||d.Feed.IsDefaultOrEmpty||d.Feed.Length>4096||d.Cohorts.IsDefaultOrEmpty||d.Cohorts.Length>32)throw new InvalidDataException("IM.PUBLICATIONS.SOURCE_OR_SHAPE");
  if(!d.Families.SequenceEqual(new[]{"FeedHealth","SessionCalendar","EconomicCalendar","CompletedFiveMinuteCohorts"})||d.InitialCohort is null||d.InitialCohort!=snapshot.Market.Value?.CurrentIndicators.Value)throw new InvalidDataException("IM.PUBLICATIONS.DECLARED_FAMILIES_OR_INITIAL_COHORT");
  long last=0,ordinal=0;foreach(var f in d.Feed){if(f.RawOrdinal<=ordinal||f.EventNs<=0||f.AvailableNs<f.EventNs||f.AvailableNs<last||f.Sequence<=0||string.IsNullOrEmpty(f.Generation))throw new InvalidDataException("IM.PUBLICATIONS.FEED_ORDER");ordinal=f.RawOrdinal;last=f.AvailableNs;}
  long barEnd=0;last=0;foreach(var c in d.Cohorts){if(c.BarEndNs<=barEnd||c.PublishedNs<=0||c.AvailableNs<c.PublishedNs||c.AvailableNs<c.BarEndNs||c.AvailableNs<last||c.Sequence<=0||new[]{c.Atr14,c.Ema20,c.Ema50,c.Ema200}.Any(n=>!double.IsFinite(n)||n<=0)||string.IsNullOrEmpty(c.Id))throw new InvalidDataException("IM.PUBLICATIONS.COHORT_ORDER");barEnd=c.BarEndNs;last=c.AvailableNs;}
  return new(d,pin.Sha256);
 }
 public PreparedFeedPublication? FeedAt(long rawOrdinal,long cut)=>Document.Feed.FirstOrDefault(f=>f.RawOrdinal==rawOrdinal&&f.AvailableNs<=cut);
 public EsDailyIndicatorFacts? CohortAt(long cut){for(var i=Document.Cohorts.Length-1;i>=0;i--)if(Document.Cohorts[i].AvailableNs<=cut)return cohorts[i];return null;}
}
