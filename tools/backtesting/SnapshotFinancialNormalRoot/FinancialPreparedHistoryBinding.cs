using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Held original metadata inputs only; neither the reader nor the defer gate grants financial readiness.</summary>
public sealed class FinancialPreparedHistoryBinding
{
 public PreparedReadOnlySourceScope Sources{get;} public PinnedOriginalPreparedArchiveReader Reader{get;} public PreparedHistoryAssignedOnlyGate Gate{get;}
 readonly AttemptSupervisor owner;readonly SnapshotFinancialClock clock;readonly Guid run,generation;
 public FinancialPreparedHistoryBinding(PreparedReadOnlySourceScope sources,PinnedOriginalPreparedArchiveReader reader,PreparedHistoryAssignedOnlyGate gate,AttemptSupervisor owner,SnapshotFinancialClock clock)
 {
  ArgumentNullException.ThrowIfNull(sources);ArgumentNullException.ThrowIfNull(reader);ArgumentNullException.ThrowIfNull(gate);ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(clock);
  Sources=sources;Reader=reader;Gate=gate;this.owner=owner;this.clock=clock;run=clock.RunId??throw new InvalidDataException("FINANCIAL.PREPARATION.RUN_REQUIRED");generation=clock.Generation??throw new InvalidDataException("FINANCIAL.PREPARATION.CLOCK_REQUIRED");Require(clock,owner);
 }
 internal void Require(SnapshotFinancialClock actualClock,AttemptSupervisor actualOwner)
 {
  Sources.RequireCurrent();Reader.RequireReadOnlyRoute(clock,Sources,run,generation);owner.RequireAdmission();
  if(!ReferenceEquals(clock,actualClock)||!ReferenceEquals(owner,actualOwner)||owner.Identity.RunId!=run||Sources.Receipt.RunId!=run||Sources.Receipt.ControlGeneration!=owner.Identity.Generation||Sources.Receipt.SourceGeneration!=generation||Sources.Receipt.FinancialReady)throw new InvalidDataException("FINANCIAL.PREPARATION.SAME_ORIGINAL_INPUT_CLOCK_OWNER_REQUIRED");
 }
}
