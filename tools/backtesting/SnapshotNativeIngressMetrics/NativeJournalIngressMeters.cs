using System.Diagnostics.Metrics;
using System.Globalization;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNativeIngressMetrics;
public sealed record NativeIngressMetricCell(string Meter,string Instrument,string Tags,long Count,double TotalMilliseconds,double MaxMilliseconds,double LastMilliseconds);
public sealed record NativeIngressMetricsSnapshot(string Schema,Guid RunId,long Generation,string OriginalProfileSha256,string ExactObservedPhase,bool Complete,long CapturedMeasurements,long ExcludedOutsideDriving,long RejectedMeasurements,long CallbackFailures,long OverflowKeys,NativeIngressMetricCell[] Cells,bool FinancialAuthorityGranted=false);
/// <summary>Bounded synchronous observation of real existing histograms; no actor/transport/SQL
/// callback is added and no task, I/O, credential or policy is requested.</summary>
public sealed class NativeJournalIngressMeters:IDisposable
{
 public const int MaximumCells=256,MaximumTagValueLength=64,MaximumMeasurements=1000000;
 static readonly HashSet<string> Meters=new(StringComparer.Ordinal){"TomasAI.IFM.Shared.EventModelActor","TomasAI.IFM.CommandAuditPersistence","TomasAI.IFM.EventLogPersistence","TomasAI.IFM.Framework.Messaging.Nats","TomasAI.IFM.Application.EventProjector"};
 static readonly HashSet<string> Tags=new(StringComparer.Ordinal){"stage","actor.type","operation","outcome","projector","batch_mode","write_mode","lz4"};
 readonly object gate=new();readonly AttemptSupervisor original;readonly MeterListener listener=new();readonly Dictionary<string,NativeIngressMetricCell> cells=new(StringComparer.Ordinal);long captured,excluded,rejected,failures,overflow;bool disposed;
 public NativeJournalIngressMeters(AttemptSupervisor originalOwner)
 {
  ArgumentNullException.ThrowIfNull(originalOwner);if(originalOwner.Identity.RunId is null||originalOwner.Identity.Generation is null)throw new InvalidDataException("INGRESS.METRICS.ORIGINAL_BOUND_OWNER_REQUIRED");original=originalOwner;
  listener.InstrumentPublished=(instrument,observer)=>{if(Meters.Contains(instrument.Meter.Name)&&instrument.Unit=="ms"&&instrument is Histogram<double>)observer.EnableMeasurementEvents(instrument);};
  listener.SetMeasurementEventCallback<double>((instrument,value,tags,_)=>Record(instrument,value,tags));listener.Start();
 }
 void Record(Instrument instrument,double value,ReadOnlySpan<KeyValuePair<string,object?>> tags)
 {
  try{
   if(original.Snapshot().Phase!="SourceJournalDriving"){lock(gate)excluded++;return;}
   if(!double.IsFinite(value)||value<0||value>86400000||tags.Length>8||instrument.Name.Length>128||instrument.Name.Any(char.IsControl)){lock(gate)rejected++;return;}
   var selected=new SortedDictionary<string,string>(StringComparer.Ordinal);
   foreach(var tag in tags){if(!Tags.Contains(tag.Key))continue;var text=Convert.ToString(tag.Value,CultureInfo.InvariantCulture)??"";if(text.Length>MaximumTagValueLength||text.Any(char.IsControl)||text.Contains(';')||text.Contains('=')||!selected.TryAdd(tag.Key,text)){lock(gate)rejected++;return;}}
   var label=string.Join(";",selected.Select(p=>p.Key+"="+p.Value));var key=instrument.Meter.Name+"|"+instrument.Name+"|"+label;
   lock(gate){if(disposed)return;if(captured>=MaximumMeasurements){rejected++;return;}if(!cells.TryGetValue(key,out var previous)){if(cells.Count>=MaximumCells){overflow++;return;}previous=new(instrument.Meter.Name,instrument.Name,label,0,0,0,0);}var total=previous.TotalMilliseconds+value;if(!double.IsFinite(total)){rejected++;return;}cells[key]=previous with{Count=previous.Count+1,TotalMilliseconds=total,MaxMilliseconds=Math.Max(previous.MaxMilliseconds,value),LastMilliseconds=value};captured++;}
  }catch{lock(gate)failures++;} // Metric collection must never replace the original actor failure.
 }
 public NativeIngressMetricsSnapshot Snapshot()
 {lock(gate)return new("IFM.SP16.ExistingNormalIngressMeters.v1",original.Identity.RunId!.Value,original.Identity.Generation!.Value,original.Profile.Sha256,"SourceJournalDriving",rejected==0&&failures==0&&overflow==0,captured,excluded,rejected,failures,overflow,cells.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Value).ToArray());}
 public void Dispose(){lock(gate){if(disposed)return;disposed=true;}listener.Dispose();}
}
