using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialStartupFrameTests
{
 [Fact]public async Task Original_preparation_frame_has_no_established_permit_and_joins_actual_children_after_seal()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root))
  {
   var held=new HashSet<Guid>{root.FrameId};var lease=FinancialRootFrameLease.OriginalStartup(root.FrameId,f.Work,f.Observations,f.Clock,f.Owner,held);Assert.Equal("StartupOriginalAdmission.NoEstablishedPermit",lease.DatabaseOwnership);var message=f.Work.RegisterDeferredWork(MessageOrigins.Capture(new object(),f.Clock),"ControlledStartupCommandReceipt")!;message.ConfirmAdmitted();var drain=lease.DrainAndReleaseAsync(default).AsTask();Assert.False(drain.IsCompleted);f.Owner.SealAdmission();Assert.ThrowsAny<Exception>(()=>FinancialRootFrameLease.OriginalStartup(root.FrameId,f.Work,f.Observations,f.Clock,f.Owner,held));message.ConfirmCompleted();await drain;Assert.True(lease.JoinedAndReleased);Assert.Empty(held);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact]public async Task Caller_chosen_frame_cannot_become_an_original_preparation_frame()
 {await using var f=new FinancialFrameLeaseTests.Fixture();var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){Assert.Throws<InvalidOperationException>(()=>FinancialRootFrameLease.OriginalStartup(Guid.NewGuid(),f.Work,f.Observations,f.Clock,f.Owner,[]));await f.Work.CompleteCurrentFrameAsync(default);}}
}
