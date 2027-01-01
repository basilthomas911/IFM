using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.SequenceIdDb;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.SequenceId.Postgres;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Identity;
namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;
public sealed partial class StoneXQuantityLifecycleIntegrationTests
{
 sealed class Runtime:IAsyncDisposable
 {
  internal EsDailyTradeExecutionCommandActor Actor=null!;internal EsDailyExecutionCommandProducer Producer=null!;
  internal EsDailyExecutionEventStore Store=null!;internal FileEmulatorLedgerStore Disk=null!;internal EmulatorScenario Scenario=null!;
  internal string Directory="";internal long OwnerEpoch;internal int DurableSubmissionProofs;
  readonly CancellationTokenSource stop=new();Task writer=Task.CompletedTask;EsDailyExecutionSourceBuffer sources=null!;PostgresSequenceIdGenerator? generator;
  TomasAI.IFM.Application.Storage.EventSourceDb.IEventSourceActorDbReadContext StoreReads=null!;StoneXFinancialTestContext c=null!;Clock clock=null!;ITradeBroker broker=null!;EsDailyExecutionHostPermit permit=new();EsDailyFillAccounting accounting=null!;CancellationToken token;long quotes;bool stopped;
  internal static async Task<Runtime> StartAsync(StoneXFinancialTestContext c,Clock clock,StoneXFinancialStoreFixture fixture,EsDailyPublishedPortfolioRiskPolicy[] policies,CancellationToken token)
  {
   var r=new Runtime{c=c,clock=clock,token=token,StoreReads=fixture.EventSourceDb};var grant=c.Grant;
   r.Directory=Environment.GetEnvironmentVariable("IFM_STONEX_EVIDENCE_ROOT")??throw new InvalidOperationException("Explicit owned evidence directory required.");System.IO.Directory.CreateDirectory(r.Directory);
   r.Disk=new(Path.Combine(r.Directory,$"stonex-{clock.RunId:N}.ledger.json"));r.Scenario=EmulatorScenario.StoneXPaper(grant.AccountAlias,grant.InitialAccountCash,clock.IsolationScope);
   var ledger=new EmulatorLedger(r.Scenario,clock,r.Disk);r.broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),timeProvider:clock);
   var recoveryRequest=new BrokerSubmissionRecoveryRequest(grant.AccountAlias,0,0,10000);var owned=await r.broker.CaptureSubmissionRecoveryAsync(recoveryRequest,token);Assert.Empty(owned.Account.Positions);Assert.Empty(owned.Orders);r.OwnerEpoch=owned.OwnerEpoch;
   r.Store=new(fixture.EventSourceDb,c.Transactions);r.sources=new(64);r.writer=r.sources.RunWriterAsync((events,ct)=>r.Store.CommitAsync(grant.Lane,events,static(_,_)=>Task.CompletedTask,ct),r.stop.Token);
   var logger=Substitute.For<ILogger<DbProvider>>();var settings=new DbConnectionSettings().Add(SequenceIdDbContext.SequenceIdDbConnection,Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!,"System.Data.Postgres");
   await new SequenceIdSchemaDb(settings,logger).CreateAllAsync();var factory=Substitute.For<IDbContextFactory>();var sequenceDb=new SequenceIdDbContext(settings,factory,logger);factory.SequenceIdDb.Returns(sequenceDb);r.generator=new(sequenceDb);var ids=new SequenceIdApi(r.generator);
   var pools=new[]{ids.GetOrCreatePool($"StoneX/{clock.RunId:N}/open",SequenceName.Trade_OrderId,new(4,50)),ids.GetOrCreatePool($"StoneX/{clock.RunId:N}/close",SequenceName.Trade_OrderId,new(4,50)),ids.GetOrCreatePool($"StoneX/{clock.RunId:N}/trade",SequenceName.Trade_TradeId,new(4,50))};foreach(var p in pools)await p.ReplenishAsync(token);
   var context=Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();context.ActorId.Returns(new ActorMailboxId(ActorType.Command,EsDailyTradeExecutionCommandActor.ActorName));
   var boot=new ActorSystemBootstrap();boot.RequireCoordinatedStartup();boot.Complete();await boot.ActivateAsync(token);
   r.Actor=new(context,r.broker,pools[0],pools[1],pools[2],r.sources,new(true,grant.Lane,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(5)){DispatchSoftDeadline=TimeSpan.FromSeconds(2),OwnerStallDeadline=TimeSpan.FromSeconds(10)},r.permit,boot,new EsDailyPortfolioRiskEvaluator(grant.GrantId,grant.OwnerGeneration,grant.PolicyHash,policies),NullLogger<EsDailyTradeExecutionCommandActor>.Instance,clock);
   await ((ICommandActor<EsDailyTradeExecutionCommandActor>)r.Actor).OnStartup(context);r.Producer=new(r.permit,clock);r.accounting=new(c.Transactions,new FinancialIdentityAllocator(ids),clock,new(FuturesCashAccountingPolicy.IntradayEsVariationMargin));
   r.Control(new PrepareEsDailyExecutionGrantCommand{CommandId=Guid.NewGuid(),EntityId=new(grant.Lane),OwnerGeneration=grant.OwnerGeneration,Subject=new(ActorType.Command,PrepareEsDailyExecutionGrantCommand.Actor,PrepareEsDailyExecutionGrantCommand.Verb,grant.Lane),Grant=grant});await r.Drain();
   var recovered=EsDailyBrokerRecoveryNormalizer.Normalize(grant,owned,recoveryRequest.RecoveryOperationId);
   r.Control(new AdoptEsDailySubmissionRecoveryCommand{CommandId=Guid.NewGuid(),EntityId=new(grant.Lane),OwnerGeneration=grant.OwnerGeneration,Subject=new(ActorType.Command,ArmEsDailyExecutionCommand.Actor,AdoptEsDailySubmissionRecoveryCommand.Verb,grant.Lane),Evidence=recovered});await r.Drain();
   r.Control(new ArmEsDailyExecutionCommand{CommandId=Guid.NewGuid(),EntityId=new(grant.Lane),OwnerGeneration=grant.OwnerGeneration,Subject=new(ActorType.Command,ArmEsDailyExecutionCommand.Actor,ArmEsDailyExecutionCommand.Verb,grant.Lane),Grant=grant,BrokerOwnerEpoch=r.OwnerEpoch,RecoveryCommitRevision=owned.CommitRevision});
   await r.Drain();return r;
  }
  void Control(IEsDailyExecutionCommand cmd){var result=Actor.ApplyPreparedControl(cmd,permit);Assert.True(result.Success,result.ErrorMessage);}
  internal async Task Drain(){await sources.WaitForDurableAsync(Actor.StateRevision,token);var cut=await Coverage();foreach(var order in cut.Orders){var reserved=await EsDailyExecutionEventStore.FindReservationAsync(StoreReads!,c.Grant.Lane,Guid.Empty,order.Request.OperationId,token);Assert.NotNull(reserved);Assert.True(reserved!.EventId>0);Assert.Equal(order.Request.OperationId,reserved.Proposal!.IntentId);Assert.Equal(order.Identity!.OrderId,reserved.Hold!.OrderId);Assert.Equal(order.Identity.TradeId,reserved.Hold.TradeId);var outcome=await EsDailyExecutionEventStore.ReadOutcomeAsync(StoreReads!,c.Grant.Lane,reserved,token);Assert.NotNull(outcome);Assert.True(outcome!.EventId>0);Assert.Equal(EsDailyExecutionTransition.Accepted,outcome.Transition);}DurableSubmissionProofs=cut.Orders.Length;}
  internal async Task<BrokerSubmissionRecovery> Coverage()=>await broker.ReadSubmissionCoverageAsync(OwnerEpoch,10000,token);
  internal async Task<BrokerSubmissionRecovery> Refresh(){clock.UtcNow=clock.UtcNow.AddTicks(1);var cut=await Coverage();var e=EsDailyBrokerRecoveryNormalizer.CurrentExposure(c.Grant,cut,OwnerEpoch);Control(new AdoptEsDailyExposureEvidenceCommand{CommandId=Guid.NewGuid(),EntityId=new(c.Grant.Lane),OwnerGeneration=c.Grant.OwnerGeneration,Subject=new(ActorType.Command,ArmEsDailyExecutionCommand.Actor,AdoptEsDailyExposureEvidenceCommand.Verb,c.Grant.Lane),Evidence=e});await Drain();Producer.Publish(c.Grant,e,permit);return cut;}
  internal async Task Quote(decimal bid){clock.UtcNow=clock.UtcNow.AddMilliseconds(1);await broker.PublishMarketQuoteAsync(new(c.Grant.ExactContract,bid,bid+.25m,100,100,clock.UtcNow,1,++quotes,clock.IsolationScope+"/Databento/GLBX.MDP3/controlled-financial"),token);}
  internal async Task<int> Reconcile(){var cut=await Coverage();return await Task.Run(()=>accounting.ReconcileAsync(c.Grant,cut,token),token);}
  internal async Task StopAsync(){if(stopped)return;await Drain();await Actor.DisposeAsync();stop.Cancel();try{await writer;}catch(OperationCanceledException){}stopped=true;}
  public async ValueTask DisposeAsync(){await StopAsync();generator?.Dispose();Disk.Dispose();stop.Dispose();}
 }
}






