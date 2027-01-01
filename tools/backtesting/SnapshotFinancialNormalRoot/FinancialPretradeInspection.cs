using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialPretradeInspection(FinancialOwnedSubject Subject,long OriginalClockNs,Guid GrantId,long FinancialRevision,int Orders,int Fills,int OpenPositions,int PendingOrders,long UnconfirmedWrites,int UnsettledCallbacks,bool AccountComplete,bool TrialBalanceBalanced,decimal Cash,JsonElement Evidence);
public static class FinancialPretradeInspectionRules
{
 public static void RequireFlat(FinancialPretradeInspection x,FinancialOwnedSubject expected)
 {if(x.Subject!=expected||x.GrantId==Guid.Empty||x.FinancialRevision<=0||x.Orders!=0||x.Fills!=0||x.OpenPositions!=0||x.PendingOrders!=0||x.UnconfirmedWrites!=0||x.UnsettledCallbacks!=0||!x.AccountComplete||!x.TrialBalanceBalanced)throw new InvalidOperationException("PRETRADE.ACTUAL_UNTRADED_FINANCIAL_PROOF_REQUIRED");}
}
