public sealed class MonitorJoinTests
{
 [Fact]public async Task Existing_source_failure_is_preserved_and_secondary_monitor_failure_retained(){using var stop=new CancellationTokenSource();var primary=new InvalidDataException("OriginalSource");await NativeJournalMonitorJoin.JoinAsync(Task.FromException(new IOException("MonitorFailure")),stop,primary);Assert.Equal("OriginalSource",primary.Message);Assert.Contains("MonitorFailure",(string)primary.Data["NATIVE.JOURNAL.MONITOR_JOIN_FAILURE"]!);}
 [Fact]public async Task Monitor_failure_without_prior_source_failure_still_fails(){using var stop=new CancellationTokenSource();await Assert.ThrowsAsync<IOException>(()=>NativeJournalMonitorJoin.JoinAsync(Task.FromException(new IOException("MonitorFailure")),stop,null));}
}
