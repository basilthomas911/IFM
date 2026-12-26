using Ifm.SnapshotFinancialNativeJournal;
public sealed partial class NativeJournalTests
{
 [Fact]public void ScalarReceiptViewsTrackOnlyActualAcknowledgments(){var f=new Fixture();Assert.Null(f.Epoch.LastAcknowledged);Assert.Equal(0,f.Epoch.AcknowledgedCount);f.Native.Publications=default;f.Epoch.Apply(f.Input);Assert.Null(f.Epoch.LastAcknowledged);Assert.Equal(0,f.Epoch.AcknowledgedCount);f.Epoch.Acknowledge(1);var first=f.Epoch.LastAcknowledged;Assert.NotNull(first);Assert.Same(f.Epoch.Acknowledged.Single(),first);Assert.Equal(1,f.Epoch.AcknowledgedCount);var frozen=f.Epoch.Acknowledged;var next=f.Input;next.Sequence=2;next.Ordinal++;f.Epoch.Apply(next);Assert.Same(first,f.Epoch.LastAcknowledged);f.Epoch.Acknowledge(2);Assert.Equal(2,f.Epoch.AcknowledgedCount);Assert.NotSame(first,f.Epoch.LastAcknowledged);Assert.Single(frozen);Assert.Equal(2,f.Epoch.Acknowledged.Length);}
}
