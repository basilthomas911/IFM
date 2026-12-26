using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.Identity;
namespace Ifm.SnapshotNativeJournalControllerObservation;
/// <summary>Normal SequenceIdSchemaDb.CreateAll creates every declared sequence, including
/// unused financial identifiers. Only untouched initial states are schema metadata.</summary>
public static class NativeJournalInitializedSequences
{
 static readonly HashSet<string> Names=Enum.GetNames<SequenceName>()
  .Select(n=>"public."+n.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
 public static bool IsSourceOrUntouchedNormalSequence(SourceJournalSequenceObservation item)=>
  NativeJournalPostgresObservation.IsSourceSequence(item)||
  Names.Contains(item.Name)&&item.Start==1&&item.Increment==SequenceIdSettings.AllocationSize&&item.LastValue==1&&!item.Called;
}
