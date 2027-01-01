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

/// <summary>Controlled five-operator inputs, real financial evaluator/actor/emulator and PostgreSQL.
/// No historical-source publication, strategy-exit parity or full crash-recovery claim.</summary>
[Collection("PortfolioFinancialDatabase")][Trait("Infrastructure","SelfContained")]
public sealed partial class StoneXQuantityLifecycleIntegrationTests(StoneXFinancialStoreFixture fixture):IClassFixture<StoneXFinancialStoreFixture>
{
 sealed class Clock(DateTime now):TimeProvider,IBacktestingEmulatorClock
 {
  public DateTime UtcNow{get;set;}=now;public Guid RunId{get;}=Guid.NewGuid();public long RunGeneration=>1;public string IsolationScope=>$"backtesting/{RunId:N}/1";
  public override DateTimeOffset GetUtcNow()=>new(UtcNow);
 }
 [Fact]
 public async Task StoneX_Postgres_PartialReduction_DurableAccounting_AndNewTradeAfterFlat()
 {
  StoneXFinancialTestSupport.DemandOwnedDatabase();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var token=timeout.Token;var watch=Stopwatch.StartNew();
  var date=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));while(date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)date=date.AddDays(1);
  var until=EsDailyQuantityModel.FlatByUtc(date,false);var clock=new Clock(until.AddHours(-6).AddMinutes(-12));
  var c=await StoneXFinancialTestSupport.CreateAsync(clock,until);var policies=StoneXQuantityLifecycleInputs.Prepare(c,until);var epoch=Guid.NewGuid();
  var initial=await StoneXQuantityLifecycleInputs.CreateAsync(c,policies,clock.RunId,epoch,1,250000,until,token);
  await using var run=await Runtime.StartAsync(c,clock,fixture,policies,token);var actor=run.Actor;var producer=run.Producer;var grant=c.Grant;var steps=new List<object>();
  await run.Refresh();Assert.True(producer.TryPrepareEnvelope(initial,out var opening,out var why),why);Assert.Equal(-15,opening!.Proposal!.SignedQuantity);
  var firstSubmission=await actor.TryExecute(opening);Assert.True(firstSubmission.Outcome=="Accepted",JsonSerializer.Serialize(firstSubmission));await run.Drain();await run.Quote(5992.75m);await run.Refresh();Assert.Equal(1,await run.Reconcile());
  var cut=await run.Coverage();var open=cut.Orders.Single(o=>!o.Request.IsClosing);var trade=open.Identity!.TradeId;var entry=cut.Account.Positions.Single().AveragePrice;Assert.Equal(5992.5m,entry);
  await run.Quote(6010.25m);var observedMark=cut.Account.Positions.Single().SignedQuantity*(6010.5m-entry)*50m;Assert.Equal(-13500m,observedMark);
  await StoneXFinancialTestSupport.MarkAsync(c,open.Identity.OrderId,trade,observedMark,clock.UtcNow.Ticks);
  var risk=new EsDailyBufferedPositionPolicy(grant.CapitalPolicy!);var equity=cut.Account.CashBalance+observedMark;
  Assert.Equal(0,risk.Observe(equity,15,false,1,clock.UtcNow,until));Assert.Equal(14,risk.PlannedRetained);Assert.Equal(1,risk.Observe(equity,15,false,2,clock.UtcNow,until));
  await run.Refresh();Assert.True(producer.TryCreateReduction(opening.Proposal.DecisionId,EsDailyExecutionPolicy.MorningBear,2,6010.5m,1,out var reduction));Assert.Equal("Accepted",(await actor.TryExecute(reduction!)).Outcome);
  await run.Drain();await run.Quote(6010.25m);await run.Refresh();Assert.Equal(1,await run.Reconcile());
  cut=await run.Coverage();Assert.Equal(-14,cut.Account.Positions.Single().SignedQuantity);Assert.Equal(entry,cut.Account.Positions.Single().AveragePrice);Assert.NotNull(actor.OpeningBlockReason);
  Assert.False(producer.TryPrepareEnvelope(initial,out _,out _));Assert.Equal(-12600m,await StoneXFinancialTestSupport.MarkAmountAsync(c,open.Identity.OrderId,trade));
  var reload=new EmulatorLedger(run.Scenario,clock,run.Disk).Snapshot();Assert.Equal(-14,reload.Positions.Single().SignedQuantity);Assert.Equal(entry,reload.Positions.Single().AveragePrice);await Check("PartialReduction14");
  Assert.True(producer.TryCreateClosing(opening.Proposal.DecisionId,EsDailyExecutionPolicy.MorningBear,3,6012.75m,out var closing));Assert.Equal("Accepted",(await actor.TryExecute(closing!)).Outcome);
  await run.Drain();await run.Quote(6012.5m);await run.Refresh();Assert.Equal(1,await run.Reconcile());await Check("FirstTradeFlatLoss");
  cut=await run.Coverage();Assert.Empty(cut.Account.Positions);Assert.Equal(234671.80m,cut.Account.CashBalance);Assert.Equal(0,await StoneXFinancialTestSupport.MarkAmountAsync(c,open.Identity.OrderId,trade));
  var operating=await c.Transactions.ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT operating_state FROM portfolio_financial.financial_authority WHERE portfolio_id=$1;",[c.Book.PortfolioId],ct));Assert.Equal("Active",operating);
  Assert.True((await StoneXFinancialTestSupport.BalanceAsync(c)).AvailableCash<0);Assert.Null(actor.OpeningBlockReason);
  clock.UtcNow=clock.UtcNow.AddSeconds(1);var second=await StoneXQuantityLifecycleInputs.CreateAsync(c,policies,clock.RunId,epoch,2,cut.Account.CashBalance,until,token);
  await run.Refresh();Assert.True(producer.TryPrepareEnvelope(second,out var next,out why),why);Assert.Equal(-14,next!.Proposal!.SignedQuantity);Assert.NotEqual(opening.Proposal.DecisionId,next.Proposal.DecisionId);
  Assert.Equal("Accepted",(await actor.TryExecute(next)).Outcome);await run.Drain();await run.Quote(5992.75m);await run.Refresh();Assert.Equal(1,await run.Reconcile());cut=await run.Coverage();
  var nextOpen=cut.Orders.Single(o=>o.Request.OperationId==next.Proposal.IntentId);Assert.NotEqual(trade,nextOpen.Identity!.TradeId);Assert.Equal(grant.GrantId,nextOpen.Identity.GrantId);Assert.Equal(run.OwnerEpoch,nextOpen.Identity.OwnerEpoch);await Check("NewTradeAfterFlat14");
  Assert.True(producer.TryCreateClosing(next.Proposal.DecisionId,EsDailyExecutionPolicy.MorningBear,5,5982.75m,out var last));Assert.Equal("Accepted",(await actor.TryExecute(last!)).Outcome);
  await run.Drain();await run.Quote(5982.5m);await run.Refresh();Assert.Equal(1,await run.Reconcile());Assert.Equal(0,await run.Reconcile());await Check("SecondTradeFlatProfit");
  cut=await run.Coverage();Assert.Empty(cut.Account.Positions);Assert.Equal(241260.48m,cut.Account.CashBalance);Assert.Equal(5,run.DurableSubmissionProofs);Assert.Equal(5,cut.Orders.Length);
  await run.StopAsync();var projection=await StoneXFinancialProjectionProof.RebuildAndVerifyAsync(c);
  var result=new{Contract="StoneX.PostgresQuantityLifecycle.v1",Qualified=true,ProofScope="Synthetic prepared policy/source inputs; real five operators and financial evaluator/actor/broker/SQL. Real buffered policy reduction explicitly driven by test; explicit financial test closes. Not automatic paper-owner monitoring, strategy exit, physical source publication or full crash-recovery proof.",runId=clock.RunId,grant.GrantId,grant.OwnerGeneration,run.OwnerEpoch,FinalCash=cut.Account.CashBalance,Steps=steps,Projection=projection,DurableActorSubmissionRecords=run.DurableSubmissionProofs,ElapsedMilliseconds=watch.Elapsed.TotalMilliseconds,DevelopmentStarted=false,FullCrashRecoveryQualified=false};
  await File.WriteAllTextAsync(Path.Combine(run.Directory,"stonex-postgres-lifecycle.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}),token);
  async Task Check(string phase){var current=await run.Coverage();var b=await StoneXFinancialTestSupport.BalanceAsync(c);Assert.Equal(current.Account.CashBalance,b.Accounts.Single(a=>a.AccountId==101).Balance);var source=await run.Store.LoadAsync(grant.Lane,token);Assert.Equal(actor.StateRevision,source.Revision);steps.Add(new{Phase=phase,Utc=clock.UtcNow,current.Account.CashBalance,Quantity=current.Account.Positions.Sum(p=>p.SignedQuantity),b.AvailableCash,SourceRevision=source.Revision});}
 }
}





