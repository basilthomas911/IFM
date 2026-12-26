public sealed class ProbeCompletionTests
{
 [Fact]public async Task Original_owner_fault_is_propagated_without_waiting_for_missing_signal(){var signal=new TaskCompletionSource();var error=new InvalidDataException("OriginalPoolFailure");var actual=Task.FromException(error);Assert.Same(error,await Assert.ThrowsAsync<InvalidDataException>(()=>ProbeCompletion.WaitAsync(signal.Task,actual,default)));}
 [Fact]public async Task Signal_success_does_not_join_or_cancel_pending_owner(){var signal=Task.CompletedTask;var actual=new TaskCompletionSource();await ProbeCompletion.WaitAsync(signal,actual.Task,default);Assert.False(actual.Task.IsCompleted);actual.SetResult();}
 [Fact]public async Task Owner_completion_without_signal_is_rejected(){await Assert.ThrowsAsync<InvalidOperationException>(()=>ProbeCompletion.WaitAsync(new TaskCompletionSource().Task,Task.CompletedTask,default));}
}
