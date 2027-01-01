namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;

public sealed record ControlImmutableReadReuseMeasurements(long Reuses,bool FilesHeld,long FullVerifiedEnvelopeLoads,string ReuseAuthority="ExactFreshHeadAndWindowsDenyWriteDeleteHandles_NoTtl");
public sealed partial class VersionedControlStore
{
 sealed record HeldReadView(Head Head,Envelope State,FileStream Snapshot,FileStream Inventory):IDisposable
 {public void Dispose(){try{Snapshot.Dispose();}finally{Inventory.Dispose();}}}
 HeldReadView? heldReadView;Head? highestObservedHead;long immutableReadReuses,verifiedEnvelopeLoads;
 public ControlImmutableReadReuseMeasurements ImmutableReadReuseMeasurements
 {get{lock(Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(root),static _=>new object()))return new(Interlocked.Read(ref immutableReadReuses),heldReadView is not null,Interlocked.Read(ref verifiedEnvelopeLoads));}}
 static byte[] ReadImmutableHeld(string path,out FileStream stream)
 {
  RejectLinks(path);stream=new(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  try{if(stream.Length>MaxBytes)throw new ControlStoreException("CONTROL.STORE.FILE_BOUND");var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return bytes;}
  catch{stream.Dispose();throw;}
 }
 void RequireMonotonicObservedHead(Head head)
 {
  if(highestObservedHead is {} prior&&(head.Revision<prior.Revision||head.Revision==prior.Revision&&head!=prior))
  {DropHeldReadView();throw new ControlStoreException("CONTROL.STORE.OBSERVED_HEAD_REGRESSION");}
  highestObservedHead=head; // Never trust an older head after observing a newer authoritative revision, even if its content fails validation.
 }
 void DropHeldReadView(){var previous=heldReadView;heldReadView=null;previous?.Dispose();}
 internal void ReleaseVerifiedReadFiles()
 {lock(Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(root),static _=>new object())){DropHeldReadView();var proof=ownerPathProof;ownerPathProof=null;proof?.Dispose();}}
}
