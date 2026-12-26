using System.Globalization;
using System.Text.Json;
using Ifm.SnapshotFinancialCaseSetup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialNormalRoot;
internal sealed record FinancialPartialOpeningRead(long FinancialRevision,JsonElement Evidence);
public sealed partial class FinancialRootFacade
{
 // Cleanup reads only. No financial command is issued and no unresolved intent is replayed.
 async Task<FinancialPartialOpeningRead> ReadActualUnacquiredOpeningForCleanupAsync(FinancialRawBrokerRead initial,CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualFinancialFrameWorkAsync(token,allowPretradeCleanup:true);
  if(establishedPostgres?.IsOriginalPretradeCleanupScope!=true||paper?.ActiveGrant is not null||monitorStarted||initial.Ownership.ExclusiveOwnerActive||initial.Ownership.OwnerEpoch!=0||initial.Ownership.CommitRevision!=0||initial.Checkpoint is not null)
   throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_UNACQUIRED_CLEANUP_SCOPE_REQUIRED");
  var actualBroker=FinancialRootBrokerConstruction.ReadAlreadyConstructed(injector)??throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_BROKER_REQUIRED");
  var live=await FinancialReleasedBrokerRead.ReadInitialAsync(actualBroker,injector.GetInstance<EmulatorLedger>(),injector.GetInstance<IEmulatorLedgerStore>(),invocation.Subject.AccountId,injector.GetInstance<EmulatorScenario>().StartingCash,token);
  if(live.LedgerHash!=initial.LedgerHash||live.Ownership!=initial.Ownership)throw new InvalidOperationException("PRETRADE.PARTIAL.BROKER_CHANGED_DURING_CLEANUP");
  var authority=provider.GetRequiredService<FinancialRootCaseOpeningAuthority>();
  var transaction=establishedPostgres.CreateReadOnlyCleanupQueries(FinancialPartialCleanupSql.CanonicalQueries());
  if(!authority.TryReadBoundCleanupOpening(out var original))
  {
   var absent=await transaction.ExecuteReadOnlySnapshotAsync(async(db,ct)=>
    (FinancialRows:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.NoBookFinancialRows,[],ct)),
     TradingClaims:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.Claims,[],ct))),token);
   var callbacks=observations.Inspect();
   FinancialPartialCleanupRules.RequireUnboundNoBook(initial,live,absent.FinancialRows,absent.TradingClaims,callbacks.UnsettledOrders,callbacks.UnsettledAccounts);
   if(authority.TryReadBoundCleanupOpening(out _))throw new InvalidOperationException("PRETRADE.PARTIAL.OPENING_BOUND_DURING_CLEANUP");
   return new(0,JsonSerializer.SerializeToElement(new{NoOpeningBound=true,FinancialBookAbsent=true,absent.FinancialRows,absent.TradingClaims,Broker=initial,Callbacks=callbacks,FinancialRetirementClaimed=false,FinancialCommandsIssued=false,UnresolvedIntentsReplayed=false}));
  }
  var database=new PortfolioDbContext(provider.GetRequiredService<IDbConnectionSettings>(),provider.GetRequiredService<ILogger<DbProvider>>(),transaction);
  var book=await database.ReadBookAsync(original.PortfolioId,token);
  if(book is null)
  {
   if(original.PortfolioId.ToString(CultureInfo.InvariantCulture)!=invocation.Subject.PortfolioId||original.FundId.ToString(CultureInfo.InvariantCulture)!=invocation.Subject.FundId||original.AccountAlias!=invocation.Subject.AccountId||original.Amount!=live.Account.CashBalance)
    throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_UNCREATED_BOOK_SCOPE_REQUIRED");
   var absent=await transaction.ExecuteReadOnlySnapshotAsync(async(db,ct)=>
    (FinancialRows:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.NoBookFinancialRows,[],ct)),
     TradingClaims:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.Claims,[],ct))),token);
   if(absent.FinancialRows!=0||absent.TradingClaims!=0||observations.Inspect() is{UnsettledOrders:>0}or{UnsettledAccounts:>0})
    throw new InvalidOperationException("PRETRADE.PARTIAL.UNCREATED_BOOK_HAS_FINANCIAL_STATE");
   return new(0,JsonSerializer.SerializeToElement(new{ExpectedOpening=original,FinancialBookAbsent=true,absent.FinancialRows,absent.TradingClaims,Broker=initial,Callbacks=observations.Inspect(),FinancialRetirementClaimed=false,FinancialCommandsIssued=false,UnresolvedIntentsReplayed=false}));
  }
  FinancialPartialCleanupRules.RequireDisabledOriginalBook(original,invocation.Subject,book,live.Account.CashBalance);
  var opening=await database.ReadOperationAsync<LedgerPostingCompletedEvent>(original.PortfolioId,original.OperationId,null,token);
  var access=new FinancialReadScope{PortfolioId=original.PortfolioId,Access=new("OwnedPartialStartupCleanup",["LedgerRead"],[original.PortfolioId])};
  var fund=access with{FundId=original.FundId};var queries=new FinancialQueryStore(transaction,timeProvider:clock);var date=DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
  var controls=await queries.ReadAsync(access,new GetFinancialLedgerConfigurationRequest(),token);
  if(opening is null)
  {
   if(book.MigrationQualified||controls.Status!=FinancialReadStatus.Found||controls.FinancialRevision!=1||controls.Value is not{OperatingState:"Importing",LatestReconciliation:null})
    throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_UNFUNDED_BOOK_REQUIRED");
   var empty=await transaction.ExecuteReadOnlySnapshotAsync(async(db,ct)=>
    (MaterialRows:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.UnfundedFinancialRows,[],ct)),
     TradingClaims:Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.Claims,[],ct))),token);
   if(empty.MaterialRows!=0||empty.TradingClaims!=0||observations.Inspect() is{UnsettledOrders:>0}or{UnsettledAccounts:>0})
    throw new InvalidOperationException("PRETRADE.PARTIAL.UNFUNDED_BOOK_HAS_FINANCIAL_STATE");
   return new(controls.FinancialRevision,JsonSerializer.SerializeToElement(new{ExpectedOpening=original,ActualBook=book,Configuration=controls,UnfundedBook=true,empty.MaterialRows,empty.TradingClaims,Broker=initial,Callbacks=observations.Inspect(),FinancialRetirementClaimed=false,FinancialCommandsIssued=false,UnresolvedIntentsReplayed=false}));
  }
  if(opening?.Receipt.JournalId is null||opening.Receipt.Source.SourceContentHash!=original.FrozenInputSha256||opening.ProjectionFacts is not{Items.Length:1} facts||facts.Items[0].Request.Amount!=original.Amount)
   throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_COMMITTED_OPENING_REQUIRED");
  var ledger=await queries.ReadObserverSnapshotAsync(fund,new(date,date),token);var trial=await queries.ReadAsync(fund,new GetTrialBalanceRequest(),token);
  if(controls.Status!=FinancialReadStatus.Found||controls.Value is not{} configuration||configuration.OperatingState!="NeedsRefresh"||configuration.LatestReconciliation is not{} reconciliation||reconciliation.Differences.Length!=0||reconciliation.JournalCount!=1||reconciliation.EntryCount!=2||reconciliation.Debits!=original.Amount||reconciliation.Credits!=original.Amount||reconciliation.SourceCut!=$"BacktestingOpeningCapital:{invocation.Subject.RunId:N}/{invocation.Subject.ControlGeneration}:{original.OperationId:N}:{original.FrozenInputSha256}"||ledger.Status!=FinancialReadStatus.Found||ledger.Value is not{} observed||trial.Status!=FinancialReadStatus.Found||trial.Value is not{Balanced:true}||trial.Value.TotalDebits!=original.Amount||trial.Value.TotalCredits!=original.Amount||controls.FinancialRevision!=ledger.FinancialRevision||trial.FinancialRevision!=ledger.FinancialRevision||observed.Balances.AvailableCash!=initial.Account.CashBalance||observed.Balances.PendingWithdrawals!=0||observed.Capacity.ReservedFundLossCapital is not 0||observed.Capacity.Scopes.Any(x=>x.Held!=0||x.Working!=0||x.Position!=0))
   throw new InvalidOperationException("PRETRADE.PARTIAL.BALANCED_DISABLED_NO_CAPACITY_BOOK_REQUIRED");
  // The verified run-owned database is isolated. Reject every persisted trading claim, not just this Fund's projection.
  var claims=await transaction.ExecuteReadOnlySnapshotAsync(async(db,ct)=>Convert.ToInt64(await db.ScalarAsync(FinancialPartialCleanupSql.Claims,[],ct)),token);
  if(claims!=0||observations.Inspect() is{UnsettledOrders:>0}or{UnsettledAccounts:>0})throw new InvalidOperationException("PRETRADE.PARTIAL.NO_FINANCIAL_OR_BROKER_OBLIGATIONS_REQUIRED");
  return new(ledger.FinancialRevision,JsonSerializer.SerializeToElement(new{OriginalOpening=original,ActualBook=book,ActualOpening=opening,Configuration=controls,Ledger=ledger,TrialBalance=trial,TradingClaims=claims,Broker=initial,Callbacks=observations.Inspect(),FinancialCommandsIssued=false,UnresolvedIntentsReplayed=false}));
 }
}
