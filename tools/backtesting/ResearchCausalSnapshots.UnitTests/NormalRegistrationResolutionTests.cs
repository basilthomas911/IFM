using System.Reflection;
using System.Security.Cryptography;
using MessagePack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class NormalRegistrationResolutionTests
{
 public class BrokerProxy:DispatchProxy{public int EnvironmentReads;protected override object? Invoke(MethodInfo? method,object?[]? args){if(method?.Name=="get_Environment"){EnvironmentReads++;return TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Unknown;}throw new InvalidOperationException("Broker effects forbidden in registration component: "+method?.Name);}}
 sealed class Reader:IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>null;}
 sealed class Dispatcher:IEsDailySnapshotCommandDispatcher{public readonly List<EvaluateEsDailyStrategySnapshotCommand> Commands=[];public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);public async ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token){Commands.Add(command);if(Commands.Count==1){Entered.TrySetResult();await Release.Task.WaitAsync(token);}}}
 [Fact]public async Task Actual_normal_registration_resolves_price_hook_and_iti_to_same_worker_and_invokes_both()
 {
  var services=new ServiceCollection();var config=new ConfigurationManager();using var si=new Container();var method=typeof(CoreServiceRegistration).GetMethod("RegisterWorkflowServices",BindingFlags.NonPublic|BindingFlags.Static)!;method.Invoke(null,[services,config,NullLogger.Instance,null,si,false]);
  var calendar=new CmeFuturesMarketSessionCalendar();services.AddSingleton<IMarketSessionCalendar>(calendar);services.AddSingleton<IConfiguration>(config);var dispatcher=new Dispatcher();services.AddSingleton<IEsDailySnapshotCommandDispatcher>(dispatcher);services.AddSingleton<IEsDailySnapshotSourceViewReader>(new Reader());
  // Genuine financial intake is constructed but never hosted. Its explicitly non-executable broker fixture permits only the environment read; no database, actor, WAL or broker action may occur.
  var broker=DispatchProxy.Create<ITradeBroker,BrokerProxy>();var queuePath=Path.Combine(Path.GetTempPath(),"ifm-registration-no-io-"+Guid.NewGuid().ToString("N"));var queue=new EsDailyNativeInputQueue(queuePath,allowLiveRecovery:false);await using var financial=new EsDailyNativeIntake(queue,null!,null!,null!,null!,broker,null!,null!,TimeProvider.System,NullLogger<EsDailyNativeIntake>.Instance,calendar);services.AddSingleton(financial);
  await using var provider=services.BuildServiceProvider();var shared=provider.GetRequiredService<EsDailySerializedSnapshotIngress>();Assert.Same(shared,provider.GetRequiredService<IEsDailySnapshotIngress>());await shared.StartAsync(default);
  var ns=checked((DateTime.UtcNow.Ticks-DateTime.UnixEpoch.Ticks)*100+29);var at=DateTime.UnixEpoch.AddTicks(ns/100);var date=DateOnly.FromDateTime(at);var epoch=Guid.NewGuid();var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,183748,epoch,112351,1,at,at);var source=new GenerateFuturesItiSignalCommand("ES20241220",date,TimeFrameType.Daily,at,6086.25,0){SourceCursor=cursor,CommandId=EsDailyNativeCommandFactory.SourceIdentity("ES20241220",date,cursor),InputsFrozen=true,StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,MorningObservation=new(){SourceId=Guid.NewGuid(),EventTimestampNanoseconds=ns,Size=1,TradeUsable=true,ContractVerified=true}};
  var frame=new EsDailySourceFrame(51,ns,6086.25m,1,new()){OriginalSourceOrdinal=112351};var wave=new EsDailyWaveCheckpoint{Direction=1,DcOrdinal=50,DcSourceTuple=new(111724,ns-100,6083.75m),SourceFactsCompleteSinceDc=true,First25Crossing=new(112351,ns,6086.25m)};var facts=new EsDailyRetainedSourceFacts(epoch,frame,wave,null,null,null,ns);var observation=EsDailyNativeMilestonePublication.Extract(facts,true,true)!;provider.GetRequiredService<EsDailyFactOnlyNativeMemory>().Publish(new(facts,source.ContractId,date,Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(source))),null,null,"RegistrationComponent",new('a',64),true,MilestoneObservation:observation));
  var ordered=provider.GetRequiredService<IEsDailyOrderedSourceConsumer>();Assert.IsType<EsDailyCompositeOrderedSourceConsumer>(ordered);await ordered.ConsumeAsync([source],default).AsTask().WaitAsync(TimeSpan.FromSeconds(2));await dispatcher.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));Assert.Equal(4,dispatcher.Commands.Count);Assert.False(dispatcher.Release.Task.IsCompleted);Assert.Equal(observation.TriggerId,dispatcher.Commands[0].Snapshot.Identity.OriginalTriggerId);Assert.True(((BrokerProxy)(object)broker).EnvironmentReads>0);Assert.Equal(0,provider.GetRequiredService<EsDailyFactOnlyNativeIntake>().SourceFailures);
  var completion=new FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=source.CommandId,EntityId=new(source.ContractId,date,TimeFrameType.Daily),SourceCursor=cursor,ReceivedOn=at,CreatedOn=at,EventSource="RegistrationComponent",StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,FuturesItiSignal=new(){ContractId=source.ContractId,ValueDate=date,TimePeriod=TimeFrameType.Daily,IntrinsicTime=at,IntrinsicPrice=source.FuturesPrice}};
  Assert.Equal("Queued",(await provider.GetRequiredService<IEsDailyLiveCompletionIngress>().ReceiveAsync(completion)).Disposition);Assert.Equal(2,shared.Dispatcher.Status.OwnedBatches);dispatcher.Release.TrySetResult();await shared.Dispatcher.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(8,dispatcher.Commands.Count);Assert.Equal(completion.CommandId,dispatcher.Commands[4].Snapshot.Identity.OriginalTriggerId);Assert.Equal(ns.ToString(),dispatcher.Commands[4].Snapshot.ObservationCut.Value!.ExchangeEventNs.Value!.ExactText);Assert.Equal(2,shared.Dispatcher.Status.Completed);Assert.False(Directory.Exists(queuePath));await shared.StopAsync(default);
 }
}

