using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Shared.EventSourcing;
/// <summary>Recorder contracts only. Supplied result fixtures are not strategy or financial qualification.</summary>
public sealed class AuditSinkTests
{
    sealed class ProfileSink:IEsDailySnapshotDecisionSink{public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken token)=>ValueTask.CompletedTask;}
    static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
    static EsDailyAuditSinkOptions Options=>new(32,256*1024*1024,32,16*1024*1024,32,TimeSpan.FromSeconds(3),TimeSpan.FromMilliseconds(200),TimeSpan.FromSeconds(5));
    static EsDailyStrategySnapshot Snapshot()=>EsDailySnapshotCapture.Capture(new("recorder-unit-test","scope",Guid.NewGuid()),null,Limits)[0];
    static EsDailyOperatorResult Result(EsDailyStrategySnapshot s,EsDailyOperator stage)=>new(){DecisionId=Guid.NewGuid().ToString("D"),Identity=s.Identity,SnapshotHash=s.SnapshotHash!,Operator=stage,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotApplicable,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="RecorderFixture.NotStrategyQualification",ReasonCode="RECORDER.FIXTURE",Explanation="A legal result tuple supplied to test recording only."};
    [Fact]public async Task SlowAppendCannotBlockProducerAndItemAndByteCreditsIncludeInflightWork()
    {
        var release=new TaskCompletionSource<EsDailyAuditAppendReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var sink=new EsDailyBoundedAuditSink(async(_,token)=>{entered.TrySetResult();return await release.Task.WaitAsync(token);},Options with{MaximumItems=2},Limits);
        await sink.StartAsync();var s=Snapshot();
        try
        {
            Assert.True(sink.RecordSnapshotAsync(s,CancellationToken.None).IsCompletedSuccessfully);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(sink.RecordAsync(s,Result(s,EsDailyOperator.RegimeDiscovery),CancellationToken.None).IsCompletedSuccessfully);
            Assert.True(sink.RecordAsync(s,Result(s,EsDailyOperator.MarketCondition),CancellationToken.None).IsCompletedSuccessfully);
            Assert.InRange(sink.Status.RetainedItems,1,2);Assert.InRange(sink.Status.RetainedBytes,1,Options.MaximumBytes);Assert.True(sink.Status.Dropped>0);Assert.Equal(0,sink.Status.Finalized);
        }
        finally{release.TrySetResult(new(true,null,null));await sink.DrainAsync();}
    }
    public class WriterProxy:DispatchProxy
    {
        public ConcurrentQueue<EsDailyAuditEvent> Events=new();public HashSet<Guid> Operations=[];
        protected override object? Invoke(MethodInfo? method,object?[]? args)
        {
            if(method?.Name!="SaveEventsAsync")throw new InvalidOperationException("Unexpected persistence operation.");
            lock(Operations)if(!Operations.Add((Guid)args![1]!))throw new InvalidOperationException("The same append operation was incorrectly reused.");
            var collection=(DomainEventCollection)args![2]!;foreach(var source in collection)Events.Enqueue((EsDailyAuditEvent)source);return Task.FromResult(collection);
        }
    }
    sealed class Delivery:IEsDailyCommittedAuditDelivery{public ValueTask PublishAsync(DomainEventCollection committed,CancellationToken token=default)=>ValueTask.CompletedTask;}
    [Fact]public async Task FiveActualCommittedStagesProduceOneInitialAndOneFinalWithDistinctAppendOperations()
    {
        var writer=DispatchProxy.Create<IEventSourceActorDbWriteContext,WriterProxy>();var probe=(WriterProxy)(object)writer;var appender=new EsDailySnapshotAuditAppender(writer,new Delivery());
        await using var sink=new EsDailyBoundedAuditSink(appender.TryAppendAsync,Options,Limits);await sink.StartAsync();var s=Snapshot();
        await sink.RecordSnapshotAsync(s,CancellationToken.None);await sink.RecordSnapshotAsync(s,CancellationToken.None);
        foreach(var r in AuditProcessedDecisionFixture.Results(s))await sink.RecordAsync(s,r,CancellationToken.None);
        await sink.DrainAsync();Assert.Equal(1,sink.Status.Finalized);Assert.Equal(7,probe.Events.Count);Assert.Equal(7,probe.Operations.Count);
        Assert.Single(probe.Events.OfType<EsDailyStrategySignalDecisionRecordedEvent>());Assert.Equal(5,probe.Events.OfType<EsDailyStrategyPipelineDecisionRecordedEvent>().Count());
        using var final=probe.Events.OfType<EsDailyStrategyEvaluationFinalizedEvent>().Single().ReadPayload(Limits);
        Assert.Equal(5,final.RootElement.GetProperty("terminalResults").GetArrayLength());Assert.Equal("RiskApproved",final.RootElement.GetProperty("aggregate").GetProperty("strategyState").GetString());Assert.Equal("Unknown",final.RootElement.GetProperty("aggregate").GetProperty("financialEffect").GetString());
        foreach(var source in probe.Events){using var payload=source.ReadPayload(Limits);var root=payload.RootElement;var id=root.TryGetProperty("snapshot",out var snapshot)?snapshot.GetProperty("identity"):root.TryGetProperty("result",out var result)?result.GetProperty("identity"):root.GetProperty("identity");Assert.Equal(s.Identity.OriginalTriggerId.ToString("D"),id.GetProperty("originalTriggerId").GetString());
            if(source is EsDailyStrategyPipelineDecisionRecordedEvent){Assert.False(root.TryGetProperty("snapshot",out _));Assert.Equal(2,root.GetProperty("schema").GetProperty("major").GetInt32());Assert.Equal(s.SnapshotHash,root.GetProperty("result").GetProperty("snapshotHash").GetString());}}
    }
    [Theory][InlineData(4,false)][InlineData(5,true)]
    public async Task MissingOrUnconfirmedStageNeverFabricatesFinalization(int stages,bool uncertain)
    {
        var recorded=new ConcurrentQueue<EsDailyAuditEvent>();
        await using var sink=new EsDailyBoundedAuditSink((source,_)=>{recorded.Enqueue(source);if(uncertain&&source is EsDailyStrategyPipelineDecisionRecordedEvent){using var p=source.ReadPayload(Limits);if(p.RootElement.GetProperty("result").GetProperty("operator").GetString()=="MarketCondition")return Task.FromResult(new EsDailyAuditAppendReceipt(null,"Unconfirmed","test uncertain response"));}return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null));},Options,Limits);
        await sink.StartAsync();var s=Snapshot();foreach(var r in AuditProcessedDecisionFixture.Results(s).Take(stages))await sink.RecordAsync(s,r,CancellationToken.None);
        await sink.DrainAsync();Assert.Equal(0,sink.Status.Finalized);Assert.Empty(recorded.OfType<EsDailyStrategyEvaluationFinalizedEvent>());if(uncertain)Assert.Equal(1,sink.Status.AppendUnconfirmed);
    }
    [Fact]public async Task ByteOverflowDropsAuditWithoutCallingPersistence()
    {
        var calls=0;await using var sink=new EsDailyBoundedAuditSink((_,_)=>{Interlocked.Increment(ref calls);return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null));},Options with{MaximumBytes=1},Limits);
        await sink.StartAsync();var s=Snapshot();await sink.RecordAsync(s,Result(s,EsDailyOperator.RegimeDiscovery),CancellationToken.None);await sink.DrainAsync();Assert.Equal(0,calls);Assert.Equal(0,sink.Status.RetainedItems);Assert.True(sink.Status.Dropped>0);
    }
    [Fact]public async Task PhysicalAppendDeadlineCancelsAndJoinsWithoutRetrying()
    {
        var calls=0;await using var sink=new EsDailyBoundedAuditSink(async(_,token)=>{Interlocked.Increment(ref calls);await Task.Delay(Timeout.InfiniteTimeSpan,token);return new(true,null,null);},Options with{AppendTimeout=TimeSpan.FromMilliseconds(50)},Limits);
        await sink.StartAsync();await sink.RecordSnapshotAsync(Snapshot(),CancellationToken.None);await sink.DrainAsync();Assert.Equal(1,calls);Assert.Equal(1,sink.Status.AppendUnconfirmed);Assert.Equal(0,sink.Status.UnjoinedAppends);Assert.NotNull(sink.Status.LastAppendDeadlineUtc);Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="AppendTimeout");
    }
    [Fact]public async Task MissingExplicitAuditConfigurationCannotGateStrategyRecordingCalls()
    {
        var services=new ServiceCollection();services.AddEsDailySnapshotAudit();await using var provider=services.BuildServiceProvider();
        var recorder=provider.GetRequiredService<IEsDailySnapshotDecisionSink>();Assert.IsType<EsDailyUnavailableAuditSink>(recorder);var s=Snapshot();Assert.True(recorder.RecordAsync(s,Result(s,EsDailyOperator.RegimeDiscovery),CancellationToken.None).IsCompletedSuccessfully);
        Assert.Equal(1,provider.GetRequiredService<IEsDailyAuditRecordingDiagnostics>().Status.Dropped);
    }
    [Fact]public async Task UncooperativeAppendStopsAdmissionAndCannotClaimJoinedShutdown()
    {
        var release=new TaskCompletionSource<EsDailyAuditAppendReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
        var sink=new EsDailyBoundedAuditSink((_,_)=>{Interlocked.Increment(ref calls);return release.Task;},Options with{AppendTimeout=TimeSpan.FromMilliseconds(50),AppendJoinTimeout=TimeSpan.FromMilliseconds(50),ShutdownTimeout=TimeSpan.FromMilliseconds(500)},Limits);
        try
        {
            await sink.StartAsync();await sink.RecordSnapshotAsync(Snapshot(),CancellationToken.None);await sink.WriterCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(sink.Status.Accepting);Assert.Equal(1,sink.Status.UnjoinedAppends);
            await sink.RecordSnapshotAsync(Snapshot(),CancellationToken.None);Assert.Equal(1,calls);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>sink.StopAsync());Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="ShutdownUnjoined");Assert.NotNull(sink.Status.ShutdownDeadlineUtc);
        }
        finally{release.TrySetResult(new(true,null,null));await sink.DisposeAsync();}
    }
    [Fact]public async Task ProfileOverrideDoesNotConstructOrStartNormalAuditDatabaseOwner()
    {
        var services=new ServiceCollection();var selected=new ProfileSink();services.AddSingleton<IEsDailySnapshotDecisionSink>(selected);services.AddEsDailySnapshotAudit();await using var provider=services.BuildServiceProvider();
        Assert.Same(selected,provider.GetRequiredService<IEsDailySnapshotDecisionSink>());
        foreach(var hosted in provider.GetServices<IHostedService>()){await hosted.StartAsync(CancellationToken.None);await hosted.StopAsync(CancellationToken.None);}
    }
}
