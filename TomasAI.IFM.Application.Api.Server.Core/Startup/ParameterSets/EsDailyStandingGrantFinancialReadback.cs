using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyStandingGrantPendingHold(Guid Id,int BookId,int FundId,string Kind,string Currency,decimal Amount,long Revision,string SourceIdentity,EsDailyExecutionGrant Grant);
public sealed record EsDailyStandingGrantReadback(long Revision,decimal GrossCash,long Reservations,EsDailyStandingGrantPendingHold[] Pending);
/// <summary>Read-only comparison of the committed own grant, never release or net away another obligation.</summary>
public static class EsDailyStandingGrantReadbackRules
{
 public static decimal OwnFunding(EsDailyExecutionGrant grant)=>grant.Envelope.MarginFunding+grant.Envelope.FeeReserve+grant.Envelope.VariationReserve;
 public static bool MatchesCurrentBrokerCash(EsDailyExecutionGrant grant,EsDailyStandingGrantReadback actual,long revision,
  EsDailyReconciledBrokerCash? broker,DateTime capturedAtUtc)
 {
  if(broker is null||broker.GrantId!=grant.GrantId||broker.OwnerGeneration!=grant.OwnerGeneration||broker.OwnerEpoch<=0||
   broker.AccountAlias!=grant.AccountAlias||broker.Currency!="USD"||!broker.Complete||broker.BrokerGeneration<=0||broker.CommitRevision<=0||
   broker.ObservedAtUtc.Kind!=DateTimeKind.Utc||capturedAtUtc.Kind!=DateTimeKind.Utc||broker.ObservedAtUtc>capturedAtUtc||broker.GrossCash<0||
   revision<grant.GrantRevision)return false;
  return Matches(grant,actual,revision,broker.GrossCash,false);
 }
 public static bool Matches(EsDailyExecutionGrant grant,EsDailyStandingGrantReadback actual,long revision,decimal brokerCash,bool retired)
 {
  if(actual.Revision!=revision||actual.GrossCash!=brokerCash||actual.Reservations!=0)return false;
  if(retired)return actual.Pending.Length==0;
  if(actual.Pending.Length!=1)return false;
  var p=actual.Pending[0];
  return p.Id==grant.GrantId&&p.BookId==grant.BookId&&p.FundId==grant.FundId&&p.Kind=="EsDailyStandingGrant"&&p.Currency=="USD"&&p.Amount==OwnFunding(grant)&&p.Amount>0&&p.Revision==grant.GrantRevision&&p.SourceIdentity==$"Command.EsDailyStandingGrantCommand.{grant.PortfolioId}.{grant.GrantId:N}"&&FinancialCanonicalHash.Compute(p.Grant)==FinancialCanonicalHash.Compute(grant);
 }
 public static async Task<EsDailyStandingGrantReadback> ReadAsync(IPostgresEventTransaction transaction,EsDailyExecutionGrant grant,CancellationToken token)
 {
  // Same canonical gross Cash selector used by normal standing-grant retirement.
  const string cash="SELECT COALESCE(SUM(b.balance),0) FROM portfolio_financial.ledger_account_balance b JOIN portfolio_financial.ledger_account a ON a.book_id=b.book_id AND a.account_id=b.account_id WHERE b.book_id=$1 AND a.category='Cash';";
  return await transaction.ExecuteReadOnlySnapshotAsync(async(db,ct)=>{
   var revision=Convert.ToInt64(await db.ScalarAsync("SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=$1;",[grant.PortfolioId],ct));
   var gross=Convert.ToDecimal(await db.ScalarAsync(cash,[grant.BookId],ct));
   var reservations=Convert.ToInt64(await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.capacity_reservation WHERE portfolio_id=$1;",[grant.PortfolioId],ct));
   var pending=await db.QueryAsync("SELECT obligation_id,book_id,fund_id,kind,currency,amount,revision,source_identity,evidence::text FROM portfolio_financial.financial_encumbrance WHERE portfolio_id=$1 AND status='Pending' LIMIT 3;",[grant.PortfolioId],r=>new EsDailyStandingGrantPendingHold(r.GetGuid(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.GetDecimal(5),r.GetInt64(6),r.GetString(7),JsonSerializer.Deserialize<EsDailyExecutionGrant>(r.GetString(8))??throw new InvalidDataException("PRETRADE.ACTUAL_COMMITTED_GRANT_EVIDENCE_REQUIRED")),ct);
   return new EsDailyStandingGrantReadback(revision,gross,reservations,pending.ToArray());
  },token);
 }
}
