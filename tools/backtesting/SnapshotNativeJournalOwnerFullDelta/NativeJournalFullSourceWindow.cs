using Ifm.SnapshotNativeFeedOwner;
namespace Ifm.SnapshotNativeJournalOwner;
/// <summary>This owned qualification is the complete independently pinned original source,
/// not the separately sealed twenty-record diagnostic. No expected strategy outcome is consumed.</summary>
public static class NativeJournalFullSourceWindow
{
 public static void Require(NativeFeedOwnedRequest request)
 {
  if(request.InitialUtc!=new DateTimeOffset(2026,11,3,23,0,0,TimeSpan.Zero)||request.BusinessStartUtc!=new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero).AddMilliseconds(100)||request.EndExclusiveUtc!=new DateTimeOffset(2026,11,4,14,38,0,TimeSpan.Zero)||request.Archive.Bytes!=629408||request.Archive.Sha256!="2b3f567db499cd021a9b9b22f8374e4dfb7eeeb1348c131f0c08e97a055ac54d")
   throw new InvalidDataException("NATIVE.JOURNAL.FULL_PINNED_ORIGINAL_WINDOW_REQUIRED");
 }
}
