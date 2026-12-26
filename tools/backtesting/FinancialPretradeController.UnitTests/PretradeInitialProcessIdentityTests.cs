using Ifm.FinancialPretradeController;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class PretradeInitialProcessIdentityTests
{
 static WorkerPinnedFile Image()=>new("C:/controlled-child.exe",1,new string('a',64));
 static WorkerProcessIdentity Actual()=>new(17,123,Image().Path,Image().Sha256);
 [Fact]public async Task Newborn_image_is_retried_with_original_kernel_identity_and_fence(){var calls=0;var fences=0;var actual=await PretradeInitialProcessIdentity.ObserveAsync(17,123,Image(),()=>{if(++calls<3)throw new InvalidDataException("WORKER.V2.PROCESS_IMAGE_MISSING");return Actual();},()=>false,()=>fences++,CancellationToken.None);Assert.Equal(3,calls);Assert.Equal(Actual(),actual);Assert.True(fences>=4);}
 [Theory][InlineData(true)][InlineData(false)]public async Task Kernel_identity_change_is_never_retried(bool pid){var calls=0;await Assert.ThrowsAsync<InvalidDataException>(()=>PretradeInitialProcessIdentity.ObserveAsync(17,123,Image(),()=>{calls++;return pid?Actual() with{ProcessId=18}:Actual() with{ProcessStartedUtcTicks=124};},()=>false,()=>{},CancellationToken.None));Assert.Equal(1,calls);}
 [Fact]public async Task Early_exit_never_invents_image_observation(){var calls=0;var e=await Assert.ThrowsAsync<InvalidDataException>(()=>PretradeInitialProcessIdentity.ObserveAsync(17,123,Image(),()=>{calls++;return Actual();},()=>true,()=>{},CancellationToken.None));Assert.Equal("PRETRADE.CHILD_EXIT_BEFORE_IMAGE_OBSERVED",e.Message);Assert.Equal(0,calls);}
 [Fact]public async Task Closed_start_fence_stops_retry_without_new_process(){var calls=0;await Assert.ThrowsAsync<InvalidOperationException>(()=>PretradeInitialProcessIdentity.ObserveAsync(17,123,Image(),()=>{calls++;return Actual();},()=>false,()=>throw new InvalidOperationException("Original Start closed"),CancellationToken.None));Assert.Equal(0,calls);}
 [Fact]public async Task Original_cancellation_caps_observation(){using var c=new CancellationTokenSource();c.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>PretradeInitialProcessIdentity.ObserveAsync(17,123,Image(),()=>Actual(),()=>false,()=>{},c.Token));}
}
