using System.Text.Json;
internal static class LifecycleReleasePlan
{
 internal static object Create(string tapePath)
 {
  using var tape=JsonDocument.Parse(File.ReadAllBytes(tapePath));
  var rows=tape.RootElement.GetProperty("records").EnumerateArray().Select(row=>
  {
   var ordinal=row.GetProperty("ordinal").GetInt64();var trade=row.GetProperty("action").GetString()=="T";
   return new{OriginalRawOrdinal=ordinal,OriginalRawSha256=row.GetProperty("hash").GetString(),OriginalReceiveNs=row.GetProperty("receiveNs").GetInt64(),
    RequireBefore=ordinal==1408?"OpeningSubmissionCommitted":ordinal==1409?"OpeningFillAndCommissionAccountingCommitted":ordinal==1470?"ClosingSubmissionCommitted":null,
    RequireAfter=trade?"ActualNativeApplyAckAndOriginalSourceCommittedThenMonitorJoined":ordinal==1471?"ClosingFillCommissionAccountingCommittedAndFlat":null,
    NativeOrdinalInferred=false,NativeExtensionInjected=false};
  }).ToArray();
  return new{Schema="IFM.SP12.CausalLifecycleReleasePlan.v1",Classification="SyntheticControlled",Records=rows,SourceRecordsModified=false,
    ReceiptOwner="ActualOwnedNativeBrokerAndFinancialWriters",ReleaseOnTimeout=false,StrategyDecisionInjected=false,ExecutionQualified=false};
 }
}
