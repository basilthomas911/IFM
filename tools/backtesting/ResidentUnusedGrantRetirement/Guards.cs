using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace Ifm.ResidentUnusedGrantRetirement;

public sealed record UnusedGrantScope(Guid RunId,long Generation,Guid SourceEpoch,int PortfolioId,int FundId,int BookId,
 Guid GrantId,Guid OwnerGeneration,string Account,string Contract,string Lane,decimal ExpectedCash,
 long FinancialRevision,long BrokerOwnerEpoch,long BrokerCommitRevision,DateTime BusinessUtc);
public sealed record NoExposureCensus(decimal Cash,long Orders,long Positions,long Fills,long Proposals,long OtherPendingEncumbrances)
{public int ExecutionSourceEvents{get;init;}public long DurableMaterial{get;init;}}

public static class Guards
{
 public static void Scope(UnusedGrantScope s)
 {
  if(s.RunId==Guid.Empty||s.Generation<=0||s.SourceEpoch==Guid.Empty||s.PortfolioId<=0||s.FundId<=0||s.BookId<=0||
   s.GrantId==Guid.Empty||s.OwnerGeneration==Guid.Empty||string.IsNullOrWhiteSpace(s.Account)||!s.Lane.StartsWith("Emulator/",StringComparison.Ordinal)||!s.Lane.EndsWith("/ES/Daily",StringComparison.Ordinal)||
   s.Contract is not{Length:10}||!s.Contract.StartsWith("ES",StringComparison.Ordinal)||s.ExpectedCash<0||s.FinancialRevision<=0||
   s.BrokerOwnerEpoch<=0||s.BrokerCommitRevision<=0||s.BusinessUtc.Kind!=DateTimeKind.Utc)Fail("EXACT_SCOPE_REQUIRED");
 }
 public static void Grant(UnusedGrantScope s,EsDailyExecutionGrant actual,EsDailyExecutionGrant pinned)
 {
  Scope(s);
  if(actual.GrantId!=s.GrantId||actual.PortfolioId!=s.PortfolioId||actual.FundId!=s.FundId||actual.BookId!=s.BookId||
   actual.OwnerGeneration!=s.OwnerGeneration||actual.AccountAlias!=s.Account||actual.ExactContract!=s.Contract||actual.Lane!=s.Lane||
   FinancialCanonicalHash.Compute(actual)!=FinancialCanonicalHash.Compute(pinned))Fail("ACTUAL_PINNED_GRANT_REQUIRED");
 }
 public static void Coverage(UnusedGrantScope s,BrokerSubmissionRecovery c)
 {
  if(c.AccountAlias!=s.Account||c.OwnerEpoch!=s.BrokerOwnerEpoch||c.CommitRevision!=s.BrokerCommitRevision||
   !c.Account.Complete||c.Account.AccountAlias!=s.Account||c.Account.Currency!="USD"||c.Account.CashBalance!=s.ExpectedCash||
   c.Account.Generation!=c.BrokerGeneration||c.Account.SourceSequence!=c.CommitRevision||c.Account.Positions.Length!=0||
   c.Orders.Length!=0||c.Identities.Length!=0||c.Observations.Length!=0||c.Receipts.Length!=0)Fail("COMPLETE_EMPTY_BROKER_COVERAGE_REQUIRED");
 }
 public static void Economics(UnusedGrantScope s,BacktestingNormalFinancialSettings settings,EmulatorLedgerCheckpoint c)
 {
  if(settings.Account!=s.Account||settings.FuturesCashPolicy!=FuturesCashAccountingPolicy.IntradayEsVariationMargin||
   c.FuturesCashPolicy!=settings.FuturesCashPolicy||c.IntradayFuturesMarginPerContractUsd!=settings.IntradayFuturesMarginPerContractUsd||
   (c.ReplaySlippageTicks??0)!=settings.SlippageTicks||(c.ReplayBrokerResponseLatencyTicks??0)!=(settings.BrokerResponseLatency??TimeSpan.Zero).Ticks||
   c.CapitalPolicyVersion!=settings.CapitalPolicyVersion)Fail("EXACT_EXISTING_VARIATION_ECONOMICS_REQUIRED");
 }
 public static void Checkpoint(UnusedGrantScope s,EmulatorLedgerCheckpoint c)
 {
  if(c.IsolationScope!=$"backtesting/{s.RunId:N}/{s.Generation}"||c.AccountAlias!=s.Account||c.Cash!=s.ExpectedCash||
   c.SubmissionOwnerEpoch!=s.BrokerOwnerEpoch||c.CommitRevision!=s.BrokerCommitRevision||c.ReleasedSubmissionEpoch>=c.SubmissionOwnerEpoch||
   c.Orders.Length!=0||c.Operations.Length!=0||c.Positions.Length!=0||c.Observations.Length!=0||
   c.LatestQuotes is{Length:>0}||c.QuoteReceipts is{Length:>0}||c.MatchReceipts is{Length:>0}||
   c.PendingReplayOperations is{Length:>0}||c.SubmissionIdentities is{Length:>0}||
   c.Journal.Any(x=>x.Kind!="SubmissionRecoveryFence"))Fail("EXISTING_UNTRADED_CHECKPOINT_REQUIRED");
 }
 public static void Census(UnusedGrantScope s,NoExposureCensus c)
 {if(c.Cash!=s.ExpectedCash||c.Orders!=0||c.Positions!=0||c.Fills!=0||c.Proposals!=0||c.OtherPendingEncumbrances!=0||c.DurableMaterial!=0)Fail("EMPTY_DATABASE_AND_MATCHING_CASH_REQUIRED");}
 public static void ExecutionHistory(UnusedGrantScope s,IReadOnlyList<EsDailyTradeExecutionChangedEvent> events)
 {
  foreach(var e in events)
  {
   if(e.AggregateId!=EsDailyTradeExecutionCommandState.SourceStream(s.Lane)||e.OwnerGeneration!=Guid.Empty&&e.OwnerGeneration!=s.OwnerGeneration)
    Fail("ORIGINAL_EXECUTION_SOURCE_SCOPE_REQUIRED");
   if(e.Proposal is not null||e.Hold is not null||e.IntentId!=Guid.Empty||e.Transition is not(EsDailyExecutionTransition.RecoveryAdopted or EsDailyExecutionTransition.Armed or EsDailyExecutionTransition.ExposureAdopted))
    Fail("NO_EXECUTION_PROPOSAL_OR_CONSUMPTION_REQUIRED");
   if(e.Grant is{} g&&(g.GrantId!=s.GrantId||g.OwnerGeneration!=s.OwnerGeneration||g.AccountAlias!=s.Account||g.PortfolioId!=s.PortfolioId||g.FundId!=s.FundId||g.BookId!=s.BookId||g.ExactContract!=s.Contract))
    Fail("ORIGINAL_EXECUTION_GRANT_REQUIRED");
   if(e.Exposure is{} x&&(!x.CoverageComplete||x.SignedPosition!=0||x.TradeId!=0||x.PositionGeneration!=Guid.Empty||x.CoveredSubmissionIds.Length!=0||x.ConfirmedCash!=s.ExpectedCash||x.BrokerOwnerEpoch!=s.BrokerOwnerEpoch))
    Fail("COMPLETE_EMPTY_EXECUTION_EXPOSURE_REQUIRED");
  }
 }
 [System.Diagnostics.CodeAnalysis.DoesNotReturn]public static void Fail(string code)=>throw new InvalidDataException("UNUSED_GRANT."+code);
}
