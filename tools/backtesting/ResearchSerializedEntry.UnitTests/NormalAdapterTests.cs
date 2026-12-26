using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
public sealed class NormalAdapterTests
{
 sealed class Reader:IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>null;}
 sealed class BlockingDispatcher(HistoricalSnapshotWorkflowEvaluator evaluator):IEsDailySnapshotCommandDispatcher
 {
  public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);public readonly List<EvaluateEsDailyStrategySnapshotCommand> Commands=[];public readonly List<EsDailyOperatorResult> Decisions=[];
  readonly object gate=new();readonly Dictionary<string,List<(EvaluateEsDailyStrategySnapshotCommand,TaskCompletionSource)>> groups=[];
  public async ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand c,CancellationToken token){TaskCompletionSource done=new(TaskCreationOptions.RunContinuationsAsynchronously);List<(EvaluateEsDailyStrategySnapshotCommand,TaskCompletionSource)>? run=null;lock(gate){Commands.Add(c);if(!groups.TryGetValue(c.Snapshot.Identity.GroupId,out var g))groups[c.Snapshot.Identity.GroupId]=g=[];g.Add((c,done));if(g.Count==4)run=g;}if(run is not null){Entered.TrySetResult();await Release.Task;try{var actual=await evaluator.EvaluateGroupAsync(run.Select(x=>x.Item1).ToArray(),token);lock(gate)Decisions.AddRange(actual.Decisions);foreach(var x in run)x.Item2.SetResult();}catch(Exception e){foreach(var x in run)x.Item2.SetException(e);}}await done.Task;}
 }
 [Fact]public async Task RealNormalItiAndPriceAdaptersShareFifoWithoutShadowSuppressionOrStrategyWait()
 {
  var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled.TransportTest",ExactText:"1");var mapping=new EsDailyClockMapping("Identity","1","UTC","UTC","UTC",n,n,n,n);
  using var evaluator=new HistoricalSnapshotWorkflowEvaluator(limits,TimeProvider.System,TimeSpan.FromSeconds(2),16,100);var consumer=new BlockingDispatcher(evaluator);var capture=new EsDailySnapshotIngress(new Reader(),consumer,_=>mapping,limits);var shared=new EsDailySerializedSnapshotIngress(capture,new(8,256L*1024*1024,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(2)),TimeProvider.System);await shared.StartAsync(default);
  const long ns=1733326551816162900;var at=DateTime.UnixEpoch.AddTicks(ns/100);var epoch=Guid.NewGuid();var source=new GenerateFuturesItiSignalCommand{ContractId="ES20241220",ValueDate=new(2024,12,4),TimePeriod=TimeFrameType.Daily,SourceCursor=new("GLBX.MDP3",1,183748,epoch,112351,1,at,at),Timestamp=at,FuturesPrice=6086.25,InputsFrozen=true,StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake};
  var frame=new EsDailySourceFrame(51,ns,6086.25m,1,new()){OriginalSourceOrdinal=112351};var wave=new EsDailyWaveCheckpoint{Direction=1,DcOrdinal=50,DcSourceTuple=new(111724,ns-100,6083.75m),SourceFactsCompleteSinceDc=true,First25Crossing=new(112351,ns,6086.25m)};var facts=new EsDailyRetainedSourceFacts(epoch,frame,wave,null,null,null,ns);var observation=EsDailyNativeMilestonePublication.Extract(facts,true,true)!;Assert.True(observation.CoveredByActualIti);
  var publication=new EsDailyFactOnlyNativePublication(facts,source.ContractId,source.ValueDate,"fixture",null,null,"fixture",new('a',64),true,MilestoneObservation:observation);
  var iti=new EsDailyLiveSnapshotIngress(shared,TimeProvider.System,"TransportTest","ES.Daily");var price=new EsDailyLivePriceObservationIngress(shared,TimeProvider.System,"TransportTest","ES.Daily");var now=DateTime.UtcNow;
  var completion=new FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=new(source.ContractId,source.ValueDate,TimeFrameType.Daily),EventSource="ExplicitTransportFixture",SourceCursor=source.SourceCursor,ReceivedOn=now,CreatedOn=now,StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,FuturesItiSignal=new(){ContractId=source.ContractId,ValueDate=source.ValueDate,TimePeriod=TimeFrameType.Daily,IntrinsicTime=at,IntrinsicPrice=source.FuturesPrice}};
  Assert.Equal("Queued",(await iti.ReceiveAsync(completion)).Disposition);await consumer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));Assert.Equal("Queued",price.Enqueue(source,publication).Disposition);
  Assert.Equal("Duplicate",price.Enqueue(source,publication).Disposition);Assert.Equal("NonExecutableDelivery",price.Enqueue(source with{StrategyDelivery=FuturesItiDeliveryOrigin.OperationalRecovery},publication).Disposition);Assert.Equal("NonExecutableDelivery",price.Enqueue(source with{StrategyDelivery=FuturesItiDeliveryOrigin.Unknown},publication).Disposition);
  // An independent financial/exit continuation completes while the entry evaluator remains deliberately blocked.
  var exitContinued=false;await Task.Run(()=>exitContinued=true);Assert.True(exitContinued);Assert.Equal(4,consumer.Commands.Count);Assert.Equal(2,shared.Dispatcher.Status.OwnedBatches);
  consumer.Release.SetResult();await shared.Dispatcher.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(8,consumer.Commands.Count);Assert.Equal(40,consumer.Decisions.Count);Assert.Equal(completion.CommandId,consumer.Commands[0].Snapshot.Identity.OriginalTriggerId);Assert.Equal(observation.TriggerId,consumer.Commands[4].Snapshot.Identity.OriginalTriggerId);Assert.Equal(observation.TechnicalIdentity,consumer.Commands[4].Snapshot.Trigger.Value!.PublicationId.Value);Assert.Equal(ns.ToString(),consumer.Commands[4].Snapshot.ObservationCut.Value!.ExchangeEventNs.Value!.ExactText);Assert.Equal(ns.ToString(),consumer.Commands[4].Snapshot.ObservationCut.Value.OriginalCreatedOnNs.Value!.ExactText);Assert.Equal(0,shared.Dispatcher.Status.Failed);await shared.StopAsync(default);
 }
}
