namespace Ifm.SnapshotFinancialNormalRoot;
// Named properties retain the actual tuple values under the existing JSON options.
public sealed record FinancialPretradeCallbackEvidence(int Observations,int UnsettledOrders,int UnsettledAccounts,bool Retired)
{
 public static FinancialPretradeCallbackEvidence From((int Observations,int UnsettledOrders,int UnsettledAccounts,bool Retired) actual)=>new(actual.Observations,actual.UnsettledOrders,actual.UnsettledAccounts,actual.Retired);
}
