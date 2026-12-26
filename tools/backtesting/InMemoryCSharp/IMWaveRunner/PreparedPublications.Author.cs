using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
namespace Ifm.InMemoryCSharp;
public sealed partial class PreparedPublicationDataset
{
 public static InputPin Author(PreparedWave wave,string newPath)
 {
  if(File.Exists(newPath))throw new IOException("Prepared publications require a new immutable path.");
  var generation=wave.Context.OpeningSnapshots[0].Market.Value!.FeedGeneration.Value!;
  var feed=wave.Source.Where(r=>r.Action=="T"&&r.EventNs>=wave.OpeningNs).Select(r=>new PreparedFeedPublication(r.Ordinal,r.EventNs,r.ReceiveNs,r.Ordinal,true,generation)).ToImmutableArray();
  var initial=wave.Context.OpeningSnapshots[0].Market.Value!.CurrentIndicators.Value!;var data=ImmutableArray.CreateBuilder<PreparedCohortPublication>();
  var initialBar=PreparedWave.Integer(initial.BarEndNs);
  data.Add(new(initialBar,PreparedWave.Integer(initial.PublishedNs),PreparedWave.Integer(initial.AvailableNs),1,PreparedWave.Number(initial.Atr14),wave.Ema20,wave.Ema50,wave.Ema200,"PreparedInitialCompletedCohort"));
  const long interval=300_000_000_000;
  for(var bar=checked(initialBar+interval);bar<=wave.Source[^1].EventNs;bar=checked(bar+interval)){
   var source=wave.Source.FirstOrDefault(r=>r.Action=="T"&&r.EventNs>=bar);if(source is null)break;
   data.Add(new(bar,source.EventNs,source.ReceiveNs,data.Count+1,wave.Atr[source.Ordinal],wave.Ema20,wave.Ema50,wave.Ema200,"PreparedConstantEmaDeclaredAtr/"+source.Ordinal.ToString(CultureInfo.InvariantCulture)));
  }
  var document=new PreparedPublicationDocument(Version,"SyntheticControlled","Author-declared healthy feed, fixed session calendar and economic-calendar coverage observations at supplied source cuts, and completed-five-minute cohorts; fixed prepared EMA/original per-row ATR. Initial cohort preserved exactly. No observed live publication or financial authority.",wave.Context.Inputs["case"].Sha256,wave.Context.SourceSha256,wave.Context.Inputs["calibration.json"].Sha256,wave.Contract,wave.Day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),["FeedHealth","SessionCalendar","EconomicCalendar","CompletedFiveMinuteCohorts"],initial,feed,data.ToImmutable());
  var bytes=JsonSerializer.SerializeToUtf8Bytes(document,Options());using(var output=new FileStream(newPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(bytes);output.Flush(true);}
  return new(newPath,Convert.ToHexStringLower(SHA256.HashData(bytes)),bytes.Length);
 }
}
