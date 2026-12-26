using System.Reflection;
using Ifm.SnapshotFinancialComposition;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
public sealed class FinancialInitialAccountObservationTests
{
 public class Supervisor:DispatchProxy
 {
  public IJSActorProducer Producer=null!;
  protected override object? Invoke(MethodInfo? method,object?[]? args)=>method?.Name switch
  {"get_IsReady"=>true,"GetJSProducer"=>Producer,_=>throw new InvalidOperationException("No actor or external service may start in this component: "+method?.Name)};
 }
 sealed class Producer:IJSActorProducer
 {
  public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
  public object? ActualEvent;public int Calls;
  public ValueTask SendAsync<TEvent,TEntityId>(ActorSubject subject,TEvent value)where TEvent:class,IEvent<TEntityId>where TEntityId:IActorEntityId=>SendAsync<TEvent,TEntityId>(subject,value,default);
  public ValueTask SendAsync<TEvent,TEntityId>(ActorSubject subject,TEvent value,CancellationToken token)where TEvent:class,IEvent<TEntityId>where TEntityId:IActorEntityId
  {ActualEvent=value;Calls++;Entered.TrySetResult();return new(Release.Task.WaitAsync(token));}
  public bool IsRunning=>true;public ValueTask StartAsync(ActorMailboxId mailbox)=>ValueTask.CompletedTask;public ValueTask StopAsync()=>ValueTask.CompletedTask;
 }
 [Fact] public async Task Genuine_initial_snapshot_needs_refresh_and_only_ordinary_bridge_publication_completes_its_receipt()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();using var observations=new SnapshotFinancialBrokerObservationContext(f.Clock,f.Work,"ControlledAccount",64);
  var frame=f.Work.BeginFrame(1);using(f.Work.EnterRoot(frame))
  {
   var emulatorClock=new SnapshotFinancialEmulatorClock(f.Clock,f.Run,7,f.Generation);
   var scenario=new EmulatorScenario("ControlledAccount","USD",100000m,1m,TimeSpan.FromSeconds(5),IsolationScope:emulatorClock.IsolationScope,RequirePublishedMarketQuotes:true,FuturesCashPolicy:EmulatorFuturesCashPolicies.IntradayEsVariationMargin,IntradayFuturesMarginPerContractUsd:50000m);
   var ledger=new EmulatorLedger(scenario,emulatorClock,new InMemoryEmulatorLedgerStore(),observations);
   var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),NullLogger.Instance,f.Clock,replayObservationContext:observations);
   var initial=await broker.ResynchronizeAccountAsync();Assert.True(initial.Complete);Assert.Equal(0,initial.SourceSequence);
   var failure=Assert.Throws<InvalidOperationException>(()=>observations.EnterAccountSnapshot(initial.Generation,initial.SourceSequence));Assert.Equal("REPLAY.BROKER_ACCOUNT_SNAPSHOT_NOT_ADMITTED",failure.Message);
   observations.RequestAccountRefresh(initial.Generation,initial.SourceSequence);
   var producer=new Producer();var supervisor=DispatchProxy.Create<IActorSupervisor,Supervisor>();((Supervisor)(object)supervisor).Producer=producer;
   await using var bridge=new BrokerAccountObservationBridge(broker,supervisor,NullLogger<BrokerAccountObservationBridge>.Instance);
   await bridge.StartAsync();await producer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
   Assert.False(bridge.IsHealthy);Assert.Equal(0,bridge.ConfirmedSnapshots);Assert.Equal(1,observations.Inspect().UnsettledAccounts);
   producer.Release.SetResult();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(2));while(!bridge.IsHealthy)await Task.Delay(5,deadline.Token);
   Assert.Equal(1,producer.Calls);Assert.Equal(1,bridge.ConfirmedSnapshots);Assert.Equal(0,observations.Inspect().UnsettledAccounts);Assert.Null(bridge.LastFailure);
   var after=await broker.GetAccountSnapshotAsync();Assert.Equal(initial.SourceSequence,after.SourceSequence);Assert.Equal(initial.CashBalance,after.CashBalance);Assert.Empty(after.Positions);
   await bridge.StopAsync();await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
}

