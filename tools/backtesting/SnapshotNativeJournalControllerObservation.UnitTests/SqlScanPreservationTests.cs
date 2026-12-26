using Ifm.SnapshotNativeJournalControllerObservation;
using Ifm.SnapshotNativeJournalOwner;
namespace ControllerObservationTests;
public sealed class SqlScanPreservationTests
{
 [Fact]public void Same_bounded_complete_SQL_scan_and_original_financial_validators_are_preserved()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,"tools/backtesting/SnapshotNativeJournalControllerObservation/NativeJournalBoundInspection.cs")))root=root.Parent;
  var original=File.ReadAllText(Path.Combine(root!.FullName,".artifacts/sp16/native-source-journal-component-v3/sealed-20261220T064605801072Z/source/SnapshotNativeJournalOwner/NativeJournalPostgresObservation.cs"));
  var expected=original[original.IndexOf("  var names=new List",StringComparison.Ordinal)..original.IndexOf(" public static bool IsSourceSequence",StringComparison.Ordinal)];expected=expected[..expected.LastIndexOf("\n }",StringComparison.Ordinal)].Replace("  await tx.CommitAsync(ct);return","  return");
  var current=File.ReadAllText(Path.Combine(root.FullName,"tools/backtesting/SnapshotNativeJournalControllerObservation/NativeJournalBoundInspection.cs"));current=current[current.IndexOf("  var names=new List",StringComparison.Ordinal)..current.LastIndexOf("\n }",StringComparison.Ordinal)];current=current.Replace("NativeJournalPostgresObservation.IsSourceMetadataRow(","IsSourceMetadataRow(").Replace("NativeJournalPostgresObservation.ValidateSourceEvent(","ValidateSourceEvent(").Replace("NativeJournalPostgresObservation.IsSourceSequence(","IsSourceSequence(");
  Assert.Equal(expected.Replace("\r\n","\n").Trim(),current.Replace("\r\n","\n").Trim());
 }
}
