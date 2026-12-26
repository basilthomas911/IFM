using System.Collections.Immutable;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public class ProtectionAdmissionTests
{
 [Fact]public void Protection_provenance_dto_roundtrip_is_lossless_without_claiming_actual_financial_admission()
 {
  var session=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","ControlledCodecOnly");var source=new EsDailyCommittedExitFrame(session,Guid.NewGuid(),new(1,100,6000,1,false,1,false,0){OriginalNativeOrdinal=1347,OriginalNativeEpoch=Guid.NewGuid(),OriginalNativeObservationId=Guid.NewGuid()},Guid.NewGuid(),2);var proof=new EsDailySnapshotProtectionProof("Controlled.NotAdmitted",new string('a',64),"Controlled.UTC",source,16,128,Guid.NewGuid(),Guid.NewGuid());var options=EsDailySnapshotJson.CreateOptions();var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(proof,options);var copy=System.Text.Json.JsonSerializer.Deserialize<EsDailySnapshotProtectionProof>(bytes,options);Assert.Equal(proof,copy);
 }
 static EsDailySnapshotRiskInputEnvelope Original()=>EsDailySnapshotRiskInputCodec.Decode(File.ReadAllBytes(Directory.GetFiles(@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\w04\private\components\sp10-batch-fb3cd0a62cdc40b5b3d53bce519571ad\runtime\preserved","prepared-*.risk-v1",SearchOption.AllDirectories)[0]));
 sealed class Preparation(EsDailySnapshotRiskInputEnvelope original):IEsDailySnapshotOpeningPreparation{public bool TryPrepare(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> r,out EsDailySnapshotRiskInputEnvelope? input,out string reason){input=original;reason="ActualRetainedPositiveEvidence";return true;}}
 [Fact]public async Task Financial_permission_without_protection_owner_records_technical_notready_and_keeps_all_five_decisions()
 {
  var input=Original();var before=input.ActualResults.ToArray();var calls=0;var receipts=new List<EsDailySnapshotOpeningReceipt>();var handoff=new EsDailySnapshotOpeningHandoff(new Preparation(input),new("ControlledFinancialComponentOnly",true,true),4,1048576,receipts.Add,(_,_)=>{calls++;return ValueTask.FromResult(new EsDailySubmissionResult(Guid.NewGuid(),Guid.NewGuid(),"Unexpected",""));});
  await handoff.DispatchAsync(input.Snapshot,input.ActualResults,default);Assert.Equal(0,calls);var result=Assert.Single(receipts);Assert.Equal("TechnicalHandoffNotReady",result.Disposition);Assert.Equal("ProtectionAdmissionOwnerUnavailable",result.TechnicalReason);Assert.Null(result.OwnerReceipt);Assert.Equal(before,input.ActualResults.ToArray());Assert.Equal(5,before.Length);
 }
 [Fact]public async Task Nonexecuting_collector_never_acquires_financial_protection_owner()
 {
  var input=Original();var admission=Substitute.For<IEsDailySnapshotProtectionAdmission>();var receipts=new List<EsDailySnapshotOpeningReceipt>();var handoff=new EsDailySnapshotOpeningHandoff(new Preparation(input),new("SnapshotDecision.Runtime.v1",true,false),4,1048576,receipts.Add,null,admission);await handoff.DispatchAsync(input.Snapshot,input.ActualResults,default);Assert.Equal("NotDispatchedByProfile",Assert.Single(receipts).Disposition);Assert.Empty(admission.ReceivedCalls());
 }
 [Fact]public async Task Synthetic_checkpoint_identity_does_not_authorize_a_fake_initial_journal_anchor()
 {
  var input=Original();var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(new EsDailyJournalReadLimits(4096,64,64,8192,1048576,2097152,8388608,67108864,32,100000));var owner=Substitute.For<IEsDailySnapshotProtectionOwner>();var admission=new CommittedEsDailySnapshotProtectionAdmission(source,owner,4096);var result=await admission.AcquireAsync(input,default);Assert.False(result.Ready);Assert.Equal("AuthenticNativeSignalCoordinateUnavailable",result.Reason);Assert.Null(result.Lease);Assert.Empty(owner.ReceivedCalls());Assert.DoesNotContain(source.ReceivedCalls(),c=>c.GetMethodInfo().Name is "HeadAsync" or "ReadAsync");
 }
}

