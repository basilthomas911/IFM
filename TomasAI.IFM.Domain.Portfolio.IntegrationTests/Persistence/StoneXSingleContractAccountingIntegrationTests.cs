using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

public sealed partial class StoneXQuantityLifecycleIntegrationTests
{
 [Fact]
 public async Task StoneX_OneContractProfile_ClearsOriginalPositionMtm_WithoutLegacyFallback()
 {
  StoneXFinancialTestSupport.DemandOwnedDatabase();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var token=timeout.Token;
  var date=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));while(date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)date=date.AddDays(1);
  var until=EsDailyQuantityModel.FlatByUtc(date,false);var clock=new Clock(until.AddHours(-6).AddMinutes(-12));
  // This count comes from genuine20k funding, not from forcing the main15-contract case to size1.
  var c=await StoneXFinancialTestSupport.CreateAsync(clock,until,20000m);Assert.Equal(1,c.Grant.Envelope.GrossContracts);
  var policies=StoneXQuantityLifecycleInputs.Prepare(c,until);
  var envelope=await StoneXQuantityLifecycleInputs.CreateAsync(c,policies,clock.RunId,Guid.NewGuid(),1,20000m,until,token);
  await using var run=await Runtime.StartAsync(c,clock,fixture,policies,token);
  await run.Refresh();Assert.True(run.Producer.TryPrepareEnvelope(envelope,out var opening,out var reason),reason);Assert.Equal(-1,opening!.Proposal!.SignedQuantity);
  Assert.Equal("Accepted",(await run.Actor.TryExecute(opening)).Outcome);await run.Drain();await run.Quote(5992.75m);await run.Refresh();Assert.Equal(1,await run.Reconcile());
  var cut=await run.Coverage();var actualOpen=Assert.Single(cut.Orders);var trade=actualOpen.Identity!.TradeId;
  Assert.Equal(5992.5m,Assert.Single(cut.Account.Positions).AveragePrice);
  await run.Quote(5994.5m);var markerSequence=clock.UtcNow.Ticks;
  await StoneXFinancialTestSupport.MarkAsync(c,actualOpen.Identity.OrderId,trade,-100m,markerSequence);
  Assert.Equal(-100m,await StoneXFinancialTestSupport.MarkAmountAsync(c,actualOpen.Identity.OrderId,trade));
  await run.Refresh();Assert.True(run.Producer.TryCreateClosing(opening.Proposal.DecisionId,EsDailyExecutionPolicy.MorningBear,2,5994.75m,out var closing));
  Assert.Equal("Accepted",(await run.Actor.TryExecute(closing!)).Outcome);await run.Drain();await run.Quote(5994.5m);await run.Refresh();Assert.Equal(1,await run.Reconcile());
  cut=await run.Coverage();Assert.Empty(cut.Account.Positions);Assert.Equal(19870.62m,cut.Account.CashBalance);
  Assert.Equal(0m,await StoneXFinancialTestSupport.MarkAmountAsync(c,actualOpen.Identity.OrderId,trade));
  var source=await new PortfolioFinancialStore(StoneXFinancialTestSupport.NewTransactions(clock)).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(c.Book.PortfolioId,closing!.Proposal!.IntentId);
  Assert.NotNull(source);var realization=Assert.Single(source.ProjectionFacts!.Items,f=>f.Request.TransactionKind==LedgerTransactionKind.RealizedPnl);
  Assert.Equal(new LedgerPositionRealization(actualOpen.Identity.OrderId,1,1),realization.Request.PositionRealization);
  Assert.Equal(0m,realization.RemainingUnrealized);Assert.Equal(markerSequence,realization.ValuationSourceSequence);
  var before=await StoneXFinancialTestSupport.BalanceAsync(c);Assert.Equal(cut.Account.CashBalance,Assert.Single(before.Accounts,a=>a.AccountId==101).Balance);
  Assert.Equal(0,await run.Reconcile());Assert.Equal(before.AvailableCash,(await StoneXFinancialTestSupport.BalanceAsync(c)).AvailableCash);
  await run.StopAsync();
  await File.WriteAllTextAsync(Path.Combine(run.Directory,"stonex-single-contract-accounting.json"),JsonSerializer.Serialize(new{Qualified=true,ProofScope="Funded one-contract StoneX profile, actual actor/broker/fill-accounting; no crash-recovery claim",c.Grant.GrantId,Quantity=1,InitialCash=20000m,FinalCash=cut.Account.CashBalance,OriginalMtmCleared=true,RecordedValuationWatermark=realization.ValuationSourceSequence,DuplicatePostingSuppressed=true}),token);
 }
}
