using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
public sealed class DescriptorIsolationTests
{
    sealed class NoDatabaseOwner:IPostgresEventTransaction
    {
        public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>throw new InvalidOperationException("No database operation allowed in descriptor inspection.");
        public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>throw new InvalidOperationException("No retry transaction allowed.");
    }
    [Fact]public void AuditDescriptorsUseOnlyTransientProjectionAndPublishNoCommandsOrTerminalMessages()
    {
        var descriptors=EsDailySnapshotAuditProjectionDescriptors.Create(new NoDatabaseOwner(),new(128,4*1024*1024,100000));
        Assert.Equal(5,descriptors.Count);Assert.All(descriptors,d=>{Assert.False(d.UseDurableReplay);Assert.False(d.PublishProcessingEvent);Assert.False(d.PublishTerminalEvent);Assert.NotNull(d.RebuildReadModelAsync);Assert.True(typeof(EsDailyAuditEvent).IsAssignableFrom(d.SourceEventType));});
    }
    [Fact]public async Task RebuildCannotApplyToLiveProjectionEvenWhenSourceIsCommitted()
    {
        var descriptors=EsDailySnapshotAuditProjectionDescriptors.Create(new NoDatabaseOwner(),new(128,4*1024*1024,100000),committedRevision:(_,_)=>Task.FromResult(1L));
        await Assert.ThrowsAsync<NotSupportedException>(()=>descriptors.First().RebuildReadModelAsync!(new EsDailyStrategySignalDecisionRecordedEvent(),CancellationToken.None));
    }
}
