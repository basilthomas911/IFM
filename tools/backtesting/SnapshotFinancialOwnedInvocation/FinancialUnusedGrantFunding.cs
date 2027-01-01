using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public static class FinancialUnusedGrantFunding
{
 public static decimal OwnFunding(EsDailyExecutionGrant grant)=>grant.Envelope.MarginFunding+grant.Envelope.FeeReserve+grant.Envelope.VariationReserve;
 public static bool Matches(EsDailyExecutionGrant grant,JsonElement actual,long revision,decimal cash)
 {
  if(actual.GetProperty("Revision").GetInt64()!=revision||actual.GetProperty("GrossCash").GetDecimal()!=cash||actual.GetProperty("Reservations").GetInt64()!=0)return false;
  var pending=actual.GetProperty("Pending");if(pending.GetArrayLength()!=1)return false;var p=pending[0];
  var recorded=p.GetProperty("Grant").Deserialize<EsDailyExecutionGrant>();
  return recorded is not null&&p.GetProperty("Id").GetGuid()==grant.GrantId&&p.GetProperty("BookId").GetInt32()==grant.BookId&&p.GetProperty("FundId").GetInt32()==grant.FundId&&p.GetProperty("Kind").GetString()=="EsDailyStandingGrant"&&p.GetProperty("Currency").GetString()=="USD"&&p.GetProperty("Amount").GetDecimal()==OwnFunding(grant)&&OwnFunding(grant)>0&&p.GetProperty("Revision").GetInt64()==grant.GrantRevision&&p.GetProperty("SourceIdentity").GetString()==$"Command.EsDailyStandingGrantCommand.{grant.PortfolioId}.{grant.GrantId:N}"&&FinancialCanonicalHash.Compute(recorded)==FinancialCanonicalHash.Compute(grant);
 }
}
