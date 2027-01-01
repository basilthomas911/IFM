using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace Ifm.ResidentUnusedGrantRetirement;

/// <summary>Only existing normal retirement/fence/release coordination. No source replay, timers or submissions.</summary>
public static class UnusedGrantRetirement
{
 public static Task<NoExposureCensus> ReadCensusAsync(IPostgresEventTransaction tx,UnusedGrantScope scope,CancellationToken token)
 =>tx.ExecuteReadOnlySnapshotAsync(async(db,ct)=>
 {
  var raw=(string)(await db.ScalarAsync("""
   SELECT jsonb_build_object(
    'Cash',(SELECT COALESCE(SUM(b.balance),0) FROM portfolio_financial.ledger_account_balance b
     JOIN portfolio_financial.ledger_account a ON a.book_id=b.book_id AND a.account_id=b.account_id WHERE b.book_id=$1 AND a.category='Cash'),
    'Orders',(SELECT COUNT(*) FROM trade.trade_order),
    'Positions',(SELECT COUNT(*) FROM trade.trade_position),
    'Fills',(SELECT COUNT(*) FROM trade.order_execution_fill),
    'Proposals',0,
    'DurableMaterial',((SELECT COUNT(*) FROM portfolio.accepted_trade_order)+(SELECT COUNT(*) FROM portfolio.accepted_trade_order_leg)+
     (SELECT COUNT(*) FROM portfolio.accepted_trade_order_capacity)+(SELECT COUNT(*) FROM portfolio.accepted_position_close)+
     (SELECT COUNT(*) FROM portfolio_financial.broker_accounting_intent)+(SELECT COUNT(*) FROM portfolio_financial.emulator_order)+
     (SELECT COUNT(*) FROM portfolio_financial.capacity_reservation)+(SELECT COUNT(*) FROM trade.order_execution)+
     (SELECT COUNT(*) FROM trade.open_position_route)+(SELECT COUNT(*) FROM trade.open_position_route_recovery)+
     (SELECT COUNT(*) FROM trade.strategy_position_current)),
    'OtherPendingEncumbrances',(SELECT COUNT(*) FROM portfolio_financial.financial_encumbrance
     WHERE status='Pending' AND NOT(kind='EsDailyStandingGrant' AND portfolio_id=$2 AND obligation_id=$3)))::text
   """,[scope.BookId,scope.PortfolioId,scope.GrantId],ct).ConfigureAwait(false))!;
  var bytes=0L;
  var events=await db.QueryAsync("SELECT l.eventversion,l.eventpayload FROM event_log l JOIN event_name_id n USING(eventnameid) WHERE n.eventname='EsDailyTradeExecutionChangedEvent' ORDER BY l.eventversion LIMIT 10001",[],r=>
  {
   var data=r.GetFieldValue<byte[]>(1);bytes+=data.Length;if(bytes>33554432||data.Length>1048576)Guards.Fail("EXECUTION_SOURCE_BYTE_LIMIT");
   return (EsDailyTradeExecutionChangedEvent)new EventStreamReadModel{EventVersion=r.GetInt64(0),EventTypeName=typeof(EsDailyTradeExecutionChangedEvent).AssemblyQualifiedName!,EventData=data}.ToDomainEvent();
  },ct).ConfigureAwait(false);
  if(events.Count>10000)Guards.Fail("EXECUTION_SOURCE_ROW_LIMIT");
  Guards.ExecutionHistory(scope,events);
  var census=JsonSerializer.Deserialize<NoExposureCensus>(raw)??throw new InvalidDataException("UNUSED_GRANT.CENSUS_REQUIRED");
  return census with{Proposals=events.LongCount(e=>e.Proposal is not null),ExecutionSourceEvents=events.Count};
 },token);

 public static async Task<object> RunAsync(UnusedGrantScope s,EsDailyExecutionGrant pinned,IPostgresEventTransaction tx,
  ReplayTimeProvider clock,ITradeBroker broker,Action excluded,Func<string,object,CancellationToken,Task> evidence,bool execute,CancellationToken token)
 {
  Guards.Scope(s);excluded();
  if(clock.Identity.RunId!=s.RunId||clock.Identity.Generation!=s.Generation||clock.GetUtcNow().UtcDateTime!=s.BusinessUtc||clock.ReplayFrameId is null||
   broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=s.Account||!broker.SupportsAcknowledgedSubmissionRecovery||!broker.SupportsSubmissionOwnershipInspection)
   Guards.Fail("EXACT_EXISTING_NORMAL_PORTS_REQUIRED");
  var store=new EsDailyStandingGrantStore(tx);
  var grant=await store.ReadActiveAsync(s.PortfolioId,s.GrantId,token).ConfigureAwait(false);Guards.Grant(s,grant,pinned);
  var authority=await new FinancialAuthorityPreparationStore(tx).ReadAsync(s.PortfolioId,token).ConfigureAwait(false);
  if(authority.Revision!=s.FinancialRevision||authority.Epoch!=grant.AuthorityEpoch||authority.Book.BookId!=s.BookId||
   authority.Book.Currency!="USD"||authority.Book.Environment!="Emulator")Guards.Fail("FINANCIAL_REVISION_OR_BOOK_PROFILE_CHANGED");
  var query=new FinancialQueryStore(tx,timeProvider:clock);
  var readScope=new FinancialReadScope{PortfolioId=s.PortfolioId,Access=new("UnusedGrantRetirement",["LedgerRead"],[s.PortfolioId])};
  var capacity=await query.ReadAsync(readScope,new GetCapacityUsageRequest(),token).ConfigureAwait(false);
  var fundCapacity=await query.ReadAsync(readScope with{FundId=s.FundId},new GetCapacityUsageRequest(),token).ConfigureAwait(false);
  if(capacity.Value is null||fundCapacity.Value is null||capacity.FinancialRevision!=authority.Revision||fundCapacity.FinancialRevision!=authority.Revision||
   !EsDailyUnusedStandingGrantCapacity.Matches(grant,capacity.Value with{ReservedFundLossCapital=fundCapacity.Value.ReservedFundLossCapital}))Guards.Fail("EXACT_UNUSED_HOLD_REQUIRED");
  var before=await broker.ReadSubmissionCoverageAsync(s.BrokerOwnerEpoch,128,token).ConfigureAwait(false);Guards.Coverage(s,before);
  var census=await ReadCensusAsync(tx,s,token).ConfigureAwait(false);Guards.Census(s,census);
  await evidence("before-unused-retirement.json",new{Scope=s,Grant=grant,Coverage=before,Database=census,Capacity=capacity},token).ConfigureAwait(false);
  if(!execute)return new{Contract="UnusedGrantPreflight.v1",PreflightPassed=true,ActualNormalRetirement=false,StrategyReplay=false,OriginalSourceJoined=false};
  excluded();
  var entity=new FinancialExecutionId(s.PortfolioId,s.OwnerGeneration);
  var intent=new RetireEsDailyStandingGrantCommand{CommandId=s.OwnerGeneration,OperationId=s.OwnerGeneration,
   PortfolioId=s.PortfolioId,EntityId=entity,CorrelationId=s.RunId,CausationId=s.SourceEpoch,
   Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),
   ExpectedFinancialRevision=authority.Revision,RequestedAtUtc=s.BusinessUtc,ExpiresAtUtc=s.BusinessUtc.AddMinutes(2),
   Access=new("EsDailyPaper",["PortfolioAdministrator"]),Body=new(){GrantId=s.GrantId,ExpectedBrokerOwnerEpoch=s.BrokerOwnerEpoch,
    MinimumBrokerCommitRevision=s.BrokerCommitRevision,MaximumRecoveryRecords=128,
    Reason="Original Host physically excluded; unused no-exposure grant; failed source Run preserved"}};
  intent=intent with{InputSha256=FinancialCanonicalHash.Request(intent)};
  await evidence("unused-retirement-intent.json",intent,token).ConfigureAwait(false);
  // Sole financial mutation. This qualified port owns broker fencing and transactional capacity release.
  var retired=await new EsDailyStandingGrantRetirement(tx,broker).RetireAsync(intent,token).ConfigureAwait(false);
  await evidence("unused-grant-retired.json",retired,token).ConfigureAwait(false);
  var owner=await broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
  var remaining=await store.FindActiveAsync(s.PortfolioId,s.GrantId,token).ConfigureAwait(false);
  var after=await new FinancialAuthorityPreparationStore(tx).ReadAsync(s.PortfolioId,token).ConfigureAwait(false);
  var afterCensus=await ReadCensusAsync(tx,s,token).ConfigureAwait(false);Guards.Census(s,afterCensus);
  var released=await query.ReadAsync(readScope,new GetCapacityUsageRequest(),token).ConfigureAwait(false);
  if(remaining is not null||owner.ExclusiveOwnerActive||owner.OwnerEpoch<=s.BrokerOwnerEpoch||owner.AccountAlias!=s.Account||
   after.Revision!=retired.FinancialRevision||released.Value is null||released.FinancialRevision!=after.Revision||
   released.Value.Scopes.Any(x=>x.Held!=0||x.Working!=0||x.Position!=0))Guards.Fail("ACTUAL_RETIREMENT_NOT_CONFIRMED");
  return new{Contract="UnusedGrantRetirement.v1",Qualified=true,ActualNormalRetirement=true,Scope=s,Before=before,BeforeDatabase=census,
   Intent=intent,Retired=retired,AfterOwnership=owner,AfterDatabase=afterCensus,AfterCapacity=released,AfterFinancialRevision=after.Revision,
   StrategyReplay=false,NewOrders=false,FinancialReset=false,OriginalSourceJoined=false,OriginalFailedRunRemainsFailed=true,FullCrashRecoveryQualified=false};
 }
}
