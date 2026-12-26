using System.Collections.Immutable;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class ActualOriginCaptureTests
{
 static (FinancialOwnedSubject Subject,NativeJournalBinding Binding,FinancialSnapshotCaseAction Action,NativeAcknowledgedJournalFrame Ack,Guid Frame) Data()
 {
  var run=Guid.NewGuid();var worker=Guid.NewGuid();var native=Guid.NewGuid();var journal=Guid.NewGuid();var session=new EsDailySessionEntityId(run,new(2026,11,4),"ES20261218","ControlledOriginCapture");var subject=new FinancialOwnedSubject(run,1,worker,journal,session.CommandStream,"1","1","paper",session.Contract);
  var binding=new NativeJournalBinding(run,1,worker,native,session,journal,1,10252,1,0,0,4096,4);var action=new FinancialSnapshotCaseAction(Guid.NewGuid(),1407,1793802780000001000,0,"ControlledGroup","ExplicitSnapshotCaseAction");var command=Guid.NewGuid();const long ns=1793802780000000900;
  var committed=new EsDailyCommittedExitFrame(session,journal,new(9,ns,6002.5m,1,false,1,false,0){OriginalNativeOrdinal=23,OriginalNativeEpoch=native,OriginalNativeObservationId=command},Guid.NewGuid(),18);
  var association=new OriginalNativeJournalAssociation(command,new('a',64),native,23,ns,committed);var frame=Guid.NewGuid();var ack=new NativeAcknowledgedJournalFrame(77,1407,1407,ns,action.SourceAvailableNs,action.SourceAvailableNs,new('b',64),[],[association],frame);return(subject,binding,action,ack,frame);
 }
 [Fact]public void Real_origin_preserves_three_distinct_coordinate_domains_and_exact_committed_receipt()
 {
  var(s,b,a,ack,f)=Data();var origin=FinancialActualActionMaterializer.CaptureOrigin(s,b,a,ack,f);Assert.Equal(EsDailyFieldStatus.Present,origin.Status);Assert.Equal(1407,origin.ActualOriginalRawOrdinal);Assert.Equal(77UL,origin.ActualApplySequence);Assert.Equal(23,origin.NativeOrdinal);Assert.Equal(b.NativeTradeEpoch,origin.NativeTradeEpoch);Assert.NotEqual(b.JournalEpoch,origin.NativeTradeEpoch);Assert.Equal(ack.OriginalAssociations[0].Committed.FramesObservedId,origin.CommittedEventId);Assert.Equal(18,origin.CommittedStreamRevision);
  FinancialActualOriginRules.RequireReceipt(s,b.NativeTradeEpoch,new(a.ActionId,a.OriginalRawOrdinal,a.SourceAvailableNs,a.ActionSequence,a.GroupId,a.TriggerKind),origin);
 }
 [Theory][InlineData("none")][InlineData("multiple")][InlineData("foreign-native")][InlineData("foreign-journal")][InlineData("unqualified")]
 public void Missing_or_conflicting_association_becomes_explicit_missing_snapshot_data(string fault)
 {
  var(s,b,a,ack,f)=Data();var association=ack.OriginalAssociations[0];ack=fault switch{
   "none"=>ack with{OriginalAssociations=[]},"multiple"=>ack with{OriginalAssociations=[association,association]},
   "foreign-native"=>ack with{OriginalAssociations=[association with{NativeEpoch=Guid.NewGuid()}]},
   "foreign-journal"=>ack with{OriginalAssociations=[association with{Committed=association.Committed with{JournalEpoch=Guid.NewGuid()}}]},
   _=>ack with{OriginalAssociations=[association with{Committed=association.Committed with{Frame=association.Committed.Frame with{SourceUnqualified=true}}}]}};
  var origin=FinancialActualActionMaterializer.CaptureOrigin(s,b,a,ack,f);Assert.NotEqual(EsDailyFieldStatus.Present,origin.Status);Assert.Null(origin.NativeOrdinal);Assert.Null(origin.EventNs);Assert.Null(origin.CommittedEventId);Assert.False(string.IsNullOrWhiteSpace(origin.Reason));
  FinancialActualOriginRules.RequireReceipt(s,b.NativeTradeEpoch,new(a.ActionId,a.OriginalRawOrdinal,a.SourceAvailableNs,a.ActionSequence,a.GroupId,a.TriggerKind),origin);
 }
 [Theory][InlineData("raw")][InlineData("time")][InlineData("apply")][InlineData("frame")][InlineData("source-frame")]
 public void Foreign_ack_cannot_claim_the_authored_action(string fault)
 {
  var(s,b,a,ack,f)=Data();ack=fault switch{"raw"=>ack with{OriginalRawOrdinal=1408},"time"=>ack with{AvailableNs=ack.AvailableNs+1},"apply"=>ack with{ActualApplySequence=0},_=>ack};if(fault=="frame")f=Guid.Empty;if(fault=="source-frame")f=Guid.NewGuid();
  Assert.Throws<InvalidDataException>(()=>FinancialActualActionMaterializer.CaptureOrigin(s,b,a,ack,f));
 }
}
