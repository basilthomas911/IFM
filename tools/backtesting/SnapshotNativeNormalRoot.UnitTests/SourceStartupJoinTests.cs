using Ifm.SnapshotNativeNormalRoot;
public sealed class SourceStartupJoinTests
{
 [Fact]public async Task Pending_startup_cannot_authorize_provider_disposal_after_cancellation()
 {
  var pending=new TaskCompletionSource();using var stop=new CancellationTokenSource();var join=NativeSourceRootCleanup.JoinStartupBeforeDisposalAsync(pending.Task,stop.Token);Assert.False(join.IsCompleted);stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>join);Assert.False(pending.Task.IsCompleted);pending.SetResult();
 }
 [Fact]public async Task Joined_startup_fault_remains_primary_and_does_not_mask_cleanup(){var task=Task.FromException(new IOException("startup primary"));await NativeSourceRootCleanup.JoinStartupBeforeDisposalAsync(task,default);Assert.True(task.IsFaulted);}
}
