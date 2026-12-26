using Ifm.SnapshotNativeFeedOwner;
namespace Ifm.SnapshotNativeJournalOwner;
public static class NativeJournalDiagnosticWindow
{
 public static void Require(NativeFeedOwnedRequest request)
 {if(request.BusinessStartUtc!=request.InitialUtc.AddMinutes(5)||request.EndExclusiveUtc!=request.InitialUtc.AddMinutes(20))throw new InvalidDataException("NATIVE.JOURNAL.DIAGNOSTIC_EXACT_ORIGINAL20_WINDOW_REQUIRED");}
}
