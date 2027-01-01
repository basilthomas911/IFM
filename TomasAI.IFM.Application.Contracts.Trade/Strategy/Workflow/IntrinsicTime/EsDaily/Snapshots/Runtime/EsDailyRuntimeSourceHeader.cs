using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
/// <summary>Bounded typed duplicate evidence; holds no executable group, history or decision.</summary>
internal sealed class EsDailyRuntimeSourceHeader
{
 readonly EsDailySnapshotCaptureTrigger header;readonly EsDailyField<EsDailyInstrumentSession>? instrument;
 public EsDailyRuntimeSourceHeader(EsDailySnapshotCaptureTrigger trigger){header=trigger with{CapturedNs=null,KnowledgeCutNs=null,InstrumentFacts=null};instrument=trigger.InstrumentFacts;}
 public bool Same(EsDailyRuntimeSourceHeader other)=>header==other.header&&SameInstrument(instrument,other.instrument);
 static bool Metadata<T>(EsDailyField<T> a,EsDailyField<T> b)where T:class=>a.Status==b.Status&&a.SourceReceipt==b.SourceReceipt&&a.Reason==b.Reason&&a.KnownThroughWatermark==b.KnownThroughWatermark&&a.RawDiagnostic==b.RawDiagnostic;
 static bool SameInstrument(EsDailyField<EsDailyInstrumentSession>? a,EsDailyField<EsDailyInstrumentSession>? b)
 {
  if(ReferenceEquals(a,b))return true;if(a is null||b is null||!Metadata(a,b))return false;var av=a.Value;var bv=b.Value;if(ReferenceEquals(av,bv))return true;if(av is null||bv is null)return false;
  // All remaining fields are scalar typed records. Window arrays are compared by values, not backing-array identity.
  if((av with{Windows=new()})!=(bv with{Windows=new()}))return false;var aw=av.Windows;var bw=bv.Windows;if(ReferenceEquals(aw,bw))return true;if(!Metadata(aw,bw))return false;var ar=aw.Value;var br=bw.Value;if(ReferenceEquals(ar,br))return true;if(ar is null||br is null)return false;if(ar.Items.IsDefault||br.Items.IsDefault)return ar.Items.IsDefault&&br.Items.IsDefault;return ar.Items.AsSpan().SequenceEqual(br.Items.AsSpan());
 }
}
