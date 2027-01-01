using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Shared.Events;
using Xunit;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;
namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

public sealed class StoneXFinancialStoreFixture
{
 public StoneXFinancialStoreFixture(){StoneXFinancialTestSupport.DemandOwnedDatabase();Inner=new();StoneXFinancialTestSupport.NewTransactions().ExecuteAsync((db,ct)=>db.ExecuteAsync(TomasAI.IFM.Application.Storage.PortfolioDb.Schema.PortfolioSchemaDb.CreateStatement,[],ct)).GetAwaiter().GetResult();}
 public PortfolioEventStoreFixture Inner{get;}
 public EventSourceActorDbContext EventSourceDb=>Inner.EventSourceDb;
}
internal sealed record StoneXFinancialTestContext(FinancialBookConfiguration Book,Dictionary<LedgerTransactionKind,LedgerPostingRule> Rules,
 EsDailyExecutionGrant Grant,PostgresEventTransaction Transactions,TimeProvider Clock,LedgerAccountDefinition[] InitialAccounts,LedgerPostingRule[] InitialRules)
{ internal long Revision=>2; }

internal static class StoneXFinancialTestSupport
{
 internal static void DemandOwnedDatabase()
 {
  var source=Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION");
  var named=Environment.GetEnvironmentVariable("IFM_STONEX_POSTGRES_TEST_CONNECTION");
  if(string.IsNullOrWhiteSpace(source)||string.IsNullOrWhiteSpace(named))throw new InvalidOperationException("Explicit isolated StoneX PostgreSQL connections required.");
  var c=new NpgsqlConnectionStringBuilder(source);
  if(!OwnedPortfolioTestDatabase.IsOwned(c)||c.ConnectionString!=new NpgsqlConnectionStringBuilder(named).ConnectionString)
   throw new InvalidOperationException("StoneX qualification requires the root-owned loopback test database.");
 }
 internal static PostgresEventTransaction NewTransactions(TimeProvider? clock=null)
 {
  DemandOwnedDatabase();return new(new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,
   Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!,"System.Data.Postgres"),timeProvider:clock);
 }
 internal static async Task<StoneXFinancialTestContext> CreateAsync(TimeProvider clock,DateTime until,decimal initialCash=250000m)
 {
  DemandOwnedDatabase();var tx=NewTransactions(clock);var now=clock.GetUtcNow().UtcDateTime;var quantity=(int)Math.Min(15,decimal.Floor(initialCash/16529.38m));
  if(quantity<1)throw new ArgumentException("Insufficient explicitly funded StoneX fixture cash.",nameof(initialCash));
  var id=Random.Shared.Next(100000,1000000000);
  var fund=new FinancialFundAuthority{FundId=id+1,CanSpend=true,PortfolioStreamVersion=1,FundStreamVersion=1,PolicyStreamVersion=1,Reference=new(){PolicyId=id+2,AuthorityEpoch=1,ValidUntilUtc=until.AddDays(1)}};
  var deployments=Enum.GetValues<EsDailyStrategyKind>().Select(k=>new FinancialDeploymentAuthority(fund.Reference with{DeploymentKey=EsDailyPolicyIds.ExecutionDeployment(k)},[],100000m)).ToArray();
  var book=new FinancialBookConfiguration{BookId=id,PortfolioId=id,AccountingEntityId=Guid.NewGuid(),ExecutionAccountReference="IFM-STONEX-TEST-"+Guid.NewGuid().ToString("N"),Environment="Emulator",AuthorityEpoch=1,MigrationQualified=true,Funds=[fund with{Deployments=deployments}]};
  var vector=Envelope(book,quantity);
  book=book with{Funds=[book.Funds[0] with{Limits=vector.Exposures.Where(e=>e.ScopeKind!=CapacityScopeKind.Deployment).Select(Limit).ToArray(),Deployments=deployments.Select(d=>d with{Limits=vector.Exposures.Where(e=>e.ScopeKind==CapacityScopeKind.Deployment&&e.ScopeKey==FinancialScopeKeys.Deployment(d.Reference.DeploymentKey)).Select(Limit).ToArray()}).ToArray()}]};
  var accounts=new[]{new LedgerAccountDefinition(101,1,"Cash",PostingSide.Debit,true,"cash"),new(102,1,"Equity",PostingSide.Credit,true,"equity"),new(103,1,"Expense",PostingSide.Debit,true,"expense"),new(104,1,"Valuation asset",PostingSide.Debit,true,""),new(105,1,"Unrealized PnL",PostingSide.Credit,true,""),new(106,1,"Realized PnL",PostingSide.Credit,true,"")}.Select(x=>x with{ContentHash=FinancialCanonicalHash.Compute(x)}).ToArray();
  var rules=Enum.GetValues<LedgerTransactionKind>().Where(k=>k!=LedgerTransactionKind.Undefined).ToDictionary(k=>k,RuleFor);
  await tx.ExecuteAsync(async(db,ct)=>{
   foreach(var stream in new[]{$"Portfolio.{id}",$"PortfolioFinancialPolicy.{id}.{id+2}",$"PortfolioFund.{id}.{id+1}"})
   {var command=Guid.NewGuid();await db.AppendAsync(new EnlistedEventAppend(stream,command,new PortfolioCreatedEvent(Guid.NewGuid(),command,1,now,"StoneXQualification",new()),0),ct);}
   return true;
  });
  await new PortfolioFinancialSchema(tx).InitializeAsync();
  await new PortfolioFinancialStore(tx).CreateBookAsync(book,accounts,rules.Values.ToArray(),new(2020,1,1),new(2099,12,31));
  var deposit=Request(book,LedgerTransactionKind.DepositConfirmed,initialCash,0);
  deposit=deposit with{RequestedAtUtc=now,ExpiresAtUtc=until,Body=deposit.Body with{AccountingDate=DateOnly.FromDateTime(now),ValueDate=DateOnly.FromDateTime(now),PostingRule=Ref(rules[LedgerTransactionKind.DepositConfirmed])}};
  deposit=deposit with{InputSha256=FinancialCanonicalHash.Request(deposit)};
  await new GeneralLedgerStore(tx,timeProvider:clock).PostAsync(deposit,[new(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),deposit.Body)],(a,r,p,o,v)=>LedgerPostingModel.Calculate(a,r,p,o,v),i=>deposit.Complete(i));
  var envelope=Envelope(book,quantity);var operation=Guid.NewGuid();var entity=new FinancialExecutionId(book.PortfolioId,operation);
  var issue=new IssueEsDailyStandingGrantCommand{CommandId=operation,OperationId=operation,PortfolioId=book.PortfolioId,EntityId=entity,
   Subject=new(ActorType.Command,IssueEsDailyStandingGrantCommand.Actor,IssueEsDailyStandingGrantCommand.Verb,entity.Format()),CorrelationId=Guid.NewGuid(),CausationId=Guid.NewGuid(),RequestedAtUtc=now,ExpiresAtUtc=until,ExpectedFinancialRevision=1,
   Access=new("StoneXQualification",["PortfolioAdministrator"]),Body=new(){GrantId=Guid.NewGuid(),BookId=book.BookId,FundId=book.Funds[0].FundId,OwnerGeneration=Guid.NewGuid(),AccountAlias=book.ExecutionAccountReference,ExactContract="ES20270319",PolicyHash=new('a',64),ValidUntilUtc=until,MaximumConsumedIntents=1000,Envelope=envelope,Authority=book.Funds[0].Reference,InitialAccountCash=initialCash,DeploymentAuthorities=book.Funds[0].Deployments.Select(d=>d.Reference).ToArray(),CapitalPolicy=new()}};
  issue=issue with{InputSha256=FinancialCanonicalHash.Request(issue)};
  var grant=(await new EsDailyStandingGrantStore(tx).IssueAsync(issue,envelope)).ToCommittedGrant();
  Assert.Equal(quantity*16529.38m,CapacityAdmissionModel.Funding(grant.Envelope));Assert.Equal(quantity,grant.Envelope.GrossContracts);
  return new(book,rules,grant,tx,clock,accounts,rules.Values.ToArray());
 }
 static CapacityLimit Limit(CapacityExposure e)=>new(e.ScopeKind,e.ScopeKey,e.Measure,e.Unit,e.Measure switch{CapacityMeasure.PositionSlots=>1m,CapacityMeasure.GrossContracts=>15m,_=>10000000m});
 internal static CapacityRequirements Envelope(FinancialBookConfiguration book,int quantity=15)
 {
  var values=new[]{(CapacityMeasure.SettlementCash,CapacityUnit.Usd,quantity*16529.38m),(CapacityMeasure.LossCharge,CapacityUnit.Usd,100000m),(CapacityMeasure.Margin,CapacityUnit.Usd,quantity*1450m),(CapacityMeasure.GrossNotional,CapacityUnit.Usd,10000000m),(CapacityMeasure.PositionSlots,CapacityUnit.Positions,1m),(CapacityMeasure.GrossContracts,CapacityUnit.Contracts,(decimal)quantity)};
  var scopes=new List<(CapacityScopeKind Kind,string Key)>{(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(book.PortfolioId)),(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(book.Funds[0].FundId))};
  scopes.AddRange(book.Funds[0].Deployments.Select(d=>(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(d.Reference.DeploymentKey))));
  var exposures=scopes.SelectMany(s=>values.Where(v=>s.Kind!=CapacityScopeKind.Portfolio||v.Item1!=CapacityMeasure.GrossContracts).Select(v=>new CapacityExposure{ScopeKind=s.Kind,ScopeKey=s.Key,Measure=v.Item1,Unit=v.Item2,Amount=v.Item3,MethodVersion=1})).ToList();
  var underlying=FinancialScopeKeys.Underlying("ES","CME","USD");
  exposures.AddRange(new[]{(CapacityMeasure.Delta,CapacityUnit.NormalizedDelta,50m*quantity),(CapacityMeasure.Gamma,CapacityUnit.NormalizedGamma,0m),(CapacityMeasure.Vega,CapacityUnit.NormalizedVega,0m)}.Select(v=>new CapacityExposure{ScopeKind=CapacityScopeKind.Underlying,ScopeKey=underlying,Measure=v.Item1,Unit=v.Item2,Amount=v.Item3,MethodVersion=1}));
  var r=new CapacityRequirements{Currency="USD",MarginFunding=quantity*16500m,MarginRequirement=quantity*1450m,FeeReserve=quantity*29.38m,LossCharge=100000m,GrossNotional=10000000m,GrossContracts=quantity,PositionSlots=1,AccountingMethodVersion=1,Exposures=exposures.ToArray()};return r with{ContentHash=CapacityAdmissionModel.Hash(r)};
 }
 static LedgerPostingRule RuleFor(LedgerTransactionKind kind)
 {
  var pair=kind switch{LedgerTransactionKind.Commission=>(103,101),LedgerTransactionKind.Valuation=>(104,105),LedgerTransactionKind.RealizedPnl=>(101,106),_ =>(101,102)};
  var r=new LedgerPostingRule(Guid.NewGuid(),1,"",kind,new(pair.Item1,1),new(pair.Item2,1),kind is LedgerTransactionKind.Commission or LedgerTransactionKind.TradeSettlement or LedgerTransactionKind.RealizedPnl or LedgerTransactionKind.DepositConfirmed,new(104,1),new(105,1));
  return r with{ContentHash=FinancialCanonicalHash.Compute(r)};
 }
 internal static LedgerPostingRuleReference Ref(LedgerPostingRule rule)=>new(){RuleId=rule.RuleId,Version=rule.Version,ContentHash=rule.ContentHash};
 internal static async Task<long> RevisionAsync(StoneXFinancialTestContext c)=>Convert.ToInt64(await c.Transactions.ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=$1;",[c.Book.PortfolioId],ct)),CultureInfo.InvariantCulture);
 internal static async Task<LedgerPostingCompletedEvent> MarkAsync(StoneXFinancialTestContext c,int openingOrder,int trade,decimal amount,long sourceSequence)
 {
  var now=c.Clock.GetUtcNow().UtcDateTime;var request=Request(c.Book,LedgerTransactionKind.Valuation,amount,await RevisionAsync(c));
  request=request with{RequestedAtUtc=now,ExpiresAtUtc=c.Grant.ValidUntilUtc,Body=request.Body with{AccountingDate=DateOnly.FromDateTime(now),ValueDate=DateOnly.FromDateTime(now),PostingRule=Ref(c.Rules[LedgerTransactionKind.Valuation]),Source=request.Body.Source with{OrderId=openingOrder,TradeId=trade,SourceSequence=sourceSequence}}};
  request=request with{InputSha256=FinancialCanonicalHash.Request(request)};
  return await new GeneralLedgerStore(c.Transactions,timeProvider:c.Clock).PostAsync(request,[new(Random.Shared.NextInt64(100000,long.MaxValue),Random.Shared.NextInt64(100000,long.MaxValue),request.Body)],(a,r,p,o,v)=>LedgerPostingModel.Calculate(a,r,p,o,v),i=>request.Complete(i));
 }
 internal static async Task<FinancialBalanceSnapshot> BalanceAsync(StoneXFinancialTestContext c,IPostgresEventTransaction? owner=null)
  =>(await new FinancialQueryStore(owner??NewTransactions(c.Clock),timeProvider:c.Clock).ReadAsync(new(){PortfolioId=c.Book.PortfolioId,FundId=c.Book.Funds[0].FundId,Access=new("StoneXQualification",["PortfolioAdministrator"])},new GetAccountBalancesRequest())).Value!;
 internal static async Task<decimal> MarkAmountAsync(StoneXFinancialTestContext c,int order,int trade,IPostgresEventTransaction? owner=null)
  =>Convert.ToDecimal(await (owner??NewTransactions(c.Clock)).ExecuteAsync((db,ct)=>db.ScalarAsync("SELECT coalesce((SELECT amount FROM portfolio_financial.ledger_valuation WHERE book_id=$1 AND fund_id=$2 AND position_key=$3),0);",[c.Book.BookId,c.Book.Funds[0].FundId,$"{order}:{trade}"],ct)),CultureInfo.InvariantCulture);
}
