using System.Collections.Immutable;
using Ifm.SnapshotFinancialNativeJournal;
namespace Ifm.SnapshotNativeJournalOwner;
/// <summary>Independent SQL payloads must identify every actual committed frame returned before
/// the real native ACK; a source-head count alone is insufficient.</summary>
public static class NativeJournalFinalCut
{
 public static bool Matches(SourceJournalDatabaseObservation observed,ImmutableArray<NativeAcknowledgedJournalFrame> acknowledged)
 {
  if(!observed.Complete||observed.HasFinancialEffects||observed.HasUnclassifiedRows||acknowledged.IsDefault)return false;
  var actual=observed.Events.SelectMany(e=>e.NativeFrames.Select(f=>(Event:e,Frame:f))).ToArray();
  var receipts=acknowledged.SelectMany(a=>a.OriginalAssociations).ToArray();if(actual.Length!=receipts.Length||actual.Length==0)return false;
  var matched=new HashSet<(Guid,long)>();
  foreach(var receipt in receipts){var c=receipt.Committed;var key=(c.FramesObservedId,c.Frame.Ordinal);if(!matched.Add(key))return false;
   var candidates=actual.Where(x=>x.Event.Id==c.FramesObservedId&&x.Event.StreamVersion==c.FramesObservedRevision&&x.Frame.JournalOrdinal==c.Frame.Ordinal).ToArray();
   if(candidates.Length!=1)return false;var f=candidates[0].Frame;
   if(f.NativeEpoch!=receipt.NativeEpoch||f.NativeOrdinal!=receipt.NativeOrdinal||f.EventNs!=receipt.OriginalEventNs||f.OriginalObservationId!=c.Frame.OriginalNativeObservationId||f.Price!=c.Frame.Price||f.Size!=c.Frame.Size)return false;
  }
  return matched.Count==actual.Length;
 }
}
