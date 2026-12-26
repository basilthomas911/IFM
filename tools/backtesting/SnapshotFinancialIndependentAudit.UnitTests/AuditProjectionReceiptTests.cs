using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
public sealed class AuditProjectionReceiptTests
{
 [Fact]public void Generic_unknown_is_promoted_only_by_exact_completed_descriptor_identity()
 {
  var source=new EsDailyStrategySignalDecisionRecordedEvent{Id=Guid.NewGuid(),AggregateId="controlled",PayloadSha256=new string('a',64)};var generic=new EsDailyAuditAppendReceipt(true,null,null,null,true);var actual=new FinancialAuditProjectionCompletion(source.Id,source.AggregateId,source.PayloadSha256,12,3,"DescriptorAppliedOrIdempotentlyVerified");
  Assert.True(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic,actual).ProjectionDeliveryAccepted);
  foreach(var mismatch in new[]{actual with{EventIdentity=Guid.NewGuid()},actual with{Stream="foreign"},actual with{PayloadSha256=new string('b',64)},actual with{SourceEventLogId=0},actual with{SourceRevision=0},actual with{DescriptorOutcome="Pending"}})Assert.Null(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic,mismatch).ProjectionDeliveryAccepted);
  Assert.Null(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic,null).ProjectionDeliveryAccepted);
  Assert.Null(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic with{FailureCategory="DeliveryFailed"},actual).ProjectionDeliveryAccepted);
  Assert.Null(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic with{Committed=null},actual).ProjectionDeliveryAccepted);
  Assert.Null(FinancialIndependentAuditDelivery.ConfirmKnownProjection(source,generic with{DeliveryAttempted=false},actual).ProjectionDeliveryAccepted);
 }
}
